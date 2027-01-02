using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// #160: <see cref="ReserveReleaseSimulator.SimulatePayments"/> — forecast payments in date order, each planned by
/// <see cref="PaymentReleasePlanner.Plan"/> over the virtual positions left by the earlier ones (contract #159/#160, U8, R3, R4).
/// </summary>
public sealed class ReserveReleaseSimulatorPositionsTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Gbp = new(Guid.NewGuid());
    private static readonly WalletId W = WalletId.New();
    private static readonly AccountId UsdAccount = AccountId.New();
    private static readonly DateOnly Day = new(2026, 12, 10);

    private static ReleaseRates Rates(decimal usdPerEur) => new(
        new Dictionary<(CurrencyId, CurrencyId), ReleaseRate>
        {
            [(Usd, Eur)] = ForecastReleaseRate.Current(1m / usdPerEur, Day),
            [(Eur, Usd)] = ForecastReleaseRate.Current(usdPerEur, Day),
        },
        new Dictionary<CurrencyId, string> { [Usd] = "USD", [Eur] = "EUR", [Gbp] = "GBP" });

    private static ForecastReleasePayment Pay(string key, DateOnly date, decimal amount, params FundId[] funds) =>
        new(key, date, W, UsdAccount, Usd, amount, funds);

    [Fact]
    public void U8_TheForecastOfAPaymentEqualsItsFact_PlannedWithTheSameRate()
    {
        var fund = FundId.New();
        var g = new ReservePosition(Guid.NewGuid(), fund, W, null, Eur, 300m);
        var funds = new[] { new ReleasableFund(fund, DateTimeOffset.UnixEpoch, [g]) };

        var forecast = ReserveReleaseSimulator.SimulatePayments(funds, [Pay("a", Day, 110m, fund)], Rates(1.10m));
        var fact = PaymentReleasePlanner.Plan(
            new PaymentReleaseRequest(W, [new PaymentShare(UsdAccount, Usd, 110m)]), funds, Rates(1.10m));

        forecast.Outcomes.Single().Releases.Should().Equal(fact.Releases);
        forecast.Outcomes.Single().SourceReleased.Should().Be(110m);
        forecast.RemainingFunds.Single().Positions.Single().Amount.Should().Be(200m);
    }

    [Fact]
    public void Payments_InDateOrder_NeverReleaseAPositionTwice()
    {
        var fund = FundId.New();
        var g = new ReservePosition(Guid.NewGuid(), fund, W, null, Usd, 400m);
        var result = ReserveReleaseSimulator.SimulatePayments(
            [new ReleasableFund(fund, DateTimeOffset.UnixEpoch, [g])],
            [Pay("late", Day.AddDays(1), 300m, fund), Pay("early", Day, 300m, fund)],
            ReleaseRates.None);

        result.Outcomes.Select(o => (o.Key, o.SourceReleased)).Should().Equal(("early", 300m), ("late", 100m));
    }

    [Fact]
    public void R4_AMissingRate_ReleasesNothing_NamesThePairAndTheAmount_AndKeepsThePositionForTheNextPayment()
    {
        var fund = FundId.New();
        var g = new ReservePosition(Guid.NewGuid(), fund, W, null, Gbp, 50m);
        var result = ReserveReleaseSimulator.SimulatePayments(
            [new ReleasableFund(fund, DateTimeOffset.UnixEpoch, [g])], [Pay("a", Day, 100m, fund)], Rates(1.10m));

        var outcome = result.Outcomes.Single();
        outcome.IsComplete.Should().BeFalse();
        outcome.Releases.Should().BeEmpty();
        outcome.MissingRates.Should().Equal(new MissingCoverageRate(Usd, Gbp, 100m));
        result.RemainingFunds.Single().Positions.Single().Amount.Should().Be(50m);
    }

    [Fact]
    public void AFundNotLinkedToThePayment_IsNeverTouched()
    {
        var linked = FundId.New();
        var other = FundId.New();
        var result = ReserveReleaseSimulator.SimulatePayments(
            [
                new ReleasableFund(linked, DateTimeOffset.UnixEpoch, [new ReservePosition(Guid.NewGuid(), linked, W, null, Usd, 10m)]),
                new ReleasableFund(other, DateTimeOffset.UnixEpoch, [new ReservePosition(Guid.NewGuid(), other, W, null, Usd, 500m)]),
            ],
            [Pay("a", Day, 100m, linked)],
            ReleaseRates.None);

        result.Outcomes.Single().SourceReleased.Should().Be(10m);
        result.RemainingFunds.Single(f => f.FundId == other).Positions.Single().Amount.Should().Be(500m);
    }
}
