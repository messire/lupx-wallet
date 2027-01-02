using FluentAssertions;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.ExchangeRates.Domain;
using LupexWallet.ExchangeRates.Infrastructure;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using LupexWallet.Wallets.Domain;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.ExchangeRates;

/// <summary>
/// Issue #174 R1: the resolver reads the primary currency and each leg (currency→P, latest / on a date / range) at most once
/// per scope, a missing rate included; a write or a change of the primary currency resets the memo; another scope reads again.
/// </summary>
public sealed class ExchangeRateRequestCacheTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid()); // primary
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Gbp = new(Guid.NewGuid());
    private static readonly CurrencyId Jpy = new(Guid.NewGuid());
    private static readonly DateTimeOffset Fetched = new(2026, 6, 2, 8, 0, 0, TimeSpan.Zero);

    private readonly ILatestExchangeRateRepository _latest = Substitute.For<ILatestExchangeRateRepository>();
    private readonly IHistoricalExchangeRateRepository _historical = Substitute.For<IHistoricalExchangeRateRepository>();
    private readonly IWalletCurrencySet _currencySet = Substitute.For<IWalletCurrencySet>();
    private readonly List<ExchangeRateQuote> _quotes = [];
    private readonly List<HistoricalExchangeRate> _history = [];
    private CurrencyId? _primary = Eur;

    public ExchangeRateRequestCacheTests()
    {
        _latest.FindAsync(Arg.Any<CurrencyId>(), Arg.Any<CurrencyId>(), Arg.Any<CancellationToken>())
            .Returns(call => _quotes.FirstOrDefault(q => q.FromCurrencyId == call.ArgAt<CurrencyId>(0) && q.ToCurrencyId == call.ArgAt<CurrencyId>(1)));
        _historical.FindClosestBeforeAsync(Arg.Any<CurrencyId>(), Arg.Any<CurrencyId>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(call => _history
                .Where(r => r.FromCurrencyId == call.ArgAt<CurrencyId>(0) && r.ToCurrencyId == call.ArgAt<CurrencyId>(1)
                            && r.RateDate <= call.ArgAt<DateOnly>(2))
                .OrderByDescending(r => r.RateDate)
                .FirstOrDefault());
        _historical.ListRangeAsync(Arg.Any<CurrencyId>(), Arg.Any<CurrencyId>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(call => (IReadOnlyList<HistoricalExchangeRate>)_history
                .Where(r => r.FromCurrencyId == call.ArgAt<CurrencyId>(0) && r.ToCurrencyId == call.ArgAt<CurrencyId>(1)
                            && r.RateDate >= call.ArgAt<DateOnly>(2) && r.RateDate <= call.ArgAt<DateOnly>(3))
                .OrderBy(r => r.RateDate)
                .ToList());
        _currencySet.GetPrimaryCurrencyIdAsync(Arg.Any<CancellationToken>()).Returns(_ => _primary);
    }

    private ExchangeRateLookup Lookup(ExchangeRateRequestCache cache) => new(_latest, _historical, _currencySet, TestBusinessDate.Utc, cache);

    private void Quote(CurrencyId from, decimal rate) =>
        _quotes.Add(ExchangeRateQuote.Create(from, Eur, new ExchangeRateValue(rate), Fetched));

    private void History(CurrencyId from, DateOnly date, decimal rate) =>
        _history.Add(HistoricalExchangeRate.Create(from, Eur, date, new ExchangeRateValue(rate), Fetched));

    [Fact]
    public async Task SameLatestPair_ReadTwiceInOneScope_ReadsPrimaryAndLegOnce()
    {
        Quote(Usd, 0.8m);
        var lookup = Lookup(new ExchangeRateRequestCache());

        (await lookup.GetRateAsync(Usd, Eur, CancellationToken.None)).Should().Be(0.8m);
        (await lookup.GetLatestRateWithDateAsync(Usd, Eur, CancellationToken.None)).Should().Be((0.8m, new DateOnly(2026, 6, 2)));

        await _latest.Received(1).FindAsync(Usd, Eur, Arg.Any<CancellationToken>());
        await _currencySet.Received(1).GetPrimaryCurrencyIdAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MissingRate_IsKeptAsMissing_AndNotReadAgainInTheSameScope()
    {
        var lookup = Lookup(new ExchangeRateRequestCache());

        (await lookup.GetRateAsync(Jpy, Eur, CancellationToken.None)).Should().BeNull();
        (await lookup.GetRateAsync(Jpy, Eur, CancellationToken.None)).Should().BeNull();
        (await lookup.GetRateAsync(Eur, Jpy, CancellationToken.None)).Should().BeNull("the inverse needs the same missing leg");

        await _latest.Received(1).FindAsync(Jpy, Eur, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task InversePairAndCross_ReuseTheSameLegs()
    {
        Quote(Usd, 0.8m);
        Quote(Gbp, 1.25m);
        var lookup = Lookup(new ExchangeRateRequestCache());

        (await lookup.GetRateAsync(Usd, Eur, CancellationToken.None)).Should().Be(0.8m);
        (await lookup.GetRateAsync(Eur, Usd, CancellationToken.None)).Should().Be(1m / 0.8m);
        (await lookup.GetRateAsync(Usd, Gbp, CancellationToken.None)).Should().Be(0.8m / 1.25m);
        (await lookup.GetRateAsync(Gbp, Usd, CancellationToken.None)).Should().Be(1.25m / 0.8m);

        await _latest.Received(1).FindAsync(Usd, Eur, Arg.Any<CancellationToken>());
        await _latest.Received(1).FindAsync(Gbp, Eur, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HistoricalRate_KeyedByDate_LatestAndHistoryNeverMixed()
    {
        var friday = new DateOnly(2026, 3, 13);
        var saturday = friday.AddDays(1);
        var monday = friday.AddDays(3);
        Quote(Usd, 0.8m);
        History(Usd, friday, 0.9m);
        History(Usd, monday, 0.95m);
        var lookup = Lookup(new ExchangeRateRequestCache());

        (await lookup.GetHistoricalRateAsync(Usd, Eur, saturday, CancellationToken.None)).Should().Be((0.9m, friday));
        (await lookup.GetHistoricalRateAsync(Usd, Eur, saturday, CancellationToken.None)).Should().Be((0.9m, friday));
        (await lookup.GetHistoricalRateAsync(Usd, Eur, monday, CancellationToken.None)).Should().Be((0.95m, monday));
        (await lookup.GetRateAsync(Usd, Eur, CancellationToken.None)).Should().Be(0.8m, "the latest rate is another key");
        (await lookup.GetHistoricalRatesAsync(Usd, Eur, friday, monday, CancellationToken.None))[saturday].Should().Be((0.9m, friday));
        (await lookup.GetHistoricalRatesAsync(Usd, Eur, friday, monday, CancellationToken.None))[monday].Should().Be((0.95m, monday));

        await _historical.Received(1).FindClosestBeforeAsync(Usd, Eur, saturday, Arg.Any<CancellationToken>());
        await _historical.Received(1).FindClosestBeforeAsync(Usd, Eur, monday, Arg.Any<CancellationToken>());
        await _historical.Received(1).ListRangeAsync(Usd, Eur, friday, monday, Arg.Any<CancellationToken>());
        await _latest.Received(1).FindAsync(Usd, Eur, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Invalidate_AfterAWrite_TurnsAMissingRateIntoTheStoredOne()
    {
        var cache = new ExchangeRateRequestCache();
        var lookup = Lookup(cache);
        (await lookup.GetRateAsync(Jpy, Eur, CancellationToken.None)).Should().BeNull();

        Quote(Jpy, 0.006m);
        (await lookup.GetRateAsync(Jpy, Eur, CancellationToken.None)).Should().BeNull("not reset yet: the memo of the scope answers");
        cache.Invalidate();

        (await lookup.GetRateAsync(Jpy, Eur, CancellationToken.None)).Should().Be(0.006m);
        await _latest.Received(2).FindAsync(Jpy, Eur, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TwoScopes_DoNotShareTheMemo()
    {
        var first = Lookup(new ExchangeRateRequestCache());
        (await first.GetRateAsync(Jpy, Eur, CancellationToken.None)).Should().BeNull();

        Quote(Jpy, 0.006m);

        (await Lookup(new ExchangeRateRequestCache()).GetRateAsync(Jpy, Eur, CancellationToken.None)).Should().Be(0.006m);
        await _latest.Received(2).FindAsync(Jpy, Eur, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NoPrimaryCurrency_IsNotKept_AndTheFirstWalletIsSeenInTheSameScope()
    {
        _primary = null;
        Quote(Usd, 0.8m);
        var lookup = Lookup(new ExchangeRateRequestCache());
        (await lookup.GetRateAsync(Usd, Eur, CancellationToken.None)).Should().BeNull();

        _primary = Eur;

        (await lookup.GetRateAsync(Usd, Eur, CancellationToken.None)).Should().Be(0.8m);
    }

    [Fact]
    public async Task PrimaryCurrencyChange_ResetsTheMemo()
    {
        Quote(Usd, 0.8m);
        var cache = new ExchangeRateRequestCache();
        var lookup = Lookup(cache);
        (await lookup.GetRateAsync(Usd, Eur, CancellationToken.None)).Should().Be(0.8m);

        _primary = Gbp;
        await new PrimaryWalletChangedHandler(Substitute.For<IExchangeRateRefreshSignal>(), cache).Handle(
            new DomainEventNotification<PrimaryWalletChanged>(new PrimaryWalletChanged(WalletId.New(), null)),
            CancellationToken.None);

        (await lookup.GetRateAsync(Usd, Eur, CancellationToken.None)).Should().BeNull("rates are only to the new primary GBP, none is stored");
        await _currencySet.Received(2).GetPrimaryCurrencyIdAsync(Arg.Any<CancellationToken>());
    }
}
