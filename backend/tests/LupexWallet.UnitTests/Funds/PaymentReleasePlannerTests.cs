using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// ADR-0032 §4 and the contract #159/#160 (C0, examples U1–U8): the single pure release rule <see cref="PaymentReleasePlanner.Plan"/>.
/// Rates in the examples are "USD per EUR" as in the ADR.
/// </summary>
public sealed class PaymentReleasePlannerTests
{
    private static readonly CurrencyId Usd = new(Guid.Parse("00000000-0000-0000-0000-0000000000a1"));
    private static readonly CurrencyId Eur = new(Guid.Parse("00000000-0000-0000-0000-0000000000a2"));
    private static readonly CurrencyId Gbp = new(Guid.Parse("00000000-0000-0000-0000-0000000000a3"));

    private static readonly WalletId Wallet = new(Guid.Parse("20000000-0000-0000-0000-000000000001"));
    private static readonly WalletId OtherWallet = new(Guid.Parse("20000000-0000-0000-0000-000000000002"));
    private static readonly AccountId UsdAccount = new(Guid.Parse("10000000-0000-0000-0000-000000000001"));
    private static readonly AccountId EurAccount = new(Guid.Parse("10000000-0000-0000-0000-000000000002"));
    private static readonly AccountId OtherWalletAccount = new(Guid.Parse("10000000-0000-0000-0000-000000000003"));

    private static readonly FundId F = new(Guid.Parse("30000000-0000-0000-0000-000000000001"));
    private static readonly FundId F2 = new(Guid.Parse("30000000-0000-0000-0000-000000000002"));
    private static readonly FundId F3 = new(Guid.Parse("30000000-0000-0000-0000-000000000003"));

    private static readonly DateTimeOffset Older = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Newer = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly Dictionary<CurrencyId, string> Codes = new() { [Usd] = "USD", [Eur] = "EUR", [Gbp] = "GBP" };

    private static readonly Guid A = Guid.Parse("40000000-0000-0000-0000-00000000000a");
    private static readonly Guid G = Guid.Parse("40000000-0000-0000-0000-00000000000b");
    private static readonly Guid G2 = Guid.Parse("40000000-0000-0000-0000-00000000000c");

    /// <summary>USD→EUR and EUR→USD from "USD per EUR" of the given kind; GBP has no rate.</summary>
    private static ReleaseRates Rates(decimal eurUsd = 1.10m, ReleaseRateKind kind = ReleaseRateKind.Historical, DateOnly? asOf = null) =>
        new(
            new Dictionary<(CurrencyId, CurrencyId), ReleaseRate>
            {
                [(Eur, Usd)] = new(eurUsd, kind, asOf),
                [(Usd, Eur)] = new(1m / eurUsd, kind, asOf),
            },
            Codes);

    private static ReservePosition Position(Guid id, FundId fund, AccountId? account, CurrencyId currency, decimal amount, WalletId? wallet = null) =>
        new(id, fund, wallet ?? Wallet, account, currency, amount);

    private static ReleasableFund Fund(FundId id, DateTimeOffset createdAt, params ReservePosition[] positions) => new(id, createdAt, positions);

    private static PaymentReleaseRequest Payment(params PaymentShare[] shares) => new(Wallet, shares);

    private static PlannedRelease Line(PaymentReleasePlan plan, Guid allocationId, AccountId source) =>
        plan.Releases.Single(r => r.AllocationId == allocationId && r.SourceAccountId == source);

    [Fact]
    public void U1_AddressedFirstThenGeneral_SameCurrency_NoRate()
    {
        var plan = PaymentReleasePlanner.Plan(
            Payment(new PaymentShare(EurAccount, Eur, 250m)),
            [Fund(F, Older, Position(A, F, EurAccount, Eur, 100m), Position(G, F, null, Eur, 200m))],
            ReleaseRates.None);

        plan.MissingRates.Should().BeEmpty();
        plan.Releases.Should().HaveCount(2);
        plan.Releases[0].Should().Be(new PlannedRelease(F, A, EurAccount, 100m, 100m, ReleaseRate.Same));
        plan.Releases[1].Should().Be(new PlannedRelease(F, G, EurAccount, 150m, 150m, ReleaseRate.Same));
        plan.Releases.Should().OnlyContain(r => r.Rate.Kind == ReleaseRateKind.Same);
    }

