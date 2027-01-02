using FluentAssertions;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// ADR-0017 §4: two valuation bases (Latest on asOf, Historical on a date with fallback to an earlier
/// date), a journal of applied rates and of exclusions with the source amount — never a 1:1 rate.
/// </summary>
public sealed class PlanValuationTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Usdt = new(Guid.NewGuid());
    private static readonly DateOnly AsOf = new(2026, 12, 6);

    private static PlanRateTable Rates() =>
        new PlanRateTable.Builder(Usd, AsOf)
            .WithCode(Usdt, "USDT")
            .WithLatest(Eur, 1.2m, AsOf)
            .WithHistorical(Eur, new DateOnly(2026, 11, 30), 1.1m)
            .Build();

    [Fact]
    public void Target_currency_is_identity_on_both_bases()
    {
        var valuation = new PlanValuation(Rates());

        var latest = valuation.Value(100m, Usd, PlanRateBasis.Latest, null);
        var historical = valuation.Value(100m, Usd, PlanRateBasis.Historical, new DateOnly(2026, 11, 3));

        latest.Should().Be(new PlanAmount(100m, 100m, AsOf, PlanRateBasis.Identity));
        historical.Should().Be(new PlanAmount(100m, 100m, new DateOnly(2026, 11, 3), PlanRateBasis.Identity));
        valuation.AppliedRates.Should().BeEmpty();
        valuation.LatestRatesAsOfDate.Should().Be(AsOf);
    }

    [Fact]
    public void Latest_and_historical_bases_use_their_own_rates_and_are_journaled_once()
    {
        var valuation = new PlanValuation(Rates());

        valuation.Value(100m, Eur, PlanRateBasis.Latest, null).Should().Be(new PlanAmount(100m, 120m, AsOf, PlanRateBasis.Latest));
        valuation.Value(10m, Eur, PlanRateBasis.Latest, null);
        // 2026-12-03 has no own rate: the closest earlier one (2026-11-30) applies, like GetHistoricalRateAsync.
        valuation.Value(100m, Eur, PlanRateBasis.Historical, new DateOnly(2026, 12, 3))
            .Should().Be(new PlanAmount(100m, 110.0m, new DateOnly(2026, 11, 30), PlanRateBasis.Historical));

        valuation.AppliedRates.Should().BeEquivalentTo(new[]
        {
            new PlanAppliedRate(Eur, Usd, 1.2m, AsOf, PlanRateBasis.Latest, PlanRateTable.Source),
            new PlanAppliedRate(Eur, Usd, 1.1m, new DateOnly(2026, 11, 30), PlanRateBasis.Historical, PlanRateTable.Source),
        });
    }

    [Fact]
    public void Missing_rate_gives_null_and_an_exclusion_with_source_amount_and_merged_metrics()
    {
        var valuation = new PlanValuation(Rates());
        var item = PlanItemRef.Occurrence(new PlannedTransactionId(Guid.NewGuid()), new DateOnly(2026, 12, 2), null);

        var amount = valuation.Value(800m, Usdt, PlanRateBasis.Latest, null);
        valuation.Exclude(item, 800m, Usdt, PlanRateBasis.Latest, null, PlanMetric.Schedule);
        valuation.Exclude(item, 800m, Usdt, PlanRateBasis.Latest, null, PlanMetric.Forecast);
        // No rate on or before the date: an earlier-than-history date is not filled by a later rate.
        valuation.Value(5m, Eur, PlanRateBasis.Historical, new DateOnly(2026, 11, 1)).ConvertedAmount.Should().BeNull();

        amount.Should().Be(new PlanAmount(800m, null, null, PlanRateBasis.Latest));
        valuation.Exclusions.Should().ContainSingle();
        var exclusion = valuation.Exclusions[0];
        exclusion.Item.Should().Be(item);
        exclusion.Amount.Should().Be(800m);
        exclusion.CurrencyId.Should().Be(Usdt);
        exclusion.ValuationDate.Should().BeNull();
        exclusion.Reason.Should().Be("Курс валюты USDT недоступен.");
        exclusion.Metrics.Should().Equal(PlanMetric.Schedule, PlanMetric.Forecast);
    }

    [Fact]
    public void Historical_exclusion_names_the_date()
    {
        var valuation = new PlanValuation(Rates());

        valuation.Exclude(PlanItemRef.Operation(new OperationId(Guid.NewGuid()), null), 5m, Usdt,
            PlanRateBasis.Historical, new DateOnly(2026, 12, 2), PlanMetric.ActualHistorical);

        valuation.Exclusions[0].Reason.Should().Be("Курс валюты USDT на дату 2026-12-02 недоступен.");
        valuation.Exclusions[0].ValuationDate.Should().Be(new DateOnly(2026, 12, 2));
    }

    [Fact]
    public async Task Load_reads_latest_as_the_newest_rate_on_or_before_asOf_and_history_in_one_batch_per_currency()
    {
        var lookup = Substitute.For<IExchangeRateLookup>();
        var currencies = Substitute.For<ICurrencyLookup>();
        // #160: the codes are read once (the calculation currency included), not one query per currency.
        currencies.GetAllAsync(Arg.Any<CancellationToken>()).Returns(
            [new CurrencyLookupResult(Eur, "EUR"), new CurrencyLookupResult(Usdt, "USDT"), new CurrencyLookupResult(Usd, "USD")]);
        lookup.GetHistoricalRateAsync(Eur, Usd, AsOf, Arg.Any<CancellationToken>())
            .Returns(((decimal, DateOnly)?)(1.19m, new DateOnly(2026, 12, 4)));
        lookup.GetLatestRateWithDateAsync(Eur, Usd, Arg.Any<CancellationToken>())
            .Returns(((decimal, DateOnly)?)(1.2m, new DateOnly(2026, 12, 5)));
        lookup.GetHistoricalRatesAsync(Eur, Usd, new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 3), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<DateOnly, (decimal Rate, DateOnly RatesAsOfDate)>
            {
                [new DateOnly(2026, 11, 30)] = (1.1m, new DateOnly(2026, 11, 30)),
                [new DateOnly(2026, 12, 3)] = (1.15m, new DateOnly(2026, 12, 3)),
            });
        lookup.GetHistoricalRatesAsync(Usdt, Usd, Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<DateOnly, (decimal Rate, DateOnly RatesAsOfDate)>());

        var table = await PlanRateTable.LoadAsync(
            lookup, currencies, Usd, AsOf,
            [Eur, Usd, Usdt],
            [(Eur, new DateOnly(2026, 12, 3)), (Eur, new DateOnly(2026, 11, 30)), (Usdt, new DateOnly(2026, 12, 1)), (Usd, AsOf)],
            CancellationToken.None);

        table.Latest(Eur).Should().Be(new PlanRate(1.2m, new DateOnly(2026, 12, 5)));
        table.Latest(Usdt).Should().BeNull();
        table.Historical(Eur, new DateOnly(2026, 12, 2)).Should().Be(new PlanRate(1.1m, new DateOnly(2026, 11, 30)));
        table.Historical(Eur, new DateOnly(2026, 12, 3)).Should().Be(new PlanRate(1.15m, new DateOnly(2026, 12, 3)));
        table.Historical(Usdt, new DateOnly(2026, 12, 1)).Should().BeNull();
        table.CodeOf(Usdt).Should().Be("USDT");
        await lookup.Received(1).GetHistoricalRatesAsync(Eur, Usd, Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>());
        await lookup.DidNotReceive().GetHistoricalRatesAsync(Usd, Usd, Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Load_ignores_a_latest_rate_dated_after_asOf()
    {
        var lookup = Substitute.For<IExchangeRateLookup>();
        var currencies = Substitute.For<ICurrencyLookup>();
        lookup.GetHistoricalRateAsync(Eur, Usd, AsOf, Arg.Any<CancellationToken>())
            .Returns(((decimal, DateOnly)?)(1.19m, new DateOnly(2026, 12, 4)));
        lookup.GetLatestRateWithDateAsync(Eur, Usd, Arg.Any<CancellationToken>())
            .Returns(((decimal, DateOnly)?)(1.3m, new DateOnly(2026, 12, 7)));

        var table = await PlanRateTable.LoadAsync(lookup, currencies, Usd, AsOf, [Eur], [], CancellationToken.None);

        table.Latest(Eur).Should().Be(new PlanRate(1.19m, new DateOnly(2026, 12, 4)));
    }
}
