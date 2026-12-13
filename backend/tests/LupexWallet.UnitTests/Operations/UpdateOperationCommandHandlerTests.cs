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
/// UpdateOperationCommandHandler — редактирование операции на том же счёте (реверс прежнего эффекта + применение
/// нового, ADR-0001) и перенос операции на другой кошелёк/счёт (UC-13, решение пользователя от 2026-09-11):
/// эквивалент удаления со старого счёта + создания на новом. Этап 2 (ADR-0012 §2, М11): части списания расхода
/// пересчитываются при изменении суммы, даты, кошелька, валюты или вида операции и сохраняются при прочих правках.
/// </summary>
public sealed class UpdateOperationCommandHandlerTests
{
    private static readonly CurrencyId WalletCurrency = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());

    private readonly IOperationRepository _operationRepository = Substitute.For<IOperationRepository>();
    private readonly IOperationsUnitOfWork _unitOfWork = Substitute.For<IOperationsUnitOfWork>();
    private readonly IOperationTypeLookup _operationTypeLookup = Substitute.For<IOperationTypeLookup>();
    private readonly IWalletBalanceGateway _gateway = Substitute.For<IWalletBalanceGateway>();
    private readonly IAccountCorrectionsReconciler _correctionsReconciler = Substitute.For<IAccountCorrectionsReconciler>();
    private readonly IExchangeRateLookup _rates = Substitute.For<IExchangeRateLookup>();

    private UpdateOperationCommandHandler CreateHandler() =>
        new(_operationRepository, _unitOfWork, _operationTypeLookup, _gateway, _correctionsReconciler,
            Resolver(_gateway), Planner(rates: _rates), TestBusinessDate.Utc);

    private static Money Money(decimal amount, CurrencyId? currency = null) => new(amount, currency ?? WalletCurrency);

    private static OperationTypeLookupResult ActiveType(string behaviorCode) =>
        new(OperationTypeId.New(), "Тип", behaviorCode == "Adjustment" ? OperationKind.DeltaAdjustment : Enum.Parse<OperationKind>(behaviorCode),
            isActive: true);

    private void ArrangeType(string behaviorCode) =>
        _operationTypeLookup.GetAsync(Arg.Any<OperationTypeId>(), Arg.Any<CancellationToken>()).Returns(ActiveType(behaviorCode));

    private static Operation Income(WalletId walletId, decimal amount, DateOnly? date = null) =>
        CreateOperation(walletId, OperationKind.Income, Money(amount), date ?? Today);

    private void ArrangeRate(CurrencyId from, CurrencyId to, decimal rate)
    {
        _rates.GetLatestRateWithDateAsync(from, to, Arg.Any<CancellationToken>()).Returns((rate, Today));
        _rates.GetRateAsync(from, to, Arg.Any<CancellationToken>()).Returns(rate);
    }

    /// <summary>The owner example as stored: 150 EUR expense, 100 from the EUR account, 50 EUR = 55 USD from the USD account.</summary>
    private (Operation Expense, AccountBalanceInfo Eur, AccountBalanceInfo Usd) ArrangeSpilledExpense(
        decimal eurBalanceAfter = 0m, decimal usdBalanceAfter = 45m)
    {
        var walletId = WalletId.New();
        var eur = Account(walletId, WalletCurrency, currentBalance: eurBalanceAfter, id: AccountOf(walletId));
        var usd = Account(walletId, Usd, currentBalance: usdBalanceAfter);
        _gateway.ArrangeAccounts(walletId, eur, usd);
        var expense = Operation.CreateExpense(
            OperationId.New(), walletId, eur.Id, OperationTypeId.New(), Money(150m), Today,
            [new SpillPartSpec(usd.Id, Usd, 55m, 50m, 1.1m, false)]);
        _operationRepository.Found(expense);
        ArrangeType("Expense");
        return (expense, eur, usd);
    }

    [Fact]
    public async Task Handle_UnknownOperation_ThrowsKeyNotFoundException()
    {
        _operationRepository.FindWalletIdsAsync(Arg.Any<OperationId>(), Arg.Any<CancellationToken>()).Returns((IReadOnlyList<WalletId>?)null);
        var command = new UpdateOperationCommand(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 10m, Today, null);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    // ---- Deleted operation is not editable (ADR-0002, §3) ----

    [Fact]
    public async Task Handle_DeletedOperation_SameWallet_ThrowsOperationIsDeletedExceptionBeforeAnyGatewayCall()
    {
        var operation = Income(WalletId.New(), amount: 100m);
        operation.SoftDelete();
        _operationRepository.Found(operation);
        ArrangeType("Income");
        _gateway.ArrangeSingleAccountWallet(operation.WalletId, WalletCurrency, currentBalance: 500m);
        var command = new UpdateOperationCommand(operation.Id.Value, operation.WalletId.Value, Guid.NewGuid(), 150m, operation.OperationDate, null);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<OperationIsDeletedException>();
        await _gateway.DidNotReceive().GetAccountsAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>());
        await _gateway.DidNotReceive().ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_DeletedOperation_MoveToAnotherWallet_ThrowsOperationIsDeletedExceptionBeforeAnyGatewayCall()
    {
        var operation = Income(WalletId.New(), amount: 100m);
        operation.SoftDelete();
        _operationRepository.Found(operation);
        ArrangeType("Income");
        var newWalletId = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(newWalletId, WalletCurrency);
        var command = new UpdateOperationCommand(operation.Id.Value, newWalletId.Value, Guid.NewGuid(), 100m, operation.OperationDate, null);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<OperationIsDeletedException>();
        await _gateway.DidNotReceive().GetAccountsAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>());
        await _gateway.DidNotReceive().ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
        operation.WalletId.Should().NotBe(newWalletId);
    }

    [Fact]
    public async Task Handle_DeletedTransfer_ThrowsTransferNotEditableNotOperationIsDeleted()
    {
        // A transfer is never edited, so "restore it first" would be a dead-end hint.
        var transfer = CreateTransfer(WalletId.New(), WalletId.New(), Money(10m), Today);
        transfer.SoftDelete();
        _operationRepository.Found(transfer);
        var command = new UpdateOperationCommand(
            transfer.Id.Value, transfer.WalletId.Value, Guid.NewGuid(), 999m, transfer.OperationDate, null);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<TransferNotEditableException>();
        await _gateway.DidNotReceive().ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_SameAccount_AppliesTheNetDeltaOnce()
    {
        var operation = Income(WalletId.New(), amount: 100m);
        _operationRepository.Found(operation);
        ArrangeType("Income");
        _gateway.ArrangeSingleAccountWallet(operation.WalletId, WalletCurrency, currentBalance: 500m);
        var command = new UpdateOperationCommand(operation.Id.Value, operation.WalletId.Value, Guid.NewGuid(), 150m, operation.OperationDate, null);

        await CreateHandler().Handle(command, CancellationToken.None);

        // −100 (the previous effect) + 150 (the new one) = +50, one call on the same account.
        await _gateway.Received(1).ApplyAccountDeltaAsync(operation.AccountId, Money(50m), Arg.Any<CancellationToken>());
        await _gateway.Received(1).ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
        operation.AccountId.Should().Be(AccountOf(operation.WalletId));
    }

    [Fact]
    public async Task Handle_WalletChanged_Transfer_ThrowsTransferNotEditableAndDoesNotTouchBalance()
    {
        var transfer = CreateTransfer(WalletId.New(), WalletId.New(), Money(10m), Today);
        _operationRepository.Found(transfer);
        ArrangeType("Income");
        var newWalletId = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(newWalletId, WalletCurrency);
        var command = new UpdateOperationCommand(transfer.Id.Value, newWalletId.Value, Guid.NewGuid(), 999m, transfer.OperationDate, null);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<TransferNotEditableException>();
        await _gateway.DidNotReceive().ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WalletChanged_NewWalletNotFound_ThrowsWalletReferenceNotFoundException()
    {
        var operation = Income(WalletId.New(), amount: 100m);
        _operationRepository.Found(operation);
        ArrangeType("Income");
        var newWalletId = WalletId.New();
        _gateway.GetAccountsAsync(newWalletId, Arg.Any<CancellationToken>()).Returns(Array.Empty<AccountBalanceInfo>());
        var command = new UpdateOperationCommand(operation.Id.Value, newWalletId.Value, Guid.NewGuid(), 100m, operation.OperationDate, null);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<WalletReferenceNotFoundException>();
        await _gateway.DidNotReceive().ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WalletChanged_ReversesOldAccountAndAppliesToTheNewOne()
    {
        var oldWalletId = WalletId.New();
        var newWalletId = WalletId.New();
        var operation = Income(oldWalletId, amount: 100m);
        _operationRepository.Found(operation);
        ArrangeType("Income");
        _gateway.ArrangeSingleAccountWallet(newWalletId, WalletCurrency, currentBalance: 1000m);
        var command = new UpdateOperationCommand(operation.Id.Value, newWalletId.Value, Guid.NewGuid(), 250m, operation.OperationDate, null);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        await _gateway.Received(1).ApplyAccountDeltaAsync(AccountOf(oldWalletId), Money(-100m), Arg.Any<CancellationToken>());
        await _gateway.Received(1).ApplyAccountDeltaAsync(AccountOf(newWalletId), Money(250m), Arg.Any<CancellationToken>());
        operation.WalletId.Should().Be(newWalletId);
        operation.AccountId.Should().Be(AccountOf(newWalletId));
        operation.PrimaryPosting.Amount.Should().Be(250m);
        dto.WalletId.Should().Be(newWalletId.Value);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WalletChanged_NewWalletWithOneAccountOfAnotherCurrency_KeepsTheCurrencyAndCreatesItsAccount_K1()
    {
        // Without currencyId the operation keeps its currency (ADR-0014 §7: no single-account compatibility branch).
        var newWalletId = WalletId.New();
        var operation = Income(WalletId.New(), amount: 100m);
        _operationRepository.Found(operation);
        ArrangeType("Income");
        _gateway.ArrangeSingleAccountWallet(newWalletId, new CurrencyId(Guid.NewGuid()));
        var created = Account(newWalletId, WalletCurrency);
        _gateway.EnsureAccountAsync(newWalletId, WalletCurrency, Arg.Any<CancellationToken>()).Returns(created);
        var command = new UpdateOperationCommand(operation.Id.Value, newWalletId.Value, Guid.NewGuid(), 50m, operation.OperationDate, null);

        await CreateHandler().Handle(command, CancellationToken.None);

        operation.CurrencyId.Should().Be(WalletCurrency);
        operation.AccountId.Should().Be(created.Id);
        await _gateway.Received(1).EnsureAccountAsync(newWalletId, WalletCurrency, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WalletChanged_DateOutOfRangeForTheNewAccount_ThrowsOperationDateOutOfRangeException()
    {
        var newWalletId = WalletId.New();
        var operationDate = Today.AddDays(-5);
        var operation = Income(WalletId.New(), amount: 100m, date: operationDate);
        _operationRepository.Found(operation);
        ArrangeType("Income");
        _gateway.ArrangeSingleAccountWallet(newWalletId, WalletCurrency, accountingStartDate: Today);
        var command = new UpdateOperationCommand(operation.Id.Value, newWalletId.Value, Guid.NewGuid(), 100m, operationDate, null);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<OperationDateOutOfRangeException>();
        await _gateway.DidNotReceive().ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
    }

    // ---- Currency change within the wallet (ADR-0012 §1) ----

    [Fact]
    public async Task Handle_CurrencyChangedToOneWithoutAccount_CreatesTheAccountAndMovesTheOperation_K1()
    {
        var operation = Income(WalletId.New(), amount: 100m);
        _operationRepository.Found(operation);
        ArrangeType("Income");
        _gateway.ArrangeSingleAccountWallet(operation.WalletId, WalletCurrency, currentBalance: 100m);
        var created = Account(operation.WalletId, Usd);
        _gateway.EnsureAccountAsync(operation.WalletId, Usd, Arg.Any<CancellationToken>()).Returns(created);
        var command = new UpdateOperationCommand(
            operation.Id.Value, operation.WalletId.Value, Guid.NewGuid(), 30m, operation.OperationDate, null, CurrencyId: Usd.Value);

        await CreateHandler().Handle(command, CancellationToken.None);

        operation.AccountId.Should().Be(created.Id);
        operation.CurrencyId.Should().Be(Usd);
        await _gateway.Received(1).ApplyAccountDeltaAsync(AccountOf(operation.WalletId), Money(-100m), Arg.Any<CancellationToken>());
        await _gateway.Received(1).ApplyAccountDeltaAsync(created.Id, new Money(30m, Usd), Arg.Any<CancellationToken>());
    }

    // ---- Spill parts (ADR-0012 §2, М11) ----

    [Fact]
    public async Task Handle_ExpenseAmountChanged_RecomputesThePartsFromTheBalancesWithoutThisOperation()
    {
        // Stored: 100 EUR from the EUR account (now 0) and 55 USD from the USD account (now 45).
        var (expense, eur, usd) = ArrangeSpilledExpense();
        ArrangeRate(WalletCurrency, Usd, 1.1m);
        var command = new UpdateOperationCommand(expense.Id.Value, expense.WalletId.Value, Guid.NewGuid(), 120m, Today, null);

        await CreateHandler().Handle(command, CancellationToken.None);

        // Without this operation: EUR 100, USD 100. 120 EUR = 100 from EUR + 20 EUR (22 USD) from USD.
        expense.PrimaryPosting.Amount.Should().Be(-100m);
        var part = expense.SpillPostings.Should().ContainSingle().Subject;
        part.Amount.Should().Be(-22m);
        part.CoveredAmount.Should().Be(20m);
        // The EUR account: −(−100) + (−100) = 0, untouched; the USD account: +55 − 22 = +33.
        await _gateway.DidNotReceive().ApplyAccountDeltaAsync(eur.Id, Arg.Any<Money>(), Arg.Any<CancellationToken>());
        await _gateway.Received(1).ApplyAccountDeltaAsync(usd.Id, new Money(33m, Usd), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ExpenseOnlyTypeChanged_KeepsTheParts()
    {
        var (expense, _, _) = ArrangeSpilledExpense();
        var command = new UpdateOperationCommand(expense.Id.Value, expense.WalletId.Value, expense.OperationTypeId!.Value.Value, 150m, Today, null);

        await CreateHandler().Handle(command, CancellationToken.None);

        var part = expense.SpillPostings.Should().ContainSingle().Subject;
        part.Amount.Should().Be(-55m, "nothing that drives the split changed, the stored parts stay (М11)");
        part.Rate.Should().Be(1.1m);
        await _gateway.DidNotReceive().ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
        await _rates.DidNotReceive().GetLatestRateWithDateAsync(Arg.Any<CurrencyId>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ExpenseWithExplicitParts_ReplacesThem()
    {
        var (expense, _, usd) = ArrangeSpilledExpense();
        var command = new UpdateOperationCommand(
            expense.Id.Value, expense.WalletId.Value, Guid.NewGuid(), 150m, Today, null,
            Parts: [new OperationPartInput(usd.Id, 24m, 20m)]);

        await CreateHandler().Handle(command, CancellationToken.None);

        expense.PrimaryPosting.Amount.Should().Be(-130m);
        var part = expense.SpillPostings.Should().ContainSingle().Subject;
        part.Amount.Should().Be(-24m);
        part.Rate.Should().Be(1.2m);
        part.IsManualRate.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_ExpenseTurnedIntoIncome_DropsThePartsAndReturnsTheirMoney()
    {
        var (expense, eur, usd) = ArrangeSpilledExpense();
        ArrangeType("Income");
        var command = new UpdateOperationCommand(expense.Id.Value, expense.WalletId.Value, Guid.NewGuid(), 150m, Today, null);

        await CreateHandler().Handle(command, CancellationToken.None);

        expense.SpillPostings.Should().BeEmpty();
        await _gateway.Received(1).ApplyAccountDeltaAsync(eur.Id, Money(250m), Arg.Any<CancellationToken>());
        await _gateway.Received(1).ApplyAccountDeltaAsync(usd.Id, new Money(55m, Usd), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_IncomeWithParts_ThrowsInvalidSpillParts()
    {
        var operation = Income(WalletId.New(), amount: 100m);
        _operationRepository.Found(operation);
        ArrangeType("Income");
        var account = _gateway.ArrangeSingleAccountWallet(operation.WalletId, WalletCurrency);
        var command = new UpdateOperationCommand(
            operation.Id.Value, operation.WalletId.Value, Guid.NewGuid(), 100m, Today, null,
            Parts: [new OperationPartInput(account.Id, 1m, 1m)]);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidSpillPartsException>();
    }
}
