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
/// CreateTransferCommandHandler (ADR-0012 §3, ADR-0013 §7, ADR-0014 §3): перевод между двумя разными счетами — одного или двух
/// кошельков, в одной валюте или с конвертацией; создание счёта получателя (К7), возврат архивного счёта (К10 «Б»),
/// выбор более строгой даты начала учёта из двух счетов и одна транзакция вида Transfer с двумя проводками на обоих счетах.
/// </summary>
public sealed class CreateTransferCommandHandlerTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Jpy = new(Guid.NewGuid());
    private static readonly CurrencyId Kwd = new(Guid.NewGuid());

    private readonly IOperationRepository _operationRepository = Substitute.For<IOperationRepository>();
    private readonly IOperationsUnitOfWork _unitOfWork = Substitute.For<IOperationsUnitOfWork>();
    private readonly IWalletBalanceGateway _gateway = Substitute.For<IWalletBalanceGateway>();
    private readonly IAccountCorrectionsReconciler _correctionsReconciler = Substitute.For<IAccountCorrectionsReconciler>();
    private readonly IExchangeRateLookup _rates = Substitute.For<IExchangeRateLookup>();
    private readonly ICurrencyLookup _currencies = Codes(new Dictionary<CurrencyId, string>
    {
        [Eur] = "EUR", [Usd] = "USD", [Jpy] = "JPY", [Kwd] = "KWD",
    });

    private CreateTransferCommandHandler CreateHandler() =>
        new(_operationRepository, _unitOfWork, _gateway, _correctionsReconciler, Resolver(_gateway), _rates, _currencies, TestBusinessDate.Utc);

    /// <summary>The source is the single account of a migrated wallet (id = wallet id), the target — a wallet.</summary>
    private static CreateTransferCommand WalletToWallet(
        WalletId source, WalletId target, decimal amount, DateOnly date, decimal? targetAmount = null) =>
        new(AccountOf(source).Value, target.Value, amount, date, TargetAmount: targetAmount);

    [Fact]
    public async Task Handle_SourceAccountNotFound_ThrowsAccountReferenceNotFoundException()
    {
        var command = new CreateTransferCommand(Guid.NewGuid(), Guid.NewGuid(), 10m, Today);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<AccountReferenceNotFoundException>();
    }

    [Fact]
    public async Task Handle_TargetAccountOfAnotherWallet_ThrowsAccountReferenceNotFoundException()
    {
        var source = _gateway.ArrangeSingleAccountWallet(WalletId.New(), Eur);
        var target = _gateway.ArrangeSingleAccountWallet(WalletId.New(), Eur);
        var command = new CreateTransferCommand(source.Id.Value, Guid.NewGuid(), 10m, Today, TargetAccountId: target.Id.Value);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<AccountReferenceNotFoundException>();
    }

    [Fact]
    public async Task Handle_NoTarget_ThrowsAccountRequiredException()
    {
        var source = _gateway.ArrangeSingleAccountWallet(WalletId.New(), Eur);
        var command = new CreateTransferCommand(source.Id.Value, null, 10m, Today);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<AccountRequiredException>();
    }

    [Fact]
    public async Task Handle_SameAccount_ThrowsTransferSameAccountException()
    {
        var walletId = WalletId.New();
        var account = _gateway.ArrangeSingleAccountWallet(walletId, Eur);
        var command = new CreateTransferCommand(account.Id.Value, null, 10m, Today, TargetAccountId: account.Id.Value);

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<TransferSameAccountException>();
    }

    [Fact]
    public async Task Handle_DateBeforeStricterAccountingStartDate_ThrowsOperationDateOutOfRangeException()
    {
        var source = WalletId.New();
        var target = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(source, Eur, accountingStartDate: Today.AddDays(-5));
        _gateway.ArrangeSingleAccountWallet(target, Eur, accountingStartDate: Today.AddDays(-2)); // the stricter (later) bound
        var command = WalletToWallet(source, target, 10m, Today.AddDays(-3));

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<OperationDateOutOfRangeException>();
    }

    [Fact]
    public async Task Handle_SameCurrency_AppliesOppositePostingsToBothAccountsAndPersistsOneTransaction()
    {
        var source = WalletId.New();
        var target = WalletId.New();
        _gateway.ArrangeSingleAccountWallet(source, Eur);
        _gateway.ArrangeSingleAccountWallet(target, Eur);
        var command = WalletToWallet(source, target, 60m, Today);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.Amount.Should().Be(60m);
        dto.TargetAmount.Should().Be(60m);
        dto.Rate.Should().Be(1m);
        dto.SourceAccountId.Should().Be(AccountOf(source).Value);
        dto.TargetAccountId.Should().Be(AccountOf(target).Value);
        await _gateway.Received(1).ApplyAccountDeltaAsync(AccountOf(source), new Money(-60m, Eur), Arg.Any<CancellationToken>());
        await _gateway.Received(1).ApplyAccountDeltaAsync(AccountOf(target), new Money(60m, Eur), Arg.Any<CancellationToken>());
        _operationRepository.Received(1).Add(Arg.Is<Operation>(o => o.Kind == OperationKind.Transfer && o.Postings.Count == 2));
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
        var command = new CreateTransferCommand(eurAccount.Id.Value, null, 100m, Today, TargetAccountId: usdAccount.Id.Value);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.CurrencyId.Should().Be(Eur.Value);
        dto.TargetCurrencyId.Should().Be(Usd.Value);
        dto.TargetAmount.Should().Be(108m);
        dto.Rate.Should().Be(1.08m);
        dto.IsManualRate.Should().BeFalse();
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
        var command = new CreateTransferCommand(eurAccount.Id.Value, null, 100m, Today, TargetAccountId: usdAccount.Id.Value, TargetAmount: 110m);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.TargetAmount.Should().Be(110m);
        dto.Rate.Should().Be(1.1m);
        dto.IsManualRate.Should().BeTrue("there is no current rate for the pair");
    }

    [Theory]
    [InlineData(108, false)]
    [InlineData(110, true)]
    public async Task Handle_ClientTargetAmount_IsManualOnlyWhenItDiffersFromTheCurrentRate(decimal targetAmount, bool expectedManual)
    {
        var eurAccount = _gateway.ArrangeSingleAccountWallet(WalletId.New(), Eur);
        var usdAccount = _gateway.ArrangeSingleAccountWallet(WalletId.New(), Usd);
        _rates.GetRateAsync(Eur, Usd, Arg.Any<CancellationToken>()).Returns(1.08m);
        var command = new CreateTransferCommand(
            eurAccount.Id.Value, null, 100m, Today, TargetAccountId: usdAccount.Id.Value, TargetAmount: targetAmount);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.TargetAmount.Should().Be(targetAmount);
        dto.IsManualRate.Should().Be(expectedManual);
    }

    [Fact]
    public async Task Handle_EurToUsdWithoutRateAndWithoutTargetAmount_ThrowsRateRequiredAndChangesNothing()
    {
        var source = WalletId.New();
        var target = WalletId.New();
        var eurAccount = _gateway.ArrangeSingleAccountWallet(source, Eur);
        var usdAccount = _gateway.ArrangeSingleAccountWallet(target, Usd);
        var command = new CreateTransferCommand(eurAccount.Id.Value, null, 100m, Today, TargetAccountId: usdAccount.Id.Value);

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
        var command = WalletToWallet(source, target, 100m, Today, targetAmount: 90m);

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
        var command = new CreateTransferCommand(eurAccount.Id.Value, null, 10m, Today, TargetAccountId: usdAccount.Id.Value);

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
        var command = new CreateTransferCommand(eurAccount.Id.Value, targetWalletId.Value, 30m, Today);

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
        var command = new CreateTransferCommand(eurAccount.Id.Value, targetWalletId.Value, 10m, Today, TargetCurrencyId: Usd.Value);

        var dto = await CreateHandler().Handle(command, CancellationToken.None);

        dto.TargetAccountId.Should().Be(created.Id.Value);
        dto.TargetAmount.Should().Be(15m);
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
        var command = new CreateTransferCommand(eurAccount.Id.Value, targetWalletId.Value, 10m, Today);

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
        var command = new CreateTransferCommand(eurAccount.Id.Value, null, 10m, Today, TargetAccountId: archived.Id.Value);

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
        var command = WalletToWallet(source, target, 60m, Today);

        await CreateHandler().Handle(command, CancellationToken.None);

        await _gateway.Received(1).ApplyAccountDeltaAsync(AccountOf(source), new Money(-60m, Eur), Arg.Any<CancellationToken>());
        await _gateway.DidNotReceive().ApplyAccountDeltaAsync(AccountOf(target), Arg.Any<Money>(), Arg.Any<CancellationToken>());
    }

    // ---- Issue #120: optional fee, one rule of isManualRate ----

    private static ICurrencyLookup Codes(IReadOnlyDictionary<CurrencyId, string> codes)
    {
        var lookup = Substitute.For<ICurrencyLookup>();
        lookup.GetAsync(Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>())
            .Returns(call => codes.TryGetValue(call.ArgAt<CurrencyId>(0), out var code)
                ? new CurrencyLookupResult(call.ArgAt<CurrencyId>(0), code)
                : new CurrencyLookupResult(call.ArgAt<CurrencyId>(0), "XXX"));
        return lookup;
    }

    private (AccountBalanceInfo Source, AccountBalanceInfo Target) ArrangePair(CurrencyId from, CurrencyId to, decimal? rate)
    {
        var source = _gateway.ArrangeSingleAccountWallet(WalletId.New(), from, currentBalance: 1000m);
        var target = _gateway.ArrangeSingleAccountWallet(WalletId.New(), to);
        if (rate is { } r)
        {
            _rates.GetRateAsync(from, to, Arg.Any<CancellationToken>()).Returns(r);
        }

        return (source, target);
    }

    private static CreateTransferCommand Transfer(
        AccountBalanceInfo source, AccountBalanceInfo target, decimal amount, decimal? targetAmount = null, TransferFeeInput? fee = null) =>
        new(source.Id.Value, null, amount, Today, TargetAccountId: target.Id.Value, TargetAmount: targetAmount, Fee: fee);

    [Theory]
    [InlineData(TransferFeeMode.Fixed, "2")]
    [InlineData(TransferFeeMode.Percent, "2")]
    public async Task Handle_SameCurrencyWithFee_DebitsTransferPlusFeeAndCreditsTransfer(TransferFeeMode mode, string value)
    {
        var (source, target) = ArrangePair(Eur, Eur, rate: null);

        var dto = await CreateHandler().Handle(
            Transfer(source, target, 100m, fee: new TransferFeeInput(mode, decimal.Parse(value))), CancellationToken.None);

        dto.Amount.Should().Be(102m, "amount of the read model is the debit G = N + F");
        dto.TransferAmount.Should().Be(100m);
        dto.TargetAmount.Should().Be(100m);
        dto.FeeMode.Should().Be(mode);
        dto.FeeAmount.Should().Be(2m);
        dto.ConversionRate.Should().Be(1m);
        dto.Rate.Should().Be(100m / 102m);
        dto.IsManualRate.Should().BeFalse();
        await _gateway.Received(1).ApplyAccountDeltaAsync(source.Id, new Money(-102m, Eur), Arg.Any<CancellationToken>());
        await _gateway.Received(1).ApplyAccountDeltaAsync(target.Id, new Money(100m, Eur), Arg.Any<CancellationToken>());
        await _rates.DidNotReceive().GetRateAsync(Arg.Any<CurrencyId>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_SameCurrency_ExplicitTargetEqualToTransferAmount_Accepted()
    {
        var (source, target) = ArrangePair(Eur, Eur, rate: null);

        var dto = await CreateHandler().Handle(
            Transfer(source, target, 100m, targetAmount: 100m, fee: new TransferFeeInput(TransferFeeMode.Fixed, 5m)), CancellationToken.None);

        dto.Amount.Should().Be(105m);
        dto.TargetAmount.Should().Be(100m);
    }

    [Fact]
    public async Task Handle_ZeroFee_IsNoFee()
    {
        var (source, target) = ArrangePair(Eur, Eur, rate: null);

        var dto = await CreateHandler().Handle(
            Transfer(source, target, 100m, fee: new TransferFeeInput(TransferFeeMode.Percent, 0m)), CancellationToken.None);

        dto.Amount.Should().Be(100m);
        dto.TargetAmount.Should().Be(100m);
        dto.FeeMode.Should().BeNull();
        dto.FeeAmount.Should().BeNull();
        dto.TransferAmount.Should().Be(100m);
    }

    [Fact]
    public async Task Handle_SameCurrencyWithFee_ClientTargetNotTransferAmount_ThrowsMismatch()
    {
        var (source, target) = ArrangePair(Eur, Eur, rate: null);

        var act = () => CreateHandler().Handle(
            Transfer(source, target, 100m, targetAmount: 98m, fee: new TransferFeeInput(TransferFeeMode.Fixed, 2m)), CancellationToken.None);

        await act.Should().ThrowAsync<TransferTargetAmountMismatchException>();
        _operationRepository.DidNotReceive().Add(Arg.Any<Operation>());
    }

    [Fact]
    public async Task Handle_ConversionFee2Rate11_AutoTarget_110_NotManual()
    {
        var (source, target) = ArrangePair(Eur, Usd, rate: 1.1m);

        var dto = await CreateHandler().Handle(
            Transfer(source, target, 100m, fee: new TransferFeeInput(TransferFeeMode.Fixed, 2m)), CancellationToken.None);

        dto.Amount.Should().Be(102m);
        dto.TransferAmount.Should().Be(100m);
        dto.TargetAmount.Should().Be(110m);
        dto.ConversionRate.Should().Be(1.1m);
        dto.Rate.Should().Be(110m / 102m);
        dto.IsManualRate.Should().BeFalse();
        await _gateway.Received(1).ApplyAccountDeltaAsync(source.Id, new Money(-102m, Eur), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ConversionFee2_ManualTarget105_IsManual()
    {
        var (source, target) = ArrangePair(Eur, Usd, rate: 1.1m);

        var dto = await CreateHandler().Handle(
            Transfer(source, target, 100m, targetAmount: 105m, fee: new TransferFeeInput(TransferFeeMode.Fixed, 2m)), CancellationToken.None);

        dto.TargetAmount.Should().Be(105m);
        dto.ConversionRate.Should().Be(1.05m);
        dto.Rate.Should().Be(105m / 102m);
        dto.IsManualRate.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_ConversionFeeWithoutRate_ManualTargetWorks()
    {
        var (source, target) = ArrangePair(Eur, Usd, rate: null);

        var dto = await CreateHandler().Handle(
            Transfer(source, target, 100m, targetAmount: 105m, fee: new TransferFeeInput(TransferFeeMode.Fixed, 2m)), CancellationToken.None);

        dto.TargetAmount.Should().Be(105m);
        dto.FeeAmount.Should().Be(2m);
        dto.IsManualRate.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_Percent25Of9999_KeepsExactFeeAndDebit_NoRounding()
    {
        var (source, target) = ArrangePair(Eur, Usd, rate: 1.1m);

        var dto = await CreateHandler().Handle(
            Transfer(source, target, 99.99m, fee: new TransferFeeInput(TransferFeeMode.Percent, 2.5m)), CancellationToken.None);

        dto.FeeAmount.Should().Be(2.49975m);
        dto.Amount.Should().Be(102.48975m);
        dto.TransferAmount.Should().Be(99.99m);
        dto.TargetAmount.Should().Be(109.989m, "N × R exactly, never rounded for storage");
        dto.IsManualRate.Should().BeFalse();
    }

    /// <summary>
    /// The one rule of isManualRate (issue #120): T exactly N × R or N × R rounded to the target currency's digits (the
    /// form's prefill) is at the rate; anything else is manual. With and without a fee; T is stored as sent.
    /// </summary>
    [Theory]
    // USD (2): N=99.99 (2.5 % fee on top, T does not depend on it), × 1.1 = 109.989
    [InlineData("USD", "99.99", "2.5", "1.1", "109.99", false)]
    [InlineData("USD", "99.99", "2.5", "1.1", "109.989", false)]
    [InlineData("USD", "99.99", null, "1.1", "109.99", false)]
    [InlineData("USD", "99.99", "2.5", "1.1", "110.00", true)]
    [InlineData("USD", "99.99", "2.5", "1.1", "109.98", true)]
    // Without a fee — the former false «manual rate» of a rounded prefill: 100 × 1.0832123 = 108.32123 → 108.32.
    [InlineData("USD", "100", null, "1.0832123", "108.32", false)]
    [InlineData("USD", "100", null, "1.0832123", "108.33", true)]
    // JPY (0): N=99.99 × 161.37 = 16135.3863 → 16135.
    [InlineData("JPY", "99.99", "2.5", "161.37", "16135", false)]
    [InlineData("JPY", "99.99", "2.5", "161.37", "16135.39", true)]
    [InlineData("JPY", "99.99", "2.5", "161.37", "16136", true)]
    [InlineData("JPY", "100", null, "161.375", "16138", false)]
    // KWD (3): N=99.99 × 0.3302 = 33.016698 → 33.017.
    [InlineData("KWD", "99.99", "2.5", "0.3302", "33.017", false)]
    [InlineData("KWD", "99.99", "2.5", "0.3302", "33.02", true)]
    [InlineData("KWD", "100", null, "0.33025", "33.025", false)]
    public async Task Handle_ClientTargetAmount_OneRuleOfManualRate(
        string code, string transferAmount, string? percent, string rate, string targetAmount, bool expectedManual)
    {
        var targetCurrency = code switch { "JPY" => Jpy, "KWD" => Kwd, _ => Usd };
        var (source, target) = ArrangePair(Eur, targetCurrency, rate: Parse(rate));
        var fee = percent is null ? null : new TransferFeeInput(TransferFeeMode.Percent, Parse(percent));

        var dto = await CreateHandler().Handle(
            Transfer(source, target, Parse(transferAmount), targetAmount: Parse(targetAmount), fee: fee), CancellationToken.None);

        dto.TargetAmount.Should().Be(Parse(targetAmount), "the credited amount is stored as sent");
        dto.IsManualRate.Should().Be(expectedManual);
    }

    [Theory]
    [InlineData(TransferFeeMode.Fixed, "-1")]
    [InlineData(TransferFeeMode.Percent, "100")]
    [InlineData(TransferFeeMode.Percent, "150")]
    [InlineData(TransferFeeMode.Percent, "-2")]
    public async Task Handle_InvalidFee_ThrowsBeforeAnythingIsTouched(TransferFeeMode mode, string value)
    {
        var walletId = WalletId.New();
        var source = _gateway.ArrangeSingleAccountWallet(WalletId.New(), Eur, currentBalance: 1000m);
        var command = new CreateTransferCommand(
            source.Id.Value, walletId.Value, 100m, Today, TargetCurrencyId: Usd.Value,
            Fee: new TransferFeeInput(mode, Parse(value)));

        var act = () => CreateHandler().Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<TransferFeeInvalidException>();
        await _gateway.DidNotReceive().GetAccountAsync(Arg.Any<AccountId>(), Arg.Any<CancellationToken>());
        await _gateway.DidNotReceive().EnsureAccountAsync(Arg.Any<WalletId>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>());
        await _gateway.DidNotReceive().ApplyAccountDeltaAsync(Arg.Any<AccountId>(), Arg.Any<Money>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().AcquireWalletLocksAsync(Arg.Any<IEnumerable<WalletId>>(), Arg.Any<CancellationToken>());
        _operationRepository.DidNotReceive().Add(Arg.Any<Operation>());
    }

    [Fact]
    public async Task Handle_NonPositiveClientTarget_WithFee_Throws()
    {
        var (source, target) = ArrangePair(Eur, Usd, rate: 1.1m);

        var act = () => CreateHandler().Handle(
            Transfer(source, target, 100m, targetAmount: 0m, fee: new TransferFeeInput(TransferFeeMode.Fixed, 2m)), CancellationToken.None);

        await act.Should().ThrowAsync<TransferTargetAmountMustBePositiveException>();
        _operationRepository.DidNotReceive().Add(Arg.Any<Operation>());
    }

    [Fact]
    public async Task Handle_TransferTimesRateOverflow_ThrowsOutOfRange()
    {
        var (source, target) = ArrangePair(Eur, Usd, rate: 1000m);

        var act = () => CreateHandler().Handle(
            Transfer(source, target, 100000000000000000000000000m, fee: new TransferFeeInput(TransferFeeMode.Fixed, 1m)),
            CancellationToken.None);

        await act.Should().ThrowAsync<TransferAmountOutOfRangeException>();
        _operationRepository.DidNotReceive().Add(Arg.Any<Operation>());
    }

    [Fact]
    public async Task Handle_DebitNotRepresentable_ThrowsOutOfRange_BeforeAnythingIsTouched()
    {
        var (source, target) = ArrangePair(Eur, Eur, rate: null);

        var act = () => CreateHandler().Handle(
            Transfer(source, target, 79228162514264337593543950335m, fee: new TransferFeeInput(TransferFeeMode.Fixed, 0.5m)),
            CancellationToken.None);

        await act.Should().ThrowAsync<TransferAmountOutOfRangeException>();
        await _unitOfWork.DidNotReceive().AcquireWalletLocksAsync(Arg.Any<IEnumerable<WalletId>>(), Arg.Any<CancellationToken>());
        _operationRepository.DidNotReceive().Add(Arg.Any<Operation>());
    }

    [Fact]
    public async Task Handle_PercentFeeNotRepresentable_ThrowsFeeInvalid()
    {
        var (source, target) = ArrangePair(Eur, Eur, rate: null);

        var act = () => CreateHandler().Handle(
            Transfer(source, target, 0.1234567890123456789012345678m, fee: new TransferFeeInput(TransferFeeMode.Percent, 1.5m)),
            CancellationToken.None);

        await act.Should().ThrowAsync<TransferFeeInvalidException>();
    }

    private static decimal Parse(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
}
