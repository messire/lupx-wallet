using FluentAssertions;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;
using static LupexWallet.UnitTests.Operations.AccountTestSupport;

namespace LupexWallet.UnitTests.Operations;

/// <summary>
/// CreateOperationCommandHandler — оркестрация лукапов (ReferenceData/Wallets) и применение
/// дельты к балансу счёта (ADR-0001, ADR-0012) через моки портов. Регресс: попытка создать операцию с
/// behaviorKind=Transfer напрямую должна давать доменное исключение (400/409), а не 500
/// (docs/PROGRESS.md, "Баги, найденные и исправленные"). Этап 2: операция на счёте валюты, автосоздание счёта (К1),
/// возврат архивного счёта (К10 «Б»), части списания расхода (ADR-0012 §2).
/// </summary>
public sealed class CreateOperationCommandHandlerTests
{
    private static readonly CurrencyId WalletCurrency = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());

    private readonly IOperationRepository _operationRepository = Substitute.For<IOperationRepository>();
    private readonly IOperationsUnitOfWork _unitOfWork = Substitute.For<IOperationsUnitOfWork>();
    private readonly IOperationTypeLookup _operationTypeLookup = Substitute.For<IOperationTypeLookup>();
    private readonly IWalletBalanceGateway _gateway = Substitute.For<IWalletBalanceGateway>();
    private readonly IAccountCorrectionsReconciler _correctionsReconciler = Substitute.For<IAccountCorrectionsReconciler>();
    private readonly IExchangeRateLookup _rates = Substitute.For<IExchangeRateLookup>();
    private readonly ICurrencyLookup _currencies = AllCurrenciesActive();
    private IAccountReservedAmountSource _reserves = NoReserves();

    private CreateOperationCommandHandler CreateHandler() =>
        new(_operationRepository, _unitOfWork, _operationTypeLookup, _gateway, _correctionsReconciler,
            Resolver(_gateway, _currencies), Planner(_reserves, _rates));

    private static OperationTypeLookupResult ActiveType(string behaviorCode) =>
        new(OperationTypeId.New(), "Тип", new OperationBehaviorKindId(Guid.NewGuid()), behaviorCode, IsActive: true);

    private void ArrangeType(string behaviorCode) =>
        _operationTypeLookup.GetAsync(Arg.Any<OperationTypeId>(), Arg.Any<CancellationToken>()).Returns(ActiveType(behaviorCode));

    private void ArrangeRate(CurrencyId from, CurrencyId to, decimal rate)
    {
        _rates.GetLatestRateWithDateAsync(from, to, Arg.Any<CancellationToken>()).Returns((rate, Today));
        _rates.GetRateAsync(from, to, Arg.Any<CancellationToken>()).Returns(rate);
    }

    private Operation AddedOperation() =>
        (Operation)_operationRepository.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IOperationRepository.Add)).GetArguments()[0]!;

    [Fact]
    public async Task Handle_OperationTypeNotFound_ThrowsOperationTypeReferenceNotFoundException()
    {
        _operationTypeLookup.GetAsync(Arg.Any<OperationTypeId>(), Arg.Any<CancellationToken>()).Returns((OperationTypeLookupResult?)null);
        var command = new CreateOperationCommand(Guid.NewGuid(), Guid.NewGuid(), 10m, Today, null);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<OperationTypeReferenceNotFoundException>();
    }

    [Fact]
    public async Task Handle_OperationTypeInactive_ThrowsOperationTypeReferenceInactiveException()
    {
        var inactiveType = ActiveType("Income") with { IsActive = false };
        _operationTypeLookup.GetAsync(Arg.Any<OperationTypeId>(), Arg.Any<CancellationToken>()).Returns(inactiveType);
        var command = new CreateOperationCommand(Guid.NewGuid(), Guid.NewGuid(), 10m, Today, null);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<OperationTypeReferenceInactiveException>();
    }

    [Fact]
    public async Task Handle_WalletNotFound_ThrowsWalletReferenceNotFoundException()
    {
        ArrangeType("Income");
        _gateway.GetAccountsAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<AccountBalanceInfo>());
        var command = new CreateOperationCommand(Guid.NewGuid(), Guid.NewGuid(), 10m, Today, null);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<WalletReferenceNotFoundException>();
    }

    [Fact]
    public async Task Handle_OperationTypeWithTransferBehavior_ThrowsDirectOperationCreationNotAllowedForBehaviorException()
    {
        ArrangeType("Transfer");
        var walletId = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(walletId, WalletCurrency);
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), 10m, Today, null);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<DirectOperationCreationNotAllowedForBehaviorException>();
    }

    [Fact]
    public async Task Handle_OperationDateBeforeAccountingStartDate_ThrowsOperationDateOutOfRangeException()
    {
        ArrangeType("Income");
        var walletId = WalletId.New();
        var account = _gateway.ArrangeSingleAccountWallet(walletId, WalletCurrency, accountingStartDate: Today);
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), 10m, account.AccountingStartDate.AddDays(-1), null);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<OperationDateOutOfRangeException>();
    }

    [Fact]
    public async Task Handle_ValidIncome_AppliesPositiveDeltaToTheAccountAndPersistsOperation()
    {
        ArrangeType("Income");
        var walletId = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(walletId, WalletCurrency, currentBalance: 100m);
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), 40m, Today, null);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.Amount.Should().Be(40m);
        dto.AccountId.Should().Be(AccountOf(walletId).Value);
        dto.CurrencyId.Should().Be(WalletCurrency.Value);
        await _gateway.Received(1).ApplyAccountDeltaAsync(
            AccountOf(walletId), Arg.Is<Money>(m => m.Amount == 40m), Arg.Any<CancellationToken>());
        await _gateway.DidNotReceive().ApplyDeltaAsync(Arg.Any<WalletId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
        _operationRepository.Received(1).Add(Arg.Any<Operation>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ValidExpenseCoveredByItsAccount_AppliesNegativeDeltaWithoutParts()
    {
        ArrangeType("Expense");
        var walletId = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(walletId, WalletCurrency, currentBalance: 100m);
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), 30m, Today, null);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.SpillParts.Should().BeEmpty();
        await _gateway.Received(1).ApplyAccountDeltaAsync(
            AccountOf(walletId), Arg.Is<Money>(m => m.Amount == -30m), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_AdjustmentDelta_AppliesRequestedAmountAsIs()
    {
        ArrangeType("Adjustment");
        var walletId = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(walletId, WalletCurrency, currentBalance: 100m);
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), -25m, Today, AdjustmentMode.Delta);

        await CreateHandler().Handle(command, CancellationToken.None);

        await _gateway.Received(1).ApplyAccountDeltaAsync(
            AccountOf(walletId), Arg.Is<Money>(m => m.Amount == -25m), Arg.Any<CancellationToken>());
    }

    // ---- Currency and account (ADR-0012 §1, К1, К10 «Б») ----

    [Fact]
    public async Task Handle_SeveralAccountsAndNoCurrency_ThrowsCurrencyRequiredException()
    {
        ArrangeType("Income");
        var walletId = WalletId.New();
        _gateway.ArrangeAccounts(walletId, Account(walletId, Eur), Account(walletId, Usd));
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), 10m, Today, null);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<CurrencyRequiredException>();
        _operationRepository.DidNotReceive().Add(Arg.Any<Operation>());
    }

    [Fact]
    public async Task Handle_CurrencyOfAnExistingAccount_WritesToThatAccount()
    {
        ArrangeType("Income");
        var walletId = WalletId.New();
        var eurAccount = Account(walletId, Eur, currentBalance: 10m);
        var usdAccount = Account(walletId, Usd, currentBalance: 10m);
        _gateway.ArrangeAccounts(walletId, eurAccount, usdAccount);
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), 10m, Today, null, CurrencyId: Usd.Value);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.AccountId.Should().Be(usdAccount.Id.Value);
        await _gateway.Received(1).ApplyAccountDeltaAsync(usdAccount.Id, new Money(10m, Usd), Arg.Any<CancellationToken>());
        await _gateway.DidNotReceive().EnsureAccountAsync(Arg.Any<WalletId>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_CurrencyWithoutAccount_CreatesTheAccountAndWritesToIt_K1()
    {
        ArrangeType("Income");
        var walletId = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(walletId, Eur, currentBalance: 50m);
        var created = Account(walletId, Usd);
        _gateway.EnsureAccountAsync(walletId, Usd, Arg.Any<CancellationToken>()).Returns(created);
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), 20m, Today, null, CurrencyId: Usd.Value);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.AccountId.Should().Be(created.Id.Value);
        dto.CurrencyId.Should().Be(Usd.Value);
        await _gateway.Received(1).EnsureAccountAsync(walletId, Usd, Arg.Any<CancellationToken>());
        await _gateway.Received(1).ApplyAccountDeltaAsync(created.Id, new Money(20m, Usd), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ExpenseInCurrencyWithoutAccount_CreatesTheAccountAndSpillsFromTheOthers_K1()
    {
        ArrangeType("Expense");
        var walletId = WalletId.New();
        var eurAccount = _gateway.ArrangeSingleAccountWallet(walletId, Eur, currentBalance: 100m);
        var usdAccount = Account(walletId, Usd); // created with a zero balance
        _gateway.EnsureAccountAsync(walletId, Usd, Arg.Any<CancellationToken>()).Returns(usdAccount);
        ArrangeRate(Usd, Eur, 0.5m); // 1 USD = 0.5 EUR
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), 40m, Today, null, CurrencyId: Usd.Value);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.AccountId.Should().Be(usdAccount.Id.Value);
        var part = dto.SpillParts.Should().ContainSingle().Subject;
        part.AccountId.Should().Be(eurAccount.Id.Value);
        part.Amount.Should().Be(-20m);
        part.CoveredAmount.Should().Be(40m);
        dto.AppliedDelta.Should().Be(0m, "the new account had nothing; the whole amount came from EUR");
        await _gateway.Received(1).ApplyAccountDeltaAsync(eurAccount.Id, new Money(-20m, Eur), Arg.Any<CancellationToken>());
        await _gateway.DidNotReceive().ApplyAccountDeltaAsync(usdAccount.Id, Arg.Any<Money>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_CurrencyWithoutAccountAndInactive_ThrowsCurrencyReferenceNotFoundAndCreatesNothing()
    {
        ArrangeType("Income");
        var walletId = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(walletId, Eur);
        _currencies.GetAsync(Usd, Arg.Any<CancellationToken>()).Returns((CurrencyLookupResult?)null);
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), 20m, Today, null, CurrencyId: Usd.Value);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<CurrencyReferenceNotFoundException>();
        await _gateway.DidNotReceive().EnsureAccountAsync(Arg.Any<WalletId>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_CurrencyOfAnArchivedAccount_UnarchivesItAndWritesToIt_K10B()
    {
        ArrangeType("Income");
        var walletId = WalletId.New();
        var eurAccount = Account(walletId, Eur, currentBalance: 10m);
        var archivedUsd = Account(walletId, Usd, isArchived: true);
        _gateway.ArrangeAccounts(walletId, eurAccount, archivedUsd);
        _gateway.EnsureAccountAsync(walletId, Usd, Arg.Any<CancellationToken>()).Returns(archivedUsd with { IsArchived = false });
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), 5m, Today, null, CurrencyId: Usd.Value);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.AccountId.Should().Be(archivedUsd.Id.Value, "the archived account of the currency is used — there is never a second one");
        await _gateway.Received(1).EnsureAccountAsync(walletId, Usd, Arg.Any<CancellationToken>());
        await _gateway.Received(1).ApplyAccountDeltaAsync(archivedUsd.Id, new Money(5m, Usd), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_IncomeWithParts_ThrowsInvalidSpillPartsBeforeCreatingAnAccount()
    {
        ArrangeType("Income");
        var walletId = WalletId.New();
        var eurAccount = _gateway.ArrangeSingleAccountWallet(walletId, Eur);
        var command = new CreateOperationCommand(
            walletId.Value, Guid.NewGuid(), 10m, Today, null, CurrencyId: Usd.Value,
            Parts: [new OperationPartInput(eurAccount.Id, 5m, 5m)]);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidSpillPartsException>();
        await _gateway.DidNotReceive().EnsureAccountAsync(Arg.Any<WalletId>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>());
    }

    // ---- Spill of an expense (ADR-0012 §2) ----

    [Fact]
    public async Task Handle_OwnerExample_100Eur100Usd_Expense150Eur_TakesAllEurAnd50EurWorthOfUsd()
    {
        ArrangeType("Expense");
        var walletId = WalletId.New();
        var eurAccount = Account(walletId, Eur, currentBalance: 100m);
        var usdAccount = Account(walletId, Usd, currentBalance: 100m);
        _gateway.ArrangeAccounts(walletId, eurAccount, usdAccount);
        ArrangeRate(Eur, Usd, 1.1m); // 1 EUR = 1.1 USD
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), 150m, Today, null, CurrencyId: Eur.Value);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.AccountId.Should().Be(eurAccount.Id.Value);
        dto.AppliedDelta.Should().Be(-100m, "the EUR account gives all it has");
        var part = dto.SpillParts.Should().ContainSingle().Subject;
        part.AccountId.Should().Be(usdAccount.Id.Value);
        part.CurrencyId.Should().Be(Usd.Value);
        part.CoveredAmount.Should().Be(50m);
        part.Amount.Should().Be(-55m, "50 EUR at 1.1");
        part.Rate.Should().Be(1.1m);
        part.IsManualRate.Should().BeFalse();
        await _gateway.Received(1).ApplyAccountDeltaAsync(eurAccount.Id, new Money(-100m, Eur), Arg.Any<CancellationToken>());
        await _gateway.Received(1).ApplyAccountDeltaAsync(usdAccount.Id, new Money(-55m, Usd), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ExpenseWithReservesOnTheOtherAccount_DoesNotSpendTheReserve_K2()
    {
        ArrangeType("Expense");
        var walletId = WalletId.New();
        var eurAccount = Account(walletId, Eur, currentBalance: 100m);
        var usdAccount = Account(walletId, Usd, currentBalance: 100m);
        _gateway.ArrangeAccounts(walletId, eurAccount, usdAccount);
        ArrangeRate(Eur, Usd, 1m);
        _reserves = Reserves(new Dictionary<AccountId, decimal> { [usdAccount.Id] = 80m });
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), 150m, Today, null, CurrencyId: Eur.Value);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        var part = dto.SpillParts.Should().ContainSingle().Subject;
        part.Amount.Should().Be(-20m, "only the free 20 USD (100 − 80 reserved) are spent");
        dto.AppliedDelta.Should().Be(-130m, "the rest takes the EUR account into the negative");
    }

    [Fact]
    public async Task Handle_ExpenseNeedsSpillButNoRate_ThrowsRateRequiredAndChangesNothing()
    {
        ArrangeType("Expense");
        var walletId = WalletId.New();
        _gateway.ArrangeAccounts(walletId, Account(walletId, Eur, currentBalance: 100m), Account(walletId, Usd, currentBalance: 100m));
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), 150m, Today, null, CurrencyId: Eur.Value);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<RateRequiredException>();
        _operationRepository.DidNotReceive().Add(Arg.Any<Operation>());
        await _gateway.DidNotReceive().ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ExpenseCoveredByItsAccount_NoRateNeeded()
    {
        ArrangeType("Expense");
        var walletId = WalletId.New();
        var eurAccount = Account(walletId, Eur, currentBalance: 200m);
        _gateway.ArrangeAccounts(walletId, eurAccount, Account(walletId, Usd, currentBalance: 100m));
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), 150m, Today, null, CurrencyId: Eur.Value);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.SpillParts.Should().BeEmpty();
        dto.AppliedDelta.Should().Be(-150m);
    }

    [Fact]
    public async Task Handle_ExpenseWithExplicitParts_UsesThemWithTheClientRate()
    {
        ArrangeType("Expense");
        var walletId = WalletId.New();
        var eurAccount = Account(walletId, Eur, currentBalance: 100m);
        var usdAccount = Account(walletId, Usd, currentBalance: 100m);
        _gateway.ArrangeAccounts(walletId, eurAccount, usdAccount);
        ArrangeRate(Eur, Usd, 1.1m);
        var command = new CreateOperationCommand(
            walletId.Value, Guid.NewGuid(), 150m, Today, null, CurrencyId: Eur.Value,
            Parts: [new OperationPartInput(usdAccount.Id, 60m, 50m)]);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        var part = dto.SpillParts.Should().ContainSingle().Subject;
        part.Amount.Should().Be(-60m);
        part.CoveredAmount.Should().Be(50m);
        part.Rate.Should().Be(1.2m);
        part.IsManualRate.Should().BeTrue("1.2 differs from the current 1.1");
        dto.AppliedDelta.Should().Be(-100m);
        await _gateway.Received(1).ApplyAccountDeltaAsync(usdAccount.Id, new Money(-60m, Usd), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ExpenseWithExplicitPartsWithoutAnyRate_IsAccepted()
    {
        ArrangeType("Expense");
        var walletId = WalletId.New();
        var eurAccount = Account(walletId, Eur, currentBalance: 0m);
        var usdAccount = Account(walletId, Usd, currentBalance: 100m);
        _gateway.ArrangeAccounts(walletId, eurAccount, usdAccount);
        var command = new CreateOperationCommand(
            walletId.Value, Guid.NewGuid(), 10m, Today, null, CurrencyId: Eur.Value,
            Parts: [new OperationPartInput(usdAccount.Id, 12m, 10m)]);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.AppliedDelta.Should().Be(0m);
        dto.SpillParts.Single().IsManualRate.Should().BeTrue("no current rate for the pair");
    }

    [Fact]
    public async Task Handle_ExpenseWithEmptyParts_TakesAccountCIntoTheNegative()
    {
        ArrangeType("Expense");
        var walletId = WalletId.New();
        var eurAccount = Account(walletId, Eur, currentBalance: 10m);
        _gateway.ArrangeAccounts(walletId, eurAccount, Account(walletId, Usd, currentBalance: 100m));
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), 50m, Today, null, CurrencyId: Eur.Value, Parts: []);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.SpillParts.Should().BeEmpty();
        dto.AppliedDelta.Should().Be(-50m);
    }

    public static TheoryData<string> InvalidPartCases => new() { "own", "foreign", "archived", "duplicate", "zero", "over" };

    [Theory]
    [MemberData(nameof(InvalidPartCases))]
    public async Task Handle_ExpenseWithInvalidExplicitParts_ThrowsInvalidSpillParts(string invalidCase)
    {
        ArrangeType("Expense");
        var walletId = WalletId.New();
        var eurAccount = Account(walletId, Eur, currentBalance: 100m);
        var usdAccount = Account(walletId, Usd, currentBalance: 100m);
        var archived = Account(walletId, new CurrencyId(Guid.NewGuid()), currentBalance: 100m, isArchived: true);
        _gateway.ArrangeAccounts(walletId, eurAccount, usdAccount, archived);
        IReadOnlyList<OperationPartInput> parts = invalidCase switch
        {
            "own" => [new OperationPartInput(eurAccount.Id, 10m, 10m)],
            "foreign" => [new OperationPartInput(AccountId.New(), 10m, 10m)],
            "archived" => [new OperationPartInput(archived.Id, 10m, 10m)],
            "duplicate" => [new OperationPartInput(usdAccount.Id, 5m, 5m), new OperationPartInput(usdAccount.Id, 5m, 5m)],
            "zero" => [new OperationPartInput(usdAccount.Id, 0m, 10m)],
            _ => [new OperationPartInput(usdAccount.Id, 200m, 200m)], // covers more than the amount
        };
        var command = new CreateOperationCommand(walletId.Value, Guid.NewGuid(), 50m, Today, null, CurrencyId: Eur.Value, Parts: parts);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidSpillPartsException>();
        _operationRepository.DidNotReceive().Add(Arg.Any<Operation>());
    }
}