    private static PaymentReleasePlan U2Plan(ReleaseRateKind kind) =>
        PaymentReleasePlanner.Plan(
            // Expense 300 EUR: EUR 100 from the EUR account, the spill USD 220 (covered 200 EUR, payment rate 1.10).
            Payment(new PaymentShare(EurAccount, Eur, 100m), new PaymentShare(UsdAccount, Usd, 220m)),
            [Fund(F, Older, Position(A, F, UsdAccount, Usd, 110m), Position(G, F, null, Eur, 300m))],
            Rates(220m / 200m, kind));

    [Fact]
    public void U2_SpillPart_AddressedOnItsAccount_ThenGeneralByPaymentRate_TwoSourceLinesOfOneGeneralPosition()
    {
        var plan = U2Plan(ReleaseRateKind.Payment);

        plan.MissingRates.Should().BeEmpty();
        plan.Releases.Should().HaveCount(3);
        Line(plan, A, UsdAccount).Should().BeEquivalentTo(new { SourceAmount = 110m, Amount = 110m, Rate = ReleaseRate.Same });
        Line(plan, G, EurAccount).Should().BeEquivalentTo(new { SourceAmount = 100m, Amount = 100m, Rate = ReleaseRate.Same });
        var converted = Line(plan, G, UsdAccount);
        converted.SourceAmount.Should().Be(110m);
        converted.Amount.Should().Be(100m);
        converted.Rate.Kind.Should().Be(ReleaseRateKind.Payment);

        // One general position, two source lines; together 200 EUR, so G keeps 100 EUR of its 300.
        plan.Releases.Where(r => r.AllocationId == G).Sum(r => r.Amount).Should().Be(200m);
    }

    [Fact]
    public void U3_MissingRate_ReportsPairAndAmount_AndReleasesNothing()
    {
        var plan = PaymentReleasePlanner.Plan(
            Payment(new PaymentShare(UsdAccount, Usd, 100m)),
            [Fund(F, Older, Position(G, F, null, Gbp, 50m))],
            Rates());

        plan.Releases.Should().BeEmpty();
        plan.IsComplete.Should().BeFalse();
        plan.MissingRates.Should().Equal(new MissingCoverageRate(Usd, Gbp, 100m));
    }

    [Fact]
    public void U3_MissingRate_AnyPosition_NoPartialPlan()
    {
        // The EUR position alone could be released; the GBP one has no rate → the whole plan is refused.
        var plan = PaymentReleasePlanner.Plan(
            Payment(new PaymentShare(UsdAccount, Usd, 100m)),
            [Fund(F, Older, Position(G, F, null, Eur, 10m), Position(G2, F, null, Gbp, 50m))],
            Rates());

        plan.Releases.Should().BeEmpty();
        plan.MissingRates.Should().ContainSingle().Which.Should().Be(new MissingCoverageRate(Usd, Gbp, 89m));
    }

    [Fact]
    public void U3_NoRateNeeded_WhenThePartIsSpentBeforeThePosition()
    {
        // The part is spent on the same-currency position first, nothing is left for GBP → no rate needed.
        var plan = PaymentReleasePlanner.Plan(
            Payment(new PaymentShare(EurAccount, Eur, 30m)),
            [Fund(F, Older, Position(G, F, null, Eur, 30m), Position(G2, F, null, Gbp, 50m))],
            ReleaseRates.None);

        plan.MissingRates.Should().BeEmpty();
        plan.Releases.Should().ContainSingle().Which.Should().Be(new PlannedRelease(F, G, EurAccount, 30m, 30m, ReleaseRate.Same));
    }

    [Fact]
    public void U4_OlderFundFirst_WhateverTheInputOrder()
    {
        var plan = PaymentReleasePlanner.Plan(
            Payment(new PaymentShare(EurAccount, Eur, 40m)),
            [Fund(F2, Newer, Position(G2, F2, null, Eur, 30m)), Fund(F, Older, Position(G, F, null, Eur, 30m))],
            ReleaseRates.None);

        plan.Releases.Should().Equal(
            new PlannedRelease(F, G, EurAccount, 30m, 30m, ReleaseRate.Same),
            new PlannedRelease(F2, G2, EurAccount, 10m, 10m, ReleaseRate.Same));
    }

