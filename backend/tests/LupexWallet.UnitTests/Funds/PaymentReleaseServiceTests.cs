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
    private readonly IFundRepository _repository = Substitute.For<IFundRepository>();
    private readonly Dictionary<OperationId, PaymentReleaseFact> _facts = [];
    private readonly List<Fund> _funds = [];

    public PaymentReleaseServiceTests()
    {
        // The processed payment facts live across the calls of one test (as in the database); RestoreAsync sees _funds.
        _repository.FindPaymentReleaseFactAsync(Arg.Any<OperationId>(), Arg.Any<CancellationToken>())
            .Returns(ci => _facts.GetValueOrDefault(ci.Arg<OperationId>()));
        _repository.When(r => r.AddPaymentReleaseFact(Arg.Any<PaymentReleaseFact>()))
            .Do(ci => _facts.Add(ci.Arg<PaymentReleaseFact>().OperationId, ci.Arg<PaymentReleaseFact>()));
        _repository.GetActiveWithLinkedReleaseAsync(Arg.Any<OperationId>(), Arg.Any<CancellationToken>())
            .Returns(ci => (IReadOnlyList<Fund>)_funds.Where(f => f.ActivePaymentReleases(ci.Arg<OperationId>()).Count > 0).ToList());
    }

    private Fund NewFund(CurrencyId? currency = null)
    {
        var fund = Fund.Create(FundId.New(), "Отпуск", 10_000m, currency ?? Eur, null, null, null);
        _funds.Add(fund);
        return fund;
    }

    private PaymentReleaseService Service(IExchangeRateLookup? rates = null, IWalletBalanceGateway? gateway = null) =>
        FundsTestDoubles.ReleaseService(
            repository: _repository,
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
        (await Service().RestoreAsync(_operation, CancellationToken.None)).Should().Be(100m);
        (await Service().RestoreAsync(_operation, CancellationToken.None)).Should().Be(0m);
        fund.ClearDomainEvents();

        (await Service().ReleaseAsync(Expense(110m, intent: PaymentReleaseIntent.Restore), [fund], CancellationToken.None)).Should().Be(100m);
        (await Service().ReleaseAsync(Expense(110m, intent: PaymentReleaseIntent.Restore), [fund], CancellationToken.None)).Should().Be(0m);

        general.Amount.Should().Be(200m);
        fund.DomainEvents.OfType<FundReleased>().Should().ContainSingle();
    }

    // ---- Repeat by the payment facts as a whole (critic GPT_FIX 0201 of #174) ----

    [Theory]
    [InlineData(30)]
    [InlineData(0)]
    public async Task PartlyOrNotReleasedPayment_TopUpAndRateChange_RepeatEditOrRestoreRepeat_TakeNothingMore(int reserved)
    {
        // 110 USD = 100 EUR paid; the fund held 30 EUR (or nothing): 30 (or 0) released, 70 (or 100) EUR of the payment uncovered.
        // The reserve is topped up by 100 EUR and the rate changes: a repeated payment, an edit with the same facts (a description
        // edit) and a repeated restore change neither the nominal nor the journal.
        var fund = NewFund();
        if (reserved > 0)
        {
            fund.Reserve(Wallet, null, Eur, reserved);
        }

        (await Service().ReleaseAsync(Expense(110m), [fund], CancellationToken.None)).Should().Be(reserved);
        _facts.Should().ContainKey(_operation, "the payment is processed even when it released nothing");
        var general = fund.Reserve(Wallet, null, Eur, 100m);
        var nominal = general.Amount;
        var lines = fund.LinkedReleases.Select(r => r.ToLine()).ToList();
        fund.ClearDomainEvents();
        var later = Service(FundsTestDoubles.HistoricalRates((Eur, Usd, 1.15m)));

        (await later.ReleaseAsync(Expense(110m), [fund], CancellationToken.None)).Should().Be(0m, "a repeated payment");
        (await later.ReleaseAsync(Expense(110m, intent: PaymentReleaseIntent.Edit) with { PreviousWalletIds = [Wallet] }, [fund], CancellationToken.None))
            .Should().Be(0m, "an edit of the description only: the same payment facts");
        (await later.ReleaseAsync(Expense(110.00m, intent: PaymentReleaseIntent.Restore), [fund], CancellationToken.None))
            .Should().Be(0m, "a restore of a payment that still counts");

        general.Amount.Should().Be(nominal);
        fund.LinkedReleases.Select(r => r.ToLine()).Should().Equal(lines);
        fund.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task PartlyReleasedPayment_ChangedFacts_ArePlannedAgainFromTheToppedUpReserve()
    {
        // The counterpart: a changed payment (110 → 99 USD) is no repeat — planned again over 30 + 100 EUR: 90 EUR.
        var fund = NewFund();
        var general = fund.Reserve(Wallet, null, Eur, 30m);
        await Service().ReleaseAsync(Expense(110m), [fund], CancellationToken.None);
        fund.Reserve(Wallet, null, Eur, 100m);

        await Service().ReleaseAsync(Expense(99m, intent: PaymentReleaseIntent.Edit), [fund], CancellationToken.None);

        general.Amount.Should().Be(40m, "130 − 99 / 1.10");
        _facts[_operation].Fingerprint.Should().Be(PaymentReleaseService.FingerprintOf(Expense(99m)));
    }

    [Fact]
    public async Task TwoFunds30And70_RepeatIsANoOp_DecreaseTo30ReleasesAtMost30InTotal()
    {
        var older = NewFund(Usd);
        var newer = NewFund(Usd);
        var first = older.Reserve(Wallet, null, Usd, 30m);
        var second = newer.Reserve(Wallet, null, Usd, 70m);
        (await Service().ReleaseAsync(Expense(100m), [older, newer], CancellationToken.None)).Should().Be(100m);
        older.Reserve(Wallet, null, Usd, 50m);
        newer.Reserve(Wallet, null, Usd, 50m);
        older.ClearDomainEvents();
        newer.ClearDomainEvents();

        (await Service().ReleaseAsync(Expense(100m, intent: PaymentReleaseIntent.Edit), [older, newer], CancellationToken.None)).Should().Be(0m);
        (await Service().ReleaseAsync(Expense(100m), [older, newer], CancellationToken.None)).Should().Be(0m);
        older.DomainEvents.Concat(newer.DomainEvents).Should().BeEmpty("the repeat touches neither fund");

        await Service().ReleaseAsync(Expense(30m, intent: PaymentReleaseIntent.Edit), [older, newer], CancellationToken.None);

        var active = older.ActivePaymentReleases(_operation).Concat(newer.ActivePaymentReleases(_operation)).ToList();
        active.Sum(r => r.SourceAmount).Should().Be(30m, "the whole payment is planned once over both funds, not per fund");
        (first.Amount, second.Amount).Should().Be((50m, 120m), "the older fund takes the 30 (80 − 30); the newer one gets its 70 back");
    }

    [Fact]
    public async Task Restore_OfAPaymentThatReleasedNothing_AfterTheDeletion_DistributesOnce()
    {
        var fund = NewFund(Usd);
        var service = Service();
        await service.ReleaseAsync(Expense(100m), [fund], CancellationToken.None);
        (await service.RestoreWithOutcomeAsync(_operation, CancellationToken.None)).Should().Be(new PaymentReleaseOutcome(0m, true), "the facts are cancelled");
        (await service.RestoreWithOutcomeAsync(_operation, CancellationToken.None)).Changed.Should().BeFalse("a repeated deletion writes nothing");
        var general = fund.Reserve(Wallet, null, Usd, 40m);

        (await service.ReleaseAsync(Expense(100m, intent: PaymentReleaseIntent.Restore), [fund], CancellationToken.None)).Should().Be(40m);
        (await service.ReleaseAsync(Expense(100m, intent: PaymentReleaseIntent.Restore), [fund], CancellationToken.None)).Should().Be(0m);

        general.Amount.Should().Be(0m);
    }

    [Fact]
    public async Task WithoutProcessedFacts_TheFormerRuleOverAllTheFundsApplies()
    {
        // A payment processed before the facts were kept (no row after the migration): an edit whose lines of both funds together
        // fully explain the payment is a repeat; the first processing stores the facts.
        var older = NewFund(Usd);
        var newer = NewFund(Usd);
        older.Reserve(Wallet, null, Usd, 30m);
        newer.Reserve(Wallet, null, Usd, 70m);
        await Service().ReleaseAsync(Expense(100m), [older, newer], CancellationToken.None);
        _facts.Clear();
        older.ClearDomainEvents();
        newer.ClearDomainEvents();

        (await Service().ReleaseAsync(Expense(100m, intent: PaymentReleaseIntent.Edit), [older, newer], CancellationToken.None)).Should().Be(0m);

        older.DomainEvents.Concat(newer.DomainEvents).Should().BeEmpty();
        _facts.Should().BeEmpty("a repeat writes nothing");
    }

    [Fact]
    public void Fingerprint_IsOfThePaymentFacts_NotOfTheScale()
    {
        PaymentReleaseService.FingerprintOf(Expense(100m)).Should().Be(PaymentReleaseService.FingerprintOf(Expense(100.00m)));
        PaymentReleaseService.FingerprintOf(Expense(100m) with { Factor = 0.5m }).Should().Be(PaymentReleaseService.FingerprintOf(Expense(100m)));
        PaymentReleaseService.FingerprintOf(Expense(100m)).Should().NotBe(PaymentReleaseService.FingerprintOf(Expense(99.99m)));
        PaymentReleaseService.FingerprintOf(Expense(100m)).Should().NotBe(PaymentReleaseService.FingerprintOf(Expense(100m, account: EurAccount)));
        PaymentReleaseService.FingerprintOf(Expense(100m)).Should().NotBe(PaymentReleaseService.FingerprintOf(Expense(100m) with { OperationDate = Date.AddDays(1) }));
        PaymentReleaseService.FingerprintOf(Expense(100m)).Should().NotBe(PaymentReleaseService.FingerprintOf(Expense(100m) with { ManualRate = 1.2m, ManualRateCurrencyId = Eur }));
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
