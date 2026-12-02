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
/// CreateTransferCommandHandler (ADR-0012 §3, ADR-0013 §7): перевод между двумя разными счетами — одного или двух
/// кошельков, в одной валюте или с конвертацией; создание счёта получателя (К7), возврат архивного счёта (К10 «Б»),
/// выбор более строгой даты начала учёта из двух счетов и применение дельты к обоим счетам.
/// </summary>
public sealed class CreateTransferCommandHandlerTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());

    private readonly IOperationRepository _operationRepository = Substitute.For<IOperationRepository>();
    private readonly ITransferRepository _transferRepository = Substitute.For<ITransferRepository>();
    private readonly IOperationsUnitOfWork _unitOfWork = Substitute.For<IOperationsUnitOfWork>();
    private readonly IOperationTypeLookup _operationTypeLookup = Substitute.For<IOperationTypeLookup>();
    private readonly IWalletBalanceGateway _gateway = Substitute.For<IWalletBalanceGateway>();
    private readonly IAccountCorrectionsReconciler _correctionsReconciler = Substitute.For<IAccountCorrectionsReconciler>();
    private readonly IExchangeRateLookup _rates = Substitute.For<IExchangeRateLookup>();

    public CreateTransferCommandHandlerTests()
    {
        _operationTypeLookup.FindActiveByBehaviorKindCodeAsync("Transfer", Arg.Any<CancellationToken>()).Returns(TransferType());
    }

    private CreateTransferCommandHandler CreateHandler() =>
        new(_operationRepository, _transferRepository, _unitOfWork, _operationTypeLookup, _gateway, _correctionsReconciler,
            Resolver(_gateway), _rates);

    private static OperationTypeLookupResult TransferType() =>
        new(OperationTypeId.New(), "Перевод", new OperationBehaviorKindId(Guid.NewGuid()), "Transfer", IsActive: true);

    [Fact]
    public async Task Handle_SourceWalletNotFound_ThrowsWalletReferenceNotFoundException()
    {
        _gateway.GetAccountsAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<AccountBalanceInfo>());
        var command = new CreateTransferCommand(Guid.NewGuid(), Guid.NewGuid(), 10m, Today);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<WalletReferenceNotFoundException>();
    }

    [Fact]
    public async Task Handle_SourceAccountNotFound_ThrowsAccountReferenceNotFoundException()
    {
        var command = new CreateTransferCommand(null, Guid.NewGuid(), 10m, Today, SourceAccountId: Guid.NewGuid());

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<AccountReferenceNotFoundException>();
    }

    [Fact]
    public async Task Handle_SourceAccountOfAnotherWallet_ThrowsAccountReferenceNotFoundException()
    {
        var walletId = WalletId.New();
        var account = _gateway.ArrangeSingleAccountWallet(walletId, Eur);
        var command = new CreateTransferCommand(Guid.NewGuid(), Guid.NewGuid(), 10m, Today, SourceAccountId: account.Id.Value);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<AccountReferenceNotFoundException>();
    }

    [Fact]
    public async Task Handle_NoSource_ThrowsAccountRequiredException()
    {
        var command = new CreateTransferCommand(null, Guid.NewGuid(), 10m, Today);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<AccountRequiredException>();
    }

    [Fact]
    public async Task Handle_SourceWalletWithSeveralAccountsAndNoSourceAccount_ThrowsAccountRequiredException()
    {
        var sourceWalletId = WalletId.New();
        _gateway.ArrangeAccounts(sourceWalletId, Account(sourceWalletId, Eur), Account(sourceWalletId, Usd));
        var targetWalletId = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(targetWalletId, Eur);
        var command = new CreateTransferCommand(sourceWalletId.Value, targetWalletId.Value, 10m, Today);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<AccountRequiredException>();
    }

    [Fact]
    public async Task Handle_SameAccount_ThrowsTransferSameAccountException()
    {
        var walletId = WalletId.New();
        var account = _gateway.ArrangeSingleAccountWallet(walletId, Eur);
        var command = new CreateTransferCommand(null, null, 10m, Today, SourceAccountId: account.Id.Value, TargetAccountId: account.Id.Value);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<TransferSameAccountException>();
    }

    [Fact]
    public async Task Handle_NoActiveTransferOperationType_ThrowsNoActiveOperationTypeForTransferException()
    {
        var source = WalletId.New();
        var target = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(source, Eur);
        _gateway.ArrangeSingleAccountWallet(target, Eur);
        _operationTypeLookup.FindActiveByBehaviorKindCodeAsync("Transfer", Arg.Any<CancellationToken>())
            .Returns((OperationTypeLookupResult?)null);
        var command = new CreateTransferCommand(source.Value, target.Value, 10m, Today);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<NoActiveOperationTypeForTransferException>();
    }

    [Fact]
    public async Task Handle_DateBeforeStricterAccountingStartDate_ThrowsOperationDateOutOfRangeException()
    {
        var source = WalletId.New();
        var target = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(source, Eur, accountingStartDate: Today.AddDays(-5));
        _gateway.ArrangeSingleAccountWallet(target, Eur, accountingStartDate: Today.AddDays(-2)); // the stricter (later) bound
        var command = new CreateTransferCommand(source.Value, target.Value, 10m, Today.AddDays(-3));

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<OperationDateOutOfRangeException>();
    }

    [Fact]
    public async Task Handle_DeprecatedWalletForm_SameCurrency_AppliesOppositeDeltasToBothAccountsAndPersistsAll()
    {
        var source = WalletId.New();
        var target = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(source, Eur);
        _gateway.ArrangeSingleAccountWallet(target, Eur);
        var command = new CreateTransferCommand(source.Value, target.Value, 60m, Today);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.Amount.Should().Be(60m);
        dto.TargetAmount.Should().Be(60m);
        dto.Rate.Should().Be(1m);
        dto.SourceAccountId.Should().Be(AccountOf(source).Value);
        dto.TargetAccountId.Should().Be(AccountOf(target).Value);
        await _gateway.Received(1).ApplyAccountDeltaAsync(AccountOf(source), new Money(-60m, Eur), Arg.Any<CancellationToken>());
        await _gateway.Received(1).ApplyAccountDeltaAsync(AccountOf(target), new Money(60m, Eur), Arg.Any<CancellationToken>());
        _operationRepository.Received(2).Add(Arg.Any<Operation>());
        _transferRepository.Received(1).Add(Arg.Any<Transfer>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _rates.DidNotReceive().GetRateAsync(Arg.Any<CurrencyId>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_EurToUsdAtTheCurrentRate_CreditsTheConvertedAmount()
    {
        var source = WalletId.New();
        var target = WalletId.New();
        var eurAccount = _gateway.ArrangeSingleAccountWallet(source, Eur);
        var usdAccount = _gateway.ArrangeSingleAccountWallet(target, Usd);
        _rates.GetRateAsync(Eur, Usd, Arg.Any<CancellationToken>()).Returns(1.08m);
        var command = new CreateTransferCommand(null, null, 100m, Today, SourceAccountId: eurAccount.Id.Value, TargetAccountId: usdAccount.Id.Value);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.CurrencyId.Should().Be(Eur.Value);
        dto.TargetCurrencyId.Should().Be(Usd.Value);
        dto.TargetAmount.Should().Be(108m);
        dto.Rate.Should().Be(1.08m);
        await _gateway.Received(1).ApplyAccountDeltaAsync(eurAccount.Id, new Money(-100m, Eur), Arg.Any<CancellationToken>());
        await _gateway.Received(1).ApplyAccountDeltaAsync(usdAccount.Id, new Money(108m, Usd), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_EurToUsdWithTheClientTargetAmount_UsesIt()
    {
        var source = WalletId.New();
        var target = WalletId.New();
        var eurAccount = _gateway.ArrangeSingleAccountWallet(source, Eur);
        var usdAccount = _gateway.ArrangeSingleAccountWallet(target, Usd);
        var command = new CreateTransferCommand(
            null, null, 100m, Today, SourceAccountId: eurAccount.Id.Value, TargetAccountId: usdAccount.Id.Value, TargetAmount: 110m);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.TargetAmount.Should().Be(110m);
        dto.Rate.Should().Be(1.1m);
        await _rates.DidNotReceive().GetRateAsync(Arg.Any<CurrencyId>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_EurToUsdWithoutRateAndWithoutTargetAmount_ThrowsRateRequiredAndChangesNothing()
    {
        var source = WalletId.New();
        var target = WalletId.New();
        var eurAccount = _gateway.ArrangeSingleAccountWallet(source, Eur);
        var usdAccount = _gateway.ArrangeSingleAccountWallet(target, Usd);
        var command = new CreateTransferCommand(null, null, 100m, Today, SourceAccountId: eurAccount.Id.Value, TargetAccountId: usdAccount.Id.Value);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<RateRequiredException>();
        await _gateway.DidNotReceive().ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_SameCurrencyWithADifferentTargetAmount_ThrowsTransferTargetAmountMismatch()
    {
        var source = WalletId.New();
        var target = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(source, Eur);
        _gateway.ArrangeSingleAccountWallet(target, Eur);
        var command = new CreateTransferCommand(source.Value, target.Value, 100m, Today, TargetAmount: 90m);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<TransferTargetAmountMismatchException>();
    }

    [Fact]
    public async Task Handle_BetweenTwoAccountsOfOneWallet_IsAllowed()
    {
        var walletId = WalletId.New();
        var eurAccount = Account(walletId, Eur, currentBalance: 100m);
        var usdAccount = Account(walletId, Usd);
        _gateway.ArrangeAccounts(walletId, eurAccount, usdAccount);
        _rates.GetRateAsync(Eur, Usd, Arg.Any<CancellationToken>()).Returns(2m);
        var command = new CreateTransferCommand(null, null, 10m, Today, SourceAccountId: eurAccount.Id.Value, TargetAccountId: usdAccount.Id.Value);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.SourceWalletId.Should().Be(walletId.Value);
        dto.TargetWalletId.Should().Be(walletId.Value);
        dto.TargetAmount.Should().Be(20m);
        await _unitOfWork.Received(1).AcquireWalletLocksAsync(
            Arg.Is<IEnumerable<WalletId>>(ids => ids.All(id => id == walletId)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_TargetWalletWithoutAccountOfTheSourceCurrency_CreatesItThere_K7()
    {
        var sourceWalletId = WalletId.New();
        var eurAccount = _gateway.ArrangeSingleAccountWallet(sourceWalletId, Eur, currentBalance: 100m);
        var targetWalletId = WalletId.New();
        // The target wallet has two accounts, none in EUR: the EUR account is created there (the default currency is the source one).
        _gateway.ArrangeAccounts(targetWalletId, Account(targetWalletId, Usd), Account(targetWalletId, new CurrencyId(Guid.NewGuid())));
        var created = Account(targetWalletId, Eur);
        _gateway.EnsureAccountAsync(targetWalletId, Eur, Arg.Any<CancellationToken>()).Returns(created);
        var command = new CreateTransferCommand(null, targetWalletId.Value, 30m, Today, SourceAccountId: eurAccount.Id.Value);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.TargetAccountId.Should().Be(created.Id.Value);
        dto.TargetAmount.Should().Be(30m);
        await _gateway.Received(1).EnsureAccountAsync(targetWalletId, Eur, Arg.Any<CancellationToken>());
        await _gateway.Received(1).ApplyAccountDeltaAsync(created.Id, new Money(30m, Eur), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_TargetCurrencyGivenWithoutAccount_CreatesTheAccountAndConverts_K7()
    {
        var sourceWalletId = WalletId.New();
        var eurAccount = _gateway.ArrangeSingleAccountWallet(sourceWalletId, Eur, currentBalance: 100m);
        var targetWalletId = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(targetWalletId, Eur);
        var created = Account(targetWalletId, Usd);
        _gateway.EnsureAccountAsync(targetWalletId, Usd, Arg.Any<CancellationToken>()).Returns(created);
        _rates.GetRateAsync(Eur, Usd, Arg.Any<CancellationToken>()).Returns(1.5m);
        var command = new CreateTransferCommand(
            null, targetWalletId.Value, 10m, Today, SourceAccountId: eurAccount.Id.Value, TargetCurrencyId: Usd.Value);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.TargetAccountId.Should().Be(created.Id.Value);
        dto.TargetAmount.Should().Be(15m);
    }

    [Fact]
    public async Task Handle_TargetWalletWithOneAccountOfAnotherCurrency_ReceivesOnItWithConversion()
    {
        var sourceWalletId = WalletId.New();
        var eurAccount = _gateway.ArrangeSingleAccountWallet(sourceWalletId, Eur);
        var targetWalletId = WalletId.New();
        var usdAccount = _gateway.ArrangeSingleAccountWallet(targetWalletId, Usd);
        _rates.GetRateAsync(Eur, Usd, Arg.Any<CancellationToken>()).Returns(2m);
        var command = new CreateTransferCommand(sourceWalletId.Value, targetWalletId.Value, 10m, Today);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.TargetAccountId.Should().Be(usdAccount.Id.Value);
        dto.TargetAmount.Should().Be(20m);
        await _gateway.DidNotReceive().EnsureAccountAsync(Arg.Any<WalletId>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>());
        _ = eurAccount;
    }

    [Fact]
    public async Task Handle_SourceAccountAndTargetWalletWithOneAccountOfAnotherCurrency_CreatesTheSourceCurrencyAccount_K7()
    {
        var sourceWalletId = WalletId.New();
        var eurAccount = _gateway.ArrangeSingleAccountWallet(sourceWalletId, Eur, currentBalance: 100m);
        var targetWalletId = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(targetWalletId, Usd);
        var created = Account(targetWalletId, Eur);
        _gateway.EnsureAccountAsync(targetWalletId, Eur, Arg.Any<CancellationToken>()).Returns(created);
        var command = new CreateTransferCommand(null, targetWalletId.Value, 10m, Today, SourceAccountId: eurAccount.Id.Value);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.TargetAccountId.Should().Be(created.Id.Value, "targetCurrencyId defaults to the source currency (openapi createTransfer)");
        dto.TargetAmount.Should().Be(10m);
    }

    [Fact]
    public async Task Handle_ArchivedTargetAccount_IsUnarchived_K10B()
    {
        var sourceWalletId = WalletId.New();
        var eurAccount = _gateway.ArrangeSingleAccountWallet(sourceWalletId, Eur, currentBalance: 100m);
        var targetWalletId = WalletId.New();
        var archived = Account(targetWalletId, Eur, isArchived: true);
        _gateway.ArrangeAccounts(targetWalletId, archived, Account(targetWalletId, Usd));
        _gateway.EnsureAccountAsync(targetWalletId, Eur, Arg.Any<CancellationToken>()).Returns(archived with { IsArchived = false });
        var command = new CreateTransferCommand(null, null, 10m, Today, SourceAccountId: eurAccount.Id.Value, TargetAccountId: archived.Id.Value);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.TargetAccountId.Should().Be(archived.Id.Value);
        await _gateway.Received(1).EnsureAccountAsync(targetWalletId, Eur, Arg.Any<CancellationToken>());
        await _gateway.DidNotReceive().EnsureAccountAsync(sourceWalletId, Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ReconcilesTheCorrectionsOfBothAccountsAndAddsTheChangeToTheirDeltas()
    {
        var source = WalletId.New();
        var target = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(source, Eur);
        _gateway.ArrangeSingleAccountWallet(target, Eur);
        _correctionsReconciler.ReconcileAsync(AccountOf(target), Arg.Any<IReadOnlyCollection<Operation>>(), Arg.Any<CancellationToken>())
            .Returns(-60m);
        var command = new CreateTransferCommand(source.Value, target.Value, 60m, Today);

        await CreateHandler().Handle(command, CancellationToken.None);

        await _gateway.Received(1).ApplyAccountDeltaAsync(AccountOf(source), new Money(-60m, Eur), Arg.Any<CancellationToken>());
        await _gateway.DidNotReceive().ApplyAccountDeltaAsync(AccountOf(target), Arg.Any<Money>(), Arg.Any<CancellationToken>());
    }
}
