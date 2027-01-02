using FluentAssertions;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// PaymentReleaseService (ADR-0032 §4; contract #159 §1.3; #174 clarifications 2 and 3): the rates of a fact by priority (payment,
/// manual, rate on the operation date — never the current one), a missing rate refusing everything, a repeated request versus an
/// edit of the operation (repeat, decrease, increase, move between wallets, rollback on an error), the wallet lock order.
/// Rates are USD per EUR (1.10 unless said otherwise).
/// </summary>
public sealed class PaymentReleaseServiceTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Gbp = new(Guid.NewGuid());
    private static readonly WalletId Wallet = new(Guid.NewGuid());
    private static readonly WalletId Wallet2 = new(Guid.NewGuid());
    private static readonly AccountId UsdAccount = new(Guid.NewGuid());
    private static readonly AccountId EurAccount = new(Guid.NewGuid());
    private static readonly AccountId Usd2Account = new(Guid.NewGuid());
    private static readonly DateOnly Date = new(2026, 12, 1);

    private readonly OperationId _operation = OperationId.New();
    private readonly IFundsUnitOfWork _unitOfWork = Substitute.For<IFundsUnitOfWork>();

    private static Fund NewFund(CurrencyId? currency = null) => Fund.Create(FundId.New(), "Отпуск", 10_000m, currency ?? Eur, null, null, null);

    private PaymentReleaseService Service(IExchangeRateLookup? rates = null, IWalletBalanceGateway? gateway = null) =>
        FundsTestDoubles.ReleaseService(
            unitOfWork: _unitOfWork,
            rates: rates ?? FundsTestDoubles.HistoricalRates((Eur, Usd, 1.10m)),
            codes: FundsTestDoubles.Codes((Usd, "USD"), (Eur, "EUR"), (Gbp, "GBP")),
            gateway: gateway);

    private PaymentReleaseContext Expense(decimal usd, WalletId? wallet = null, AccountId? account = null, PaymentReleaseIntent intent = PaymentReleaseIntent.Payment) =>
        new(_operation, wallet ?? Wallet, Usd, Date, [new PostingFact(account ?? UsdAccount, wallet ?? Wallet, Usd, -usd, PostingRole.Main)])
        {
            Intent = intent,
        };

    // ---- Rates ----

    [Fact]
    public async Task U2_PaymentRateOfTheSpill_ReleasesTheGeneralPositionFromTwoSourcesWithOneJournalAmount()
    {
        // U2: USD 1000, EUR 100; F: addressed A$ = 110 USD on the USD account, general G = 300 EUR. Expense 300 EUR: EUR 100 + spill
        // USD 220 (covered 200 EUR, payment rate 1.10).
        var fund = NewFund();
        var addressed = fund.Reserve(Wallet, UsdAccount, Usd, 110m);
        var general = fund.Reserve(Wallet, null, Eur, 300m);
        fund.ClearDomainEvents();
        var context = new PaymentReleaseContext(_operation, Wallet, Eur, Date,
        [
            new PostingFact(EurAccount, Wallet, Eur, -100m, PostingRole.Main),
            new PostingFact(UsdAccount, Wallet, Usd, -220m, PostingRole.Spill, 200m, 1.1m),
        ]);

        await Service(rates: FundsTestDoubles.HistoricalRates()).ReleaseAsync(context, [fund], CancellationToken.None);

        addressed.Amount.Should().Be(0m);
        general.Amount.Should().Be(100m);
        fund.LinkedReleases.Select(r => (r.AllocationId, r.SourceAccountId, r.SourceAmount, r.Amount, r.RateKind)).Should().BeEquivalentTo(new[]
        {
            (addressed.Id, UsdAccount, 110m, 110m, ReleaseRateKind.Same),
            (general.Id, EurAccount, 100m, 100m, ReleaseRateKind.Same),
            (general.Id, UsdAccount, 110m, 100m, ReleaseRateKind.Payment),
        });
        fund.DomainEvents.OfType<FundReleased>().Where(e => e.AllocationId == general.Id)
            .Should().ContainSingle("two source lines of one general position make one journal amount").Which.Amount.Should().Be(200m);
    }

    [Fact]
    public async Task RateOnTheOperationDate_IsUsedNotTheCurrentOne()
    {
        var fund = NewFund();
        var general = fund.Reserve(Wallet, null, Eur, 300m);
        var rates = FundsTestDoubles.HistoricalRates((Eur, Usd, 1.10m));
        rates.GetLatestRateWithDateAsync(Arg.Any<CurrencyId>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>())
            .Returns((1.15m, Date));

        await Service(rates).ReleaseAsync(Expense(110m), [fund], CancellationToken.None);

        general.Amount.Should().Be(200m, "110 USD at 1.10 on the operation date = 100 EUR, not 95.65 at the current 1.15");
        var line = fund.LinkedReleases.Single();
        (line.RateKind, line.RateDate).Should().Be((ReleaseRateKind.Historical, (DateOnly?)FundsTestDoubles.RatesDate));
        await rates.Received().GetHistoricalRateAsync(Usd, Eur, Date, Arg.Any<CancellationToken>());
        await rates.DidNotReceiveWithAnyArgs().GetLatestRateWithDateAsync(default, default, default);
        await rates.DidNotReceiveWithAnyArgs().GetRateAsync(default, default, default);
    }

    [Fact]
    public async Task OneCurrency_ReadsNoRateAndNoCurrencyCodes()
    {
        var fund = NewFund(Usd);
        fund.Reserve(Wallet, null, Usd, 300m);
        var rates = Substitute.For<IExchangeRateLookup>();
        var codes = FundsTestDoubles.Codes();
        var service = FundsTestDoubles.ReleaseService(unitOfWork: _unitOfWork, rates: rates, codes: codes);

        await service.ReleaseAsync(Expense(110m), [fund], CancellationToken.None);

        rates.ReceivedCalls().Should().BeEmpty();
        codes.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task MissingRate_ThrowsWithThePairAndTheAmountAndChangesNothing()
    {
        var fund = NewFund(Gbp);
        var general = fund.Reserve(Wallet, null, Gbp, 50m);
        fund.ClearDomainEvents();

        var act = () => Service(FundsTestDoubles.HistoricalRates()).ReleaseAsync(Expense(100m), [fund], CancellationToken.None);

        var error = (await act.Should().ThrowAsync<FundReleaseRateMissingException>()).Which;
        error.Pairs.Should().Equal(("USD", "GBP", 100m));
        error.Message.Should().Contain("USD→GBP (100 USD)");
        general.Amount.Should().Be(50m);
        fund.LinkedReleases.Should().BeEmpty();
        fund.DomainEvents.Should().BeEmpty();
    }

    // ---- Repeat versus edit (#174 clarification 3) ----

    [Fact]
    public async Task Payment_Repeated_DoesNotDistributeAgainAfterTheRateAndThePositionsChanged()
    {
        var fund = NewFund();
        var general = fund.Reserve(Wallet, null, Eur, 300m);
        await Service().ReleaseAsync(Expense(110m), [fund], CancellationToken.None);
        fund.Reserve(Wallet, UsdAccount, Usd, 500m);
        fund.ClearDomainEvents();

        var released = await Service(FundsTestDoubles.HistoricalRates((Eur, Usd, 1.15m)))
            .ReleaseAsync(Expense(110m), [fund], CancellationToken.None);

        released.Should().Be(0m);
        fund.DomainEvents.Should().BeEmpty();
        general.Amount.Should().Be(200m);
    }

    [Fact]
    public async Task Edit_UnchangedFacts_IsARepeatAfterTheRateAndThePositionsChanged()
    {
        var fund = NewFund();
        var general = fund.Reserve(Wallet, null, Eur, 300m);
        await Service().ReleaseAsync(Expense(110m), [fund], CancellationToken.None);
        var addressed = fund.Reserve(Wallet, UsdAccount, Usd, 500m);
        fund.ClearDomainEvents();

        await Service(FundsTestDoubles.HistoricalRates((Eur, Usd, 1.15m)))
            .ReleaseAsync(Expense(110m, intent: PaymentReleaseIntent.Edit) with { PreviousWalletIds = [Wallet] }, [fund], CancellationToken.None);

        fund.DomainEvents.Should().BeEmpty("the stored lines fully explain the unchanged payment");
        (general.Amount, addressed.Amount).Should().Be((200m, 500m));
    }

    [Fact]
    public async Task Edit_AmountDecrease_CancelsTheOldLinesAndAppliesTheNewOnesI3()
    {
        // I3 (service level): 110 → 55 USD — +100 and −50 EUR in one call, G = 250, one line of 50.
        var fund = NewFund();
        var general = fund.Reserve(Wallet, null, Eur, 300m);
        await Service().ReleaseAsync(Expense(110m), [fund], CancellationToken.None);
        fund.ClearDomainEvents();

        await Service().ReleaseAsync(Expense(55m, intent: PaymentReleaseIntent.Edit), [fund], CancellationToken.None);

        general.Amount.Should().Be(250m);
        fund.DomainEvents.OfType<FundReserved>().Should().ContainSingle().Which.Amount.Should().Be(100m);
        fund.DomainEvents.OfType<FundReleased>().Should().ContainSingle().Which.Amount.Should().Be(50m);
        fund.ActivePaymentReleases(_operation).Should().ContainSingle().Which.Amount.Should().Be(50m);
    }

    [Fact]
    public async Task Edit_AmountIncrease_PlansFromTheStateAfterTheVirtualCancellation()
    {
        // The position is 100 EUR, the payment of 55 USD released 50 EUR (50 left). Increased to 165 USD = 150 EUR: planned over
        // 50 + 50 = 100 EUR, so the whole position is released (the rest of the payment stays unreleased).
        var fund = NewFund();
        var general = fund.Reserve(Wallet, null, Eur, 100m);
        await Service().ReleaseAsync(Expense(55m), [fund], CancellationToken.None);
        general.Amount.Should().Be(50m);

        await Service().ReleaseAsync(Expense(165m, intent: PaymentReleaseIntent.Edit), [fund], CancellationToken.None);

        general.Amount.Should().Be(0m);
        var line = fund.ActivePaymentReleases(_operation).Should().ContainSingle().Subject;
        (line.Amount, line.SourceAmount).Should().Be((100m, 110m));
    }

    [Fact]
    public async Task Edit_MoveToAnotherWallet_RestoresTheOldWalletAndReleasesInTheNewOne()
    {
        var fund = NewFund();
        var first = fund.Reserve(Wallet, null, Eur, 300m);
        var second = fund.Reserve(Wallet2, null, Eur, 300m);
        await Service().ReleaseAsync(Expense(110m), [fund], CancellationToken.None);
        var calls = new List<WalletId>();
        _unitOfWork.When(u => u.AcquireWalletLockAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>()))
            .Do(ci => calls.Add(ci.Arg<WalletId>()));
        var moved = Expense(55m, Wallet2, Usd2Account, PaymentReleaseIntent.Edit) with { PreviousWalletIds = [Wallet] };

        await Service().LockAsync(moved.LockedWallets, CancellationToken.None);
        await Service().ReleaseAsync(moved, [fund], CancellationToken.None);

        (first.Amount, second.Amount).Should().Be((300m, 250m));
        fund.ActivePaymentReleases(_operation).Should().ContainSingle().Which.WalletId.Should().Be(Wallet2);
        calls.Should().Equal(new[] { Wallet, Wallet2 }.OrderBy(w => w.Value), "the locks in ascending WalletId order");
    }

    [Fact]
    public async Task Edit_MissingRate_RollsBackEverythingIncludingTheOldDistribution()
    {
        var fund = NewFund();
        var general = fund.Reserve(Wallet, null, Eur, 300m);
        var gbp = fund.Reserve(Wallet, null, Gbp, 100m);
        await Service(FundsTestDoubles.HistoricalRates((Eur, Usd, 1.10m), (Gbp, Usd, 1.25m)))
            .ReleaseAsync(Expense(110m), [fund], CancellationToken.None);
        fund.ClearDomainEvents();

        // Edited to 440 USD: 400 EUR would release the whole EUR position and need GBP for the rest — no GBP rate now.
        var act = () => Service().ReleaseAsync(Expense(440m, intent: PaymentReleaseIntent.Edit), [fund], CancellationToken.None);

        await act.Should().ThrowAsync<FundReleaseRateMissingException>();
        (general.Amount, gbp.Amount).Should().Be((200m, 100m), "the old distribution stays as it was");
        fund.ActivePaymentReleases(_operation).Should().ContainSingle().Which.Amount.Should().Be(100m);
        fund.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task Restore_FirstReleasesAgainAndARepeatIsANoOp()
    {
        // I1/I2 clarification: a repeated deletion writes nothing, the first restore of the operation releases again, a repeated
        // restore is a no-op.
        var fund = NewFund();
        var general = fund.Reserve(Wallet, null, Eur, 300m);
        await Service().ReleaseAsync(Expense(110m), [fund], CancellationToken.None);
        fund.RestorePaymentRelease(_operation).Should().Be(100m);
        fund.RestorePaymentRelease(_operation).Should().Be(0m);
        fund.ClearDomainEvents();

        (await Service().ReleaseAsync(Expense(110m, intent: PaymentReleaseIntent.Restore), [fund], CancellationToken.None)).Should().Be(100m);
        (await Service().ReleaseAsync(Expense(110m, intent: PaymentReleaseIntent.Restore), [fund], CancellationToken.None)).Should().Be(0m);

        general.Amount.Should().Be(200m);
        fund.DomainEvents.OfType<FundReleased>().Should().ContainSingle();
    }

    [Fact]
    public async Task Edit_OldLineOnAnArchivedAccountMixedWithAnActiveOne_RefusesTheEdit()
    {
        var fund = NewFund(Usd);
        var addressed = fund.Reserve(Wallet, UsdAccount, Usd, 50m);
        var general = fund.Reserve(Wallet, null, Usd, 100m);
        await Service().ReleaseAsync(Expense(80m), [fund], CancellationToken.None);
        fund.ClearDomainEvents();
        var gateway = FundsTestDoubles.Gateway(FundsTestDoubles.AccountInfo(UsdAccount, Wallet, Usd, 0m, archived: true));

        var act = () => Service(gateway: gateway).ReleaseAsync(Expense(40m, intent: PaymentReleaseIntent.Edit), [fund], CancellationToken.None);

        await act.Should().ThrowAsync<FundPaymentRestoreBlockedException>();
        (addressed.Amount, general.Amount).Should().Be((0m, 70m));
        fund.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task Factor_ScalesThePartsDownToTheCurrencyDigits()
    {
        var fund = NewFund(Usd);
        var general = fund.Reserve(Wallet, null, Usd, 100m);

        await Service().ReleaseAsync(Expense(100m, intent: PaymentReleaseIntent.Restore) with { Factor = 1m / 3m }, [fund], CancellationToken.None);

        general.Amount.Should().Be(66.67m, "100 × 1/3 = 33.33 (rounded down)");
    }
}
