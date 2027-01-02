using FluentAssertions;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.ExchangeRates.Domain;
using LupexWallet.ExchangeRates.Infrastructure;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.ExchangeRates;

/// <summary>
/// Cross rates (ADR-0012 §5, ADR-0013 §6): rates are stored to the primary currency P = EUR; a pair without
/// a stored quote is rate(from→P) / rate(to→P), the date is the earlier of the two; P→X is the inverse of X→P.
/// Also the GET /exchange-rates/rate query and the IAccountBalanceConverter implementation.
/// </summary>
public sealed class CrossRateTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid()); // primary
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Gbp = new(Guid.NewGuid());
    private static readonly CurrencyId Jpy = new(Guid.NewGuid());

    private static readonly DateTimeOffset Day1 = new(2026, 6, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Day2 = new(2026, 6, 2, 8, 0, 0, TimeSpan.Zero);

    private readonly ILatestExchangeRateRepository _latest = Substitute.For<ILatestExchangeRateRepository>();
    private readonly IHistoricalExchangeRateRepository _historical = Substitute.For<IHistoricalExchangeRateRepository>();
    private readonly List<ExchangeRateQuote> _quotes = [];
    private readonly List<HistoricalExchangeRate> _history = [];
    private readonly IWalletCurrencySet _currencySet = Substitute.For<IWalletCurrencySet>();
    private CurrencyId? _primary = Eur;

    public CrossRateTests()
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

    private void Quote(CurrencyId from, decimal rate, DateTimeOffset fetchedAt) =>
        _quotes.Add(ExchangeRateQuote.Create(from, Eur, new ExchangeRateValue(rate), fetchedAt));

    private void History(CurrencyId from, DateOnly date, decimal rate) =>
        _history.Add(HistoricalExchangeRate.Create(from, Eur, date, new ExchangeRateValue(rate), Day1));

    private ExchangeRateResolver Resolver() => new(_latest, _historical, _currencySet, TestBusinessDate.Utc);

    [Fact]
    public async Task Latest_DirectQuote_IsNotCross()
    {
        Quote(Usd, 0.9m, Day2);

        var rate = await Resolver().GetLatestAsync(Usd, Eur, CancellationToken.None);

        rate.Should().Be(new ResolvedExchangeRate(0.9m, new DateOnly(2026, 6, 2), IsCross: false));
    }

    [Fact]
    public async Task Latest_FromPrimary_IsTheInverse()
    {
        Quote(Usd, 0.8m, Day2);

        var rate = await Resolver().GetLatestAsync(Eur, Usd, CancellationToken.None);

        rate!.Rate.Should().Be(1m / 0.8m);
        rate.RatesAsOfDate.Should().Be(new DateOnly(2026, 6, 2));
        rate.IsCross.Should().BeTrue();
    }

    [Fact]
    public async Task Latest_TwoNonPrimaryCurrencies_IsCrossThroughThePrimaryWithTheEarlierDate()
    {
        Quote(Usd, 0.9m, Day2);   // 1 USD = 0.9 EUR
        Quote(Gbp, 1.2m, Day1);   // 1 GBP = 1.2 EUR

        var rate = await Resolver().GetLatestAsync(Usd, Gbp, CancellationToken.None);

        rate!.Rate.Should().Be(0.9m / 1.2m, "rate(USD→EUR) / rate(GBP→EUR)");
        rate.RatesAsOfDate.Should().Be(new DateOnly(2026, 6, 1), "the earlier of the two dates");
        rate.IsCross.Should().BeTrue();
    }

    [Fact]
    public async Task Latest_OneLegMissing_ReturnsNull()
    {
        Quote(Usd, 0.9m, Day2);

        (await Resolver().GetLatestAsync(Usd, Jpy, CancellationToken.None)).Should().BeNull();
        (await Resolver().GetLatestAsync(Jpy, Usd, CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task Latest_SameCurrency_IsOne()
    {
        var rate = await Resolver().GetLatestAsync(Usd, Usd, CancellationToken.None);

        rate!.Rate.Should().Be(1m);
        rate.IsCross.Should().BeFalse();
    }

    [Fact]
    public async Task Historical_Cross_UsesClosestEarlierRateOfEachLegAndTheEarlierDate()
    {
        History(Usd, new DateOnly(2026, 3, 13), 0.92m);
        History(Usd, new DateOnly(2026, 3, 20), 0.99m);
        History(Gbp, new DateOnly(2026, 3, 12), 1.15m);

        var rate = await Resolver().GetHistoricalAsync(Usd, Gbp, new DateOnly(2026, 3, 14), CancellationToken.None);

        rate.Should().Be(new ResolvedExchangeRate(0.92m / 1.15m, new DateOnly(2026, 3, 12), IsCross: true));
    }

    [Fact]
    public async Task Historical_FromPrimary_IsTheInverse()
    {
        History(Usd, new DateOnly(2026, 3, 13), 0.8m);

        var rate = await Resolver().GetHistoricalAsync(Eur, Usd, new DateOnly(2026, 3, 14), CancellationToken.None);

        rate.Should().Be(new ResolvedExchangeRate(1m / 0.8m, new DateOnly(2026, 3, 13), IsCross: true));
    }

    [Fact]
    public async Task Historical_NoLegOnOrBeforeTheDate_ReturnsNull()
    {
        History(Usd, new DateOnly(2026, 3, 13), 0.92m);
        History(Gbp, new DateOnly(2026, 3, 20), 1.15m);

        (await Resolver().GetHistoricalAsync(Usd, Gbp, new DateOnly(2026, 3, 14), CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task Lookup_UsesCrossRates()
    {
        Quote(Usd, 0.9m, Day2);
        Quote(Gbp, 1.2m, Day1);
        var lookup = new ExchangeRateLookup(_latest, _historical, _currencySet, TestBusinessDate.Utc, new ExchangeRateRequestCache());

        (await lookup.GetRateAsync(Usd, Gbp, CancellationToken.None)).Should().Be(0.75m);
        (await lookup.GetLatestRateWithDateAsync(Usd, Gbp, CancellationToken.None))
            .Should().Be((0.75m, new DateOnly(2026, 6, 1)));
    }

    [Fact]
    public async Task RateQuery_ReturnsPairWithSourceAndCrossFlag_OrNullWithoutRate()
    {
        Quote(Usd, 0.9m, Day2);
        Quote(Gbp, 1.2m, Day1);
        var handler = new GetExchangeRateQueryHandler(_latest, _historical, _currencySet, TestBusinessDate.Utc, new ExchangeRateRequestCache());

        var pair = await handler.Handle(new GetExchangeRateQuery(Usd.Value, Gbp.Value), CancellationToken.None);
        var missing = await handler.Handle(new GetExchangeRateQuery(Usd.Value, Jpy.Value), CancellationToken.None);

        pair.Should().Be(new ExchangeRatePairDto(Usd.Value, Gbp.Value, 0.75m, new DateOnly(2026, 6, 1), "Frankfurter", true));
        missing.Should().BeNull();
    }

    [Fact]
    public async Task Converter_SumsAccountsInTheTargetCurrency_ExcludesAccountsWithoutRate()
    {
        Quote(Usd, 0.9m, Day2);
        Quote(Gbp, 1.2m, Day1);
        var converter = new AccountBalanceConverter(new ExchangeRateLookup(_latest, _historical, _currencySet, TestBusinessDate.Utc, new ExchangeRateRequestCache()));
        var eurAccount = AccountId.New();
        var gbpAccount = AccountId.New();
        var jpyAccount = AccountId.New();

        var result = await converter.ConvertLatestAsync(
            [
                new AccountAmount(eurAccount, Eur, 100m),
                new AccountAmount(AccountId.New(), Usd, 100m),
                new AccountAmount(gbpAccount, Gbp, 0m),
                new AccountAmount(jpyAccount, Jpy, 1000m),
            ],
            Usd,
            CancellationToken.None);

        // EUR→USD = 1/0.9, GBP→USD = 1.2/0.9
        result.Total.Should().Be(100m + 100m * (1m / 0.9m) + 0m);
        result.ExcludedAccountIds.Should().Equal(jpyAccount);
        result.RatesAsOfDate.Should().Be(new DateOnly(2026, 6, 1), "the earliest date of the rates applied");
    }

    [Fact]
    public async Task Converter_AllInTargetCurrency_NeedsNoRateAndHasNoDate()
    {
        var converter = new AccountBalanceConverter(new ExchangeRateLookup(_latest, _historical, _currencySet, TestBusinessDate.Utc, new ExchangeRateRequestCache()));

        var result = await converter.ConvertLatestAsync([new AccountAmount(AccountId.New(), Eur, 42m)], Eur, CancellationToken.None);

        result.Should().BeEquivalentTo(new ConvertedAccountsTotal(42m, null, []));
    }

    // ---- Review W3 R5: only through the CURRENT primary currency ----

    [Fact]
    public async Task Latest_StoredQuoteToAFormerPrimary_IsIgnored_TheRateGoesThroughTheCurrentPrimary()
    {
        _quotes.Add(ExchangeRateQuote.Create(Usd, Gbp, new ExchangeRateValue(0.5m), Day1)); // left over from primary GBP
        Quote(Usd, 0.9m, Day2);
        Quote(Gbp, 1.2m, Day2);

        var rate = await Resolver().GetLatestAsync(Usd, Gbp, CancellationToken.None);

        rate.Should().Be(new ResolvedExchangeRate(0.9m / 1.2m, new DateOnly(2026, 6, 2), IsCross: true));
    }

    [Fact]
    public async Task Latest_QuotesOnlyToAFormerPrimary_GiveNoRate()
    {
        _quotes.Add(ExchangeRateQuote.Create(Usd, Gbp, new ExchangeRateValue(0.5m), Day1));
        _quotes.Add(ExchangeRateQuote.Create(Jpy, Gbp, new ExchangeRateValue(0.005m), Day1));

        (await Resolver().GetLatestAsync(Usd, Jpy, CancellationToken.None)).Should().BeNull(
            "a common target other than the current primary currency is not used");
        (await Resolver().GetLatestAsync(Usd, Gbp, CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task Latest_NoPrimaryCurrency_NoRateBetweenDifferentCurrencies()
    {
        Quote(Usd, 0.9m, Day2);
        _primary = null;

        (await Resolver().GetLatestAsync(Usd, Eur, CancellationToken.None)).Should().BeNull();
        (await Resolver().GetLatestAsync(Usd, Usd, CancellationToken.None))!.Rate.Should().Be(1m);
    }

    [Fact]
    public async Task Historical_StoredRateToAFormerPrimary_IsIgnored()
    {
        _history.Add(HistoricalExchangeRate.Create(Usd, Gbp, new DateOnly(2026, 3, 13), new ExchangeRateValue(0.5m), Day1));
        History(Usd, new DateOnly(2026, 3, 13), 0.9m);
        History(Gbp, new DateOnly(2026, 3, 13), 1.2m);

        var rate = await Resolver().GetHistoricalAsync(Usd, Gbp, new DateOnly(2026, 3, 14), CancellationToken.None);

        rate!.Rate.Should().Be(0.9m / 1.2m);
    }

    // ---- Review W3 R3: a range in one pass ----

    [Fact]
    public async Task HistoricalRange_EqualsThePerDateResolution_ForEveryDate()
    {
        History(Usd, new DateOnly(2026, 3, 10), 0.90m);
        History(Usd, new DateOnly(2026, 3, 13), 0.92m);
        History(Gbp, new DateOnly(2026, 3, 12), 1.15m);
        History(Gbp, new DateOnly(2026, 3, 16), 1.20m);
        var from = new DateOnly(2026, 3, 11);
        var to = new DateOnly(2026, 3, 17);

        foreach (var (a, b) in new[] { (Usd, Gbp), (Eur, Usd), (Usd, Eur), (Gbp, Gbp), (Usd, Jpy) })
        {
            var range = await Resolver().GetHistoricalRangeAsync(a, b, from, to, CancellationToken.None);
            for (var date = from; date <= to; date = date.AddDays(1))
            {
                var single = await Resolver().GetHistoricalAsync(a, b, date, CancellationToken.None);
                range.GetValueOrDefault(date).Should().Be(single, $"{date} for the pair");
            }
        }
    }

    [Fact]
    public async Task HistoricalRange_ReadsAFixedNumberOfQueriesWhateverTheLength()
    {
        History(Usd, new DateOnly(2026, 1, 1), 0.9m);
        History(Gbp, new DateOnly(2026, 1, 1), 1.2m);

        var range = await Resolver().GetHistoricalRangeAsync(Usd, Gbp, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), CancellationToken.None);

        range.Should().HaveCount(365);
        await _historical.ReceivedWithAnyArgs(2).FindClosestBeforeAsync(default, default, default, default);
        await _historical.ReceivedWithAnyArgs(2).ListRangeAsync(default, default, default, default, default);
        await _currencySet.Received(1).GetPrimaryCurrencyIdAsync(Arg.Any<CancellationToken>());
    }
}