    [Fact]
    public void U5_ConvertedRelease_RoundedDown_SourceIsTheWholePart()
    {
        var plan = PaymentReleasePlanner.Plan(
            Payment(new PaymentShare(UsdAccount, Usd, 10.00m)),
            [Fund(F, Older, Position(G, F, null, Eur, 100m))],
            Rates(1.1m, ReleaseRateKind.Historical, new DateOnly(2026, 12, 1)));

        var line = plan.Releases.Should().ContainSingle().Subject;
        line.Amount.Should().Be(9.09m);
        line.SourceAmount.Should().Be(10.00m);
        line.Rate.Kind.Should().Be(ReleaseRateKind.Historical);
        line.Rate.AsOf.Should().Be(new DateOnly(2026, 12, 1));
    }

    [Fact]
    public void U6_PositionSmallerThanThePart_ReleasesTheWholeRest_TakesCeilFromThePart()
    {
        var plan = PaymentReleasePlanner.Plan(
            Payment(new PaymentShare(UsdAccount, Usd, 100m)),
            [Fund(F, Older, Position(G, F, null, Eur, 5m))],
            Rates(1.1m));

        var line = plan.Releases.Should().ContainSingle().Subject;
        line.Amount.Should().Be(5m);
        line.SourceAmount.Should().Be(5.50m);
    }

    [Fact]
    public void U6_RestOfThePartGoesToTheNextPosition()
    {
        // 100 USD: 5.50 USD release G (5 EUR) fully, the remaining 94.50 USD → 85.90 EUR of G2 (rounded down).
        var plan = PaymentReleasePlanner.Plan(
            Payment(new PaymentShare(UsdAccount, Usd, 100m)),
            [Fund(F, Older, Position(G, F, null, Eur, 5m), Position(G2, F, null, Eur, 500m))],
            Rates(1.1m));

        Line(plan, G, UsdAccount).Should().BeEquivalentTo(new { SourceAmount = 5.50m, Amount = 5m });
        Line(plan, G2, UsdAccount).Should().BeEquivalentTo(new { SourceAmount = 94.50m, Amount = 85.90m });
    }

    [Fact]
    public void U7_OnlyPositionsOfThePaidFundsInThePaymentWallet()
    {
        var f3General = Guid.NewGuid();
        var plan = PaymentReleasePlanner.Plan(
            Payment(new PaymentShare(UsdAccount, Usd, 100m)),
            [Fund(F, Older,
                Position(A, F, OtherWalletAccount, Usd, 50m, OtherWallet),
                Position(G2, F, null, Usd, 50m, OtherWallet),
                Position(G, F, null, Usd, 30m),
                // A position of another fund handed in by mistake is never released through F.
                Position(f3General, F3, null, Usd, 40m))],
            ReleaseRates.None);

        plan.Releases.Should().ContainSingle().Which.Should().Be(new PlannedRelease(F, G, UsdAccount, 30m, 30m, ReleaseRate.Same));
    }

    [Fact]
    public void U8_ForecastWithCurrentRate_GivesTheSamePlanAsTheFact()
    {
        var fact = U2Plan(ReleaseRateKind.Payment);
        var forecast = U2Plan(ReleaseRateKind.Current);

        forecast.Releases.Select(r => (r.FundId, r.AllocationId, r.SourceAccountId, r.SourceAmount, r.Amount, r.Rate.Value))
            .Should().Equal(fact.Releases.Select(r => (r.FundId, r.AllocationId, r.SourceAccountId, r.SourceAmount, r.Amount, r.Rate.Value)));
        forecast.Releases.Where(r => r.Rate.Kind != ReleaseRateKind.Same).Should().OnlyContain(r => r.Rate.Kind == ReleaseRateKind.Current);
    }

    [Fact]
    public void AddressedOnTheAccount_PartCurrencyFirst_ThenCurrencyCode_ThenId()
    {
        // On the USD account: an addressed USD position and an addressed EUR position; the USD one is released first.
        var eurOnUsd = Guid.Parse("40000000-0000-0000-0000-000000000001");
        var plan = PaymentReleasePlanner.Plan(
            Payment(new PaymentShare(UsdAccount, Usd, 60m)),
            [Fund(F, Older, Position(eurOnUsd, F, UsdAccount, Eur, 100m), Position(A, F, UsdAccount, Usd, 50m))],
            Rates(1.1m));

        plan.Releases.Should().HaveCount(2);
        plan.Releases[0].Should().Be(new PlannedRelease(F, A, UsdAccount, 50m, 50m, ReleaseRate.Same));
        plan.Releases[1].Should().BeEquivalentTo(new { AllocationId = eurOnUsd, SourceAmount = 10m, Amount = 9.09m });
    }

    [Fact]
    public void AddressedOfAllParts_BeforeAnyGeneral_AndNeverAboveTheNominal()
    {
        // Part 1 (EUR) has no addressed position, part 2 (USD) has one: addressed first for every part, then general.
        var plan = PaymentReleasePlanner.Plan(
            Payment(new PaymentShare(EurAccount, Eur, 50m), new PaymentShare(UsdAccount, Usd, 30m)),
            [Fund(F, Older, Position(G, F, null, Usd, 70m), Position(A, F, UsdAccount, Usd, 20m))],
            Rates(1.1m));

        plan.Releases.Select(r => (r.AllocationId, r.SourceAccountId, r.Amount)).Should().Equal(
            (A, UsdAccount, 20m),
            (G, EurAccount, 55m),
            (G, UsdAccount, 10m));
        plan.Releases.Where(r => r.AllocationId == G).Sum(r => r.Amount).Should().BeLessThanOrEqualTo(70m);
    }

    [Fact]
    public void TwoPartsOnOneAccount_GiveOneLinePerPositionAndSource()
    {
        var plan = PaymentReleasePlanner.Plan(
            Payment(new PaymentShare(EurAccount, Eur, 10m), new PaymentShare(EurAccount, Eur, 15m)),
            [Fund(F, Older, Position(G, F, null, Eur, 100m))],
            ReleaseRates.None);

        plan.Releases.Should().ContainSingle().Which.Should().Be(new PlannedRelease(F, G, EurAccount, 25m, 25m, ReleaseRate.Same));
    }

    [Fact]
    public void ZeroPositions_AreIgnored_EvenWithoutARate()
    {
        var plan = PaymentReleasePlanner.Plan(
            Payment(new PaymentShare(UsdAccount, Usd, 100m)),
            [Fund(F, Older, Position(G, F, null, Gbp, 0m))],
            ReleaseRates.None);

        plan.Releases.Should().BeEmpty();
        plan.MissingRates.Should().BeEmpty();
    }

    [Fact]
    public void ClarificationThree_EditPlansAfterAVirtualCancellationOfThePreviousLines()
    {
        // ADR-0032 §5 example 3 / I3: 110 USD released 100 EUR of G (300 → 200). The operation is edited to 55 USD: the caller
        // adds the previous lines of this operation back (200 + 100) and plans again — 50 EUR, not on top of the 200 left.
        var previous = PaymentReleasePlanner.Plan(
            Payment(new PaymentShare(UsdAccount, Usd, 110m)),
            [Fund(F, Older, Position(G, F, null, Eur, 300m))],
            Rates(1.10m));
        previous.Releases.Should().ContainSingle().Which.Amount.Should().Be(100m);

        var stored = Position(G, F, null, Eur, 300m - previous.Releases.Sum(r => r.Amount));
        var afterVirtualCancellation = stored with { Amount = stored.Amount + previous.Releases.Where(r => r.AllocationId == G).Sum(r => r.Amount) };

        var edited = PaymentReleasePlanner.Plan(
            Payment(new PaymentShare(UsdAccount, Usd, 55m)),
            [Fund(F, Older, afterVirtualCancellation)],
            Rates(1.10m));

        edited.Releases.Should().ContainSingle().Which.Should().BeEquivalentTo(new { AllocationId = G, SourceAmount = 55m, Amount = 50m });
        (afterVirtualCancellation.Amount - edited.Releases.Single().Amount).Should().Be(250m);
    }

    [Fact]
    public void ClarificationThree_ARepeatedRequest_IsTheSamePlan()
    {
        // Pure: the same input always gives the same plan (a repeat is recognised by the caller comparing the lines).
        var funds = new[] { Fund(F, Older, Position(A, F, UsdAccount, Usd, 110m), Position(G, F, null, Eur, 300m)) };
        var request = Payment(new PaymentShare(EurAccount, Eur, 100m), new PaymentShare(UsdAccount, Usd, 220m));

        PaymentReleasePlanner.Plan(request, funds, Rates(1.1m)).Releases
            .Should().Equal(PaymentReleasePlanner.Plan(request, funds, Rates(1.1m)).Releases);
    }
}
