using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// ADR-0032 §3 and the control examples of §5 (#158): the single coverage calculator <see cref="ReservationCoverage.ForWallet"/>.
/// Rates are "USD per EUR" as in the ADR; available by wallet = Σ free of the accounts, valued in the wallet currency.
/// </summary>
public sealed class WalletReserveCoverageTests
{
    private static readonly CurrencyId Usd = new(Guid.Parse("00000000-0000-0000-0000-0000000000a1"));
    private static readonly CurrencyId Eur = new(Guid.Parse("00000000-0000-0000-0000-0000000000a2"));
    private static readonly CurrencyId Gbp = new(Guid.Parse("00000000-0000-0000-0000-0000000000a3"));
    private static readonly CurrencyId Jpy = new(Guid.Parse("00000000-0000-0000-0000-0000000000a4"));

    private static readonly WalletId Wallet = new(Guid.NewGuid());
    private static readonly AccountId UsdAccount = new(Guid.Parse("10000000-0000-0000-0000-000000000001"));
    private static readonly AccountId EurAccount = new(Guid.Parse("10000000-0000-0000-0000-000000000002"));
    private static readonly AccountId GbpAccount = new(Guid.Parse("10000000-0000-0000-0000-000000000003"));
    private static readonly AccountId JpyAccount = new(Guid.Parse("10000000-0000-0000-0000-000000000004"));

    private static readonly Dictionary<CurrencyId, string> Codes = new() { [Usd] = "USD", [Eur] = "EUR", [Gbp] = "GBP", [Jpy] = "JPY" };

    /// <summary>Rates to USD; every other pair is derived (cross through USD), as the resolver does through the primary currency.</summary>
    private static CoverageRates Rates(decimal? eurUsd = 1.10m, decimal? gbpUsd = null, decimal? jpyUsd = null)
    {
        var toUsd = new Dictionary<CurrencyId, decimal?> { [Usd] = 1m, [Eur] = eurUsd, [Gbp] = gbpUsd, [Jpy] = jpyUsd };
        var table = new Dictionary<(CurrencyId, CurrencyId), decimal?>();
        foreach (var (from, fromUsd) in toUsd)
        {
            foreach (var (to, toUsdRate) in toUsd)
            {
                if (from != to && fromUsd is { } f && toUsdRate is { } t)
                {
                    table[(from, to)] = f / t;
                }
            }
        }

        return new CoverageRates(table, Codes);
    }

    private static CoverageAccount Account(AccountId id, CurrencyId currency, decimal balance, bool active = true) =>
        new(id, currency, balance, active);

    private static ReservePosition Addressed(AccountId account, CurrencyId currency, decimal amount, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), FundId.New(), Wallet, account, currency, amount);

    private static ReservePosition General(CurrencyId currency, decimal amount, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), FundId.New(), Wallet, null, currency, amount);

    private static WalletCoverage Cover(CoverageRates rates, IReadOnlyList<CoverageAccount> accounts, params ReservePosition[] positions) =>
        ReservationCoverage.ForWallet(new WalletCoverageInput(Wallet, Usd, UsdAccount, accounts, positions), rates);

    /// <summary>Available by wallet in USD = Σ balance − full value of all reserves = Σ (balance − reserved) of the accounts.</summary>
    private static decimal AvailableUsd(WalletCoverage coverage, CoverageRates rates) =>
        coverage.Accounts.Sum(a => a.Free * rates.Rate(a.CurrencyId, Usd)!.Value);

    // ---- §5, example 1: 1000 USD and a reserve of 300 EUR ----

    [Theory]
    [InlineData(1.10, 670)]
    [InlineData(1.15, 655)]
    public void Example1_AddressedEurOnTheUsdAccount_AvailableFollowsTheRate(decimal rate, decimal available)
    {
        var rates = Rates(rate);
        var position = Addressed(UsdAccount, Eur, 300m);

        var coverage = Cover(rates, [Account(UsdAccount, Usd, 1000m)], position);

        AvailableUsd(coverage, rates).Should().Be(available);
        coverage.Position(position.Id)!.Position.Amount.Should().Be(300m, "the nominal does not change with the rate");
        coverage.Position(position.Id)!.Deficit.Should().Be(0m);
    }

    [Theory]
    [InlineData(1.10, 670)]
    [InlineData(1.15, 655)]
    public void Example1_GeneralEur_AvailableFollowsTheRate(decimal rate, decimal available)
    {
        var rates = Rates(rate);

        var coverage = Cover(rates, [Account(UsdAccount, Usd, 1000m)], General(Eur, 300m));

        AvailableUsd(coverage, rates).Should().Be(available);
        coverage.GeneralDeficit.Should().Be(0m);
    }

    // ---- §5, example 2: 1000 USD and 500 EUR, a general reserve of 700 EUR at 1.10 ----

    [Fact]
    public void Example2_GeneralReserve_IsCoveredByTheSameCurrencyFirst_ThenByThePrimaryAccount()
    {
        var rates = Rates();
        var general = General(Eur, 700m);

        var coverage = Cover(rates, [Account(UsdAccount, Usd, 1000m), Account(EurAccount, Eur, 500m)], general);

        coverage.Position(general.Id)!.Parts.Should().Equal(
            new CoveragePart(EurAccount, Eur, 500m, 500m),
            new CoveragePart(UsdAccount, Usd, 220m, 200m));
        coverage.Position(general.Id)!.Deficit.Should().Be(0m);
        AvailableUsd(coverage, rates).Should().Be(780m);
    }

    [Fact]
    public void Example2_WithAnAddressedReserveOnTheEurAccount_TheGeneralOneMovesToUsd_Available670()
    {
        var rates = Rates();
        var general = General(Eur, 700m);
        var addressed = Addressed(EurAccount, Eur, 100m);

        var coverage = Cover(rates, [Account(UsdAccount, Usd, 1000m), Account(EurAccount, Eur, 500m)], general, addressed);

        coverage.Position(general.Id)!.Parts.Should().Equal(
            new CoveragePart(EurAccount, Eur, 400m, 400m),
            new CoveragePart(UsdAccount, Usd, 330m, 300m));
        coverage.Position(addressed.Id)!.Parts.Should().Equal(new CoveragePart(EurAccount, Eur, 100m, 100m));
        AvailableUsd(coverage, rates).Should().Be(670m);
    }

    [Fact]
    public void Example2_NoDoubleSubtraction_ReservedIsTheFullValueOnce()
    {
        var rates = Rates();

        var coverage = Cover(rates, [Account(UsdAccount, Usd, 1000m), Account(EurAccount, Eur, 500m)], General(Eur, 700m), Addressed(EurAccount, Eur, 100m));

        // Σ reserved (valued in USD) = (700 + 100) EUR × 1.10 = 880 USD; Σ balance = 1550 USD; available = 670 — not 670 − 880.
        coverage.Accounts.Sum(a => a.Reserved * rates.Rate(a.CurrencyId, Usd)!.Value).Should().Be(880m);
        coverage.Account(UsdAccount)!.Reserved.Should().Be(330m);
        coverage.Account(EurAccount)!.Reserved.Should().Be(500m);
    }

    // ---- §5, example 3: 340 USD and a reserve of 300 EUR, the rate grows from 1.10 to 1.15 ----

    [Fact]
    public void Example3_RateGrowth_GivesADeficitOf5Usd_TheNominalStays()
    {
        var position = Addressed(UsdAccount, Eur, 300m);
        var accounts = new[] { Account(UsdAccount, Usd, 340m) };

        var before = Cover(Rates(1.10m), accounts, position);
        var after = Cover(Rates(1.15m), accounts, position);

        before.Account(UsdAccount)!.Deficit.Should().Be(0m);
        AvailableUsd(before, Rates(1.10m)).Should().Be(10m);
        after.Account(UsdAccount)!.Deficit.Should().Be(5m, "345 USD of reserve on 340 USD — the shortage is shown in full");
        after.Position(position.Id)!.Deficit.Should().Be(4.35m, "5 USD in EUR: 300 − 340 / 1.15 (295.65, rounded down)");
        after.Position(position.Id)!.Position.Amount.Should().Be(300m);
        AvailableUsd(after, Rates(1.15m)).Should().Be(-5m);
    }

    [Fact]
    public void Example3_GeneralReserve_TheDeficitIsOnTheWalletAndOnThePrimaryAccount()
    {
        var general = General(Eur, 300m);

        var after = Cover(Rates(1.15m), [Account(UsdAccount, Usd, 340m)], general);

        after.GeneralDeficit.Should().Be(5m, "4.35 EUR × 1.15 = 5.0025 → 5.00 USD");
        after.Position(general.Id)!.Deficit.Should().Be(4.35m);
        after.Account(UsdAccount)!.Reserved.Should().Be(345m, "the covered 340 USD plus the uncovered rest, once");
        after.Account(UsdAccount)!.Deficit.Should().Be(5m);
    }

    // ---- several funds in different currencies, order, cross rate, rounding ----

    [Fact]
    public void SeveralFundsInDifferentCurrencies_PassesInCurrencyCodeOrder()
    {
        // 100 USD (primary), 100 EUR, GBP account empty; general EUR 150 and GBP 50 (GBP→USD 1.25, cross GBP→EUR 1.25 / 1.10).
        var rates = Rates(1.10m, 1.25m);
        var eur = General(Eur, 150m);
        var gbp = General(Gbp, 50m);

        var coverage = Cover(rates,
            [Account(UsdAccount, Usd, 100m), Account(EurAccount, Eur, 100m), Account(GbpAccount, Gbp, 0m)], gbp, eur);

        // Pass 1: EUR 100 from EUR. Pass 2 (EUR before GBP): 50 EUR = 55 USD from USD; GBP 50 = 62.50 USD > 45 USD left:
        // 45 USD = 36 GBP. Pass 3: the EUR account is empty — GBP keeps 14 GBP of deficit.
        coverage.Position(eur.Id)!.Parts.Should().Equal(new CoveragePart(EurAccount, Eur, 100m, 100m), new CoveragePart(UsdAccount, Usd, 55m, 50m));
        coverage.Position(gbp.Id)!.Parts.Should().Equal(new CoveragePart(UsdAccount, Usd, 45m, 36m));
        coverage.Position(gbp.Id)!.Deficit.Should().Be(14m);
        coverage.GeneralDeficit.Should().Be(17.5m, "14 GBP × 1.25");
    }

    [Fact]
    public void ThePermutationOfTheInput_DoesNotChangeTheResult()
    {
        var rates = Rates(1.10m, 1.25m);
        var accounts = new[] { Account(UsdAccount, Usd, 100m), Account(EurAccount, Eur, 100m), Account(GbpAccount, Gbp, 10m) };
        var positions = new[]
        {
            General(Eur, 150m, Guid.Parse("20000000-0000-0000-0000-000000000002")),
            General(Eur, 20m, Guid.Parse("20000000-0000-0000-0000-000000000001")),
            General(Gbp, 50m, Guid.Parse("20000000-0000-0000-0000-000000000003")),
            Addressed(GbpAccount, Eur, 5m, Guid.Parse("20000000-0000-0000-0000-000000000004")),
        };

        var direct = Cover(rates, accounts, positions);
        var reversed = ReservationCoverage.ForWallet(
            new WalletCoverageInput(Wallet, Usd, UsdAccount, accounts.Reverse().ToList(), positions.Reverse().ToList()), rates);

        reversed.Accounts.OrderBy(a => a.AccountId.Value).Should().BeEquivalentTo(direct.Accounts.OrderBy(a => a.AccountId.Value), o => o.WithStrictOrdering());
        reversed.Positions.OrderBy(p => p.Position.Id).Should().BeEquivalentTo(direct.Positions.OrderBy(p => p.Position.Id), o => o.WithStrictOrdering());
        reversed.GeneralDeficit.Should().Be(direct.GeneralDeficit);
    }

    [Fact]
    public void CrossRate_AnAddressedGbpPositionOnTheEurAccount()
    {
        // GBP→EUR = 1.25 / 1.10 = 1.13636…; 100 GBP = 113.64 EUR (rounded by EUR).
        var rates = Rates(1.10m, 1.25m);
        var position = Addressed(EurAccount, Gbp, 100m);

        var coverage = Cover(rates, [Account(UsdAccount, Usd, 0m), Account(EurAccount, Eur, 200m)], position);

        coverage.Account(EurAccount)!.Reserved.Should().Be(113.64m);
        coverage.Position(position.Id)!.Parts.Should().Equal(new CoveragePart(EurAccount, Eur, 113.64m, 100m));
    }

    [Fact]
    public void Rounding_TheLastPartTakesTheRest_NeverAboveTheFreePart()
    {
        // JPY has no minor units. 10 EUR from a JPY account at 161.234 JPY per EUR (EUR→USD 1.10, JPY→USD 1.10 / 161.234).
        var rates = Rates(1.10m, jpyUsd: 1.10m / 161.234m);
        var full = General(Eur, 10m);

        var enough = Cover(rates, [Account(UsdAccount, Usd, 0m), Account(JpyAccount, Jpy, 5000m)], full);
        enough.Position(full.Id)!.Parts.Should().ContainSingle().Which.Should().Match<CoveragePart>(p => p.Amount == 1612m && p.PositionAmount == 10m);
        enough.Position(full.Id)!.Deficit.Should().Be(0m);

        // 10 EUR at 161.26 = 1612.6 JPY → 1613 rounded, but only 1612.7 is free: the part stops at the free part, the position is covered.
        var up = Rates(1.10m, jpyUsd: 1.10m / 161.26m);
        var tight = Cover(up, [Account(UsdAccount, Usd, 0m), Account(JpyAccount, Jpy, 1612.7m)], full);
        tight.Position(full.Id)!.Parts.Single().Amount.Should().Be(1612.7m, "never above the free part");
        tight.Position(full.Id)!.Deficit.Should().Be(0m);

        var partial = Cover(rates, [Account(UsdAccount, Usd, 0m), Account(JpyAccount, Jpy, 1000m)], full);
        partial.Position(full.Id)!.Parts.Single().Should().Be(new CoveragePart(JpyAccount, Jpy, 1000m, 6.20m));
        partial.Position(full.Id)!.Deficit.Should().Be(3.80m);
    }

    // ---- missing rate ----

    [Fact]
    public void MissingRate_AddressedPosition_IsReportedWithThePairAndTheAmount_NotTakenAsZero()
    {
        var position = Addressed(UsdAccount, Eur, 300m);

        var coverage = Cover(Rates(eurUsd: null), [Account(UsdAccount, Usd, 1000m)], position);

        coverage.IsProven.Should().BeFalse();
        coverage.MissingRates.Should().Equal(new MissingCoverageRate(Eur, Usd, 300m));
        coverage.Position(position.Id)!.MissingRates.Should().Equal(new MissingCoverageRate(Eur, Usd, 300m));
        coverage.Account(UsdAccount)!.FreeIsProven.Should().BeFalse("the account's free part cannot be proven without the rate");
    }

    [Fact]
    public void MissingRate_GeneralPosition_SkipsTheAccountAndLeavesItUnproven()
    {
        // EUR→GBP unknown (no GBP rate); EUR→USD known: the EUR position takes the EUR and USD accounts, the GBP account is not used.
        var general = General(Eur, 700m);

        var coverage = Cover(Rates(1.10m), [Account(UsdAccount, Usd, 100m), Account(EurAccount, Eur, 500m), Account(GbpAccount, Gbp, 1000m)], general);

        coverage.Position(general.Id)!.Parts.Sum(p => p.PositionAmount).Should().Be(590.90m);
        coverage.Position(general.Id)!.Deficit.Should().Be(109.10m, "an upper bound: the GBP account may cover it");
        coverage.Position(general.Id)!.IsProven.Should().BeFalse();
        coverage.MissingRates.Should().Contain(m => m.FromCurrencyId == Eur && m.ToCurrencyId == Gbp && m.Amount == 109.10m);
        coverage.Account(GbpAccount)!.FreeIsProven.Should().BeFalse();
    }

    [Fact]
    public void MissingRate_GeneralPositionOnlyToThePrimaryCurrency_IsReportedOnce()
    {
        var general = General(Eur, 100m);

        var coverage = Cover(Rates(eurUsd: null), [Account(UsdAccount, Usd, 1000m)], general);

        coverage.MissingRates.Should().Equal(new MissingCoverageRate(Eur, Usd, 100m));
        coverage.GeneralDeficit.Should().Be(0m, "an unvalued rest is reported as a missing rate, not as a valued deficit");
        coverage.Account(UsdAccount)!.FreeIsProven.Should().BeFalse();
    }

    // ---- Codex P2 on #183: an addressed position without a rate makes its account's free part unknown ----

    [Fact]
    public void MissingRate_AddressedPosition_ItsAccountDoesNotCoverGeneralPositions_TheyGoToTheOtherAccounts()
    {
        // 100 USD (primary) and 100 EUR; an addressed GBP reserve on the USD account without a GBP rate; a general 100 USD reserve.
        var addressed = Addressed(UsdAccount, Gbp, 50m);
        var general = General(Usd, 100m);

        var coverage = Cover(Rates(eurUsd: 1m), [Account(UsdAccount, Usd, 100m), Account(EurAccount, Eur, 100m)], addressed, general);

        var position = coverage.Position(general.Id)!;
        position.Parts.Should().ContainSingle().Which.Should().Be(new CoveragePart(EurAccount, Eur, 100m, 100m));
        position.Deficit.Should().Be(0m);
        position.IsProven.Should().BeTrue("fully covered by an account whose free part is known");
        coverage.Account(EurAccount)!.Free.Should().Be(0m, "the EUR balance covers the general reserve, nothing of it is free");
        coverage.Account(UsdAccount)!.FreeIsProven.Should().BeFalse("its free part is unknown without the GBP rate");
        coverage.Account(UsdAccount)!.Reserved.Should().Be(0m, "the unvalued reserve is named, not valued");
        coverage.MissingRates.Should().Equal(new MissingCoverageRate(Gbp, Usd, 50m));
    }

    [Fact]
    public void MissingRate_AddressedPosition_TheRestOfTheGeneralPositionIsUnproven_NothingElseIsProvenFree()
    {
        var addressed = Addressed(UsdAccount, Gbp, 50m);
        var general = General(Usd, 100m);

        var coverage = Cover(Rates(eurUsd: 1m), [Account(UsdAccount, Usd, 100m), Account(EurAccount, Eur, 60m)], addressed, general);

        var position = coverage.Position(general.Id)!;
        position.Parts.Should().ContainSingle().Which.AccountId.Should().Be(EurAccount);
        position.Deficit.Should().Be(40m, "an upper bound: the USD account may still cover it");
        position.IsProven.Should().BeFalse();
        position.MissingRates.Should().Equal(new MissingCoverageRate(Gbp, Usd, 50m));
        coverage.MissingRates.Should().Equal(new[] { new MissingCoverageRate(Gbp, Usd, 50m) }, "the pair is counted once per wallet");
        coverage.Account(EurAccount)!.Free.Should().Be(0m);
        coverage.Accounts.Where(a => a.FreeIsProven).Should().OnlyContain(a => a.Free <= 0m);
    }

    [Fact]
    public void WithTheGbpRate_TheAddressedPositionIsValued_AndTheGeneralOneUsesItsAccountFirst_AsBefore()
    {
        var addressed = Addressed(UsdAccount, Gbp, 40m);
        var general = General(Usd, 100m);

        var coverage = Cover(Rates(eurUsd: 1m, gbpUsd: 1.25m), [Account(UsdAccount, Usd, 100m), Account(EurAccount, Eur, 100m)], addressed, general);

        coverage.IsProven.Should().BeTrue();
        coverage.Position(general.Id)!.Parts.Should().Equal(
            new CoveragePart(UsdAccount, Usd, 50m, 50m),
            new CoveragePart(EurAccount, Eur, 50m, 50m));
        coverage.Account(UsdAccount)!.Free.Should().Be(0m);
        coverage.Account(EurAccount)!.Free.Should().Be(50m);
        coverage.Accounts.Should().OnlyContain(a => a.FreeIsProven);
    }

    [Fact]
    public void SameCurrency_NeedsNoRateAtAll()
    {
        var coverage = Cover(CoverageRates.None, [Account(UsdAccount, Usd, 100m)], Addressed(UsdAccount, Usd, 30m), Addressed(UsdAccount, Usd, 20m));

        coverage.IsProven.Should().BeTrue();
        coverage.Account(UsdAccount)!.Free.Should().Be(50m);
    }

    // ---- External critic on PR #190: a valued addressed position next to an unvalued one on the same account ----

    [Fact]
    public void UnvaluedNeighbour_TheValuedAddressedPositionIsNotProvenCovered_AndNothingMayBeAddedOnTheAccount()
    {
        // USD 1000 (primary) with an addressed USD 100 (valued) and an addressed GBP 50 without a GBP rate; EUR 5000 free.
        var known = Addressed(UsdAccount, Usd, 100m);
        var unknown = Addressed(UsdAccount, Gbp, 50m);
        var accounts = new[] { Account(UsdAccount, Usd, 1000m), Account(EurAccount, Eur, 5000m) };
        var active = new[] { UsdAccount, EurAccount };

        var coverage = Cover(Rates(), accounts, known, unknown);

        var position = coverage.Position(known.Id)!;
        position.IsProven.Should().BeFalse("the account shortage it shares with the GBP neighbour is unknown");
        position.Parts.Should().BeEmpty("no covered part is claimed as proven");
        position.Deficit.Should().Be(100m, "an upper bound");
        position.MissingRates.Should().Equal(new MissingCoverageRate(Gbp, Usd, 50m));
        coverage.MissingRates.Should().Equal(new[] { new MissingCoverageRate(Gbp, Usd, 50m) }, "the pair is counted once per wallet");
        var usd = coverage.Account(UsdAccount)!;
        usd.FreeIsProven.Should().BeFalse();
        usd.AddressedIsUnknown.Should().BeTrue();
        ReservationCoverage.Available(coverage, UsdAccount, Usd, active).Should().Be(0m, "the free part of the account is unknown");
        ReservationCoverage.Available(coverage, UsdAccount, Eur, active).Should().Be(0m);
        ReservationCoverage.Available(coverage, null, Usd, active).Should().Be(5500m, "only the proven EUR free part counts for the wallet");
        ReservationCoverage.Available(coverage, EurAccount, Eur, active).Should().Be(5000m, "the other account is not affected");
    }

    [Fact]
    public void UnvaluedNeighbour_WithTheRate_TheValuedPositionIsProvenCovered_AndTheAccountHasAProvenFreePart()
    {
        var known = Addressed(UsdAccount, Usd, 100m);
        var unknown = Addressed(UsdAccount, Gbp, 50m);
        var accounts = new[] { Account(UsdAccount, Usd, 1000m), Account(EurAccount, Eur, 5000m) };

        var coverage = Cover(Rates(gbpUsd: 1.25m), accounts, known, unknown);

        var position = coverage.Position(known.Id)!;
        position.IsProven.Should().BeTrue();
        position.Deficit.Should().Be(0m);
        position.Parts.Should().Equal(new CoveragePart(UsdAccount, Usd, 100m, 100m));
        coverage.Account(UsdAccount)!.AddressedIsUnknown.Should().BeFalse();
        coverage.Account(UsdAccount)!.Free.Should().Be(837.5m);
        ReservationCoverage.Available(coverage, UsdAccount, Usd, [UsdAccount, EurAccount]).Should().Be(837.5m);
    }

    [Fact]
    public void UnvaluedNeighbour_KnownPositionsAloneLeaveTheValuedOneUncovered_ItsFullDeficitIsProven()
    {
        // Balance 0: the valued 100 USD is uncovered whatever the GBP neighbour is worth.
        var known = Addressed(UsdAccount, Usd, 100m);

        var coverage = Cover(Rates(), [Account(UsdAccount, Usd, 0m)], known, Addressed(UsdAccount, Gbp, 50m));

        coverage.Position(known.Id)!.Deficit.Should().Be(100m);
        coverage.Position(known.Id)!.IsProven.Should().BeTrue();
    }

    [Fact]
    public void MissingRate_OfAGeneralPositionAlone_DoesNotExcludeTheAccountFromLaterPasses()
    {
        // USD 0 (primary), EUR 100; a general GBP 50 without a GBP rate fails on the EUR account in the third pass (GBP before USD),
        // the general USD 50 that follows in the same pass is still covered by the EUR account.
        var gbp = General(Gbp, 50m);
        var usd = General(Usd, 50m);

        var coverage = Cover(Rates(eurUsd: 1.25m), [Account(UsdAccount, Usd, 0m), Account(EurAccount, Eur, 100m)], gbp, usd);

        var covered = coverage.Position(usd.Id)!;
        covered.Parts.Should().Equal(new CoveragePart(EurAccount, Eur, 40m, 50m));
        covered.Deficit.Should().Be(0m);
        covered.IsProven.Should().BeTrue();
        coverage.Position(gbp.Id)!.IsProven.Should().BeFalse();
        coverage.Account(EurAccount)!.AddressedIsUnknown.Should().BeFalse("a general missing rate does not make the addressed part unknown");
        coverage.Account(EurAccount)!.FreeIsProven.Should().BeFalse("the GBP reserve might have taken its free part");
    }

    // ---- addressed + general mix, partial release, archived accounts ----

    [Fact]
    public void AddressedFirst_GeneralUsesOnlyThePositiveFreePart_AndTheAddressedDeficitStaysOnItsAccount()
    {
        // The EUR account is short for its addressed 600 EUR (deficit 100 EUR); the general 50 EUR goes to USD.
        var addressed = Addressed(EurAccount, Eur, 600m);
        var general = General(Eur, 50m);

        var coverage = Cover(Rates(), [Account(UsdAccount, Usd, 100m), Account(EurAccount, Eur, 500m)], addressed, general);

        coverage.Account(EurAccount)!.Deficit.Should().Be(100m);
        coverage.Position(addressed.Id)!.Deficit.Should().Be(100m);
        coverage.Position(general.Id)!.Parts.Should().Equal(new CoveragePart(UsdAccount, Usd, 55m, 50m));
        coverage.GeneralDeficit.Should().Be(0m);
    }

    [Fact]
    public void EachAddressedPosition_ShowsTheAccountShortage_UpToItsValue()
    {
        var a = Addressed(UsdAccount, Usd, 300m);
        var b = Addressed(UsdAccount, Usd, 100m);

        var coverage = Cover(Rates(), [Account(UsdAccount, Usd, 250m)], a, b);

        coverage.Account(UsdAccount)!.Deficit.Should().Be(150m);
        coverage.Position(a.Id)!.Deficit.Should().Be(150m);
        coverage.Position(b.Id)!.Deficit.Should().Be(100m);
    }

    [Fact]
    public void PartialRelease_RecomputesTheCoverage_WithoutChangingTheOtherPositions()
    {
        var accounts = new[] { Account(UsdAccount, Usd, 1000m), Account(EurAccount, Eur, 500m) };
        var id = Guid.NewGuid();

        var before = Cover(Rates(), accounts, General(Eur, 700m, id));
        var after = Cover(Rates(), accounts, General(Eur, 500m, id));

        before.Account(UsdAccount)!.Reserved.Should().Be(220m);
        after.Position(id)!.Parts.Should().Equal(new CoveragePart(EurAccount, Eur, 500m, 500m));
        after.Account(UsdAccount)!.Reserved.Should().Be(0m);
    }

    [Fact]
    public void ArchivedAccounts_DoNotCoverGeneralPositions()
    {
        var general = General(Eur, 100m);

        var coverage = Cover(Rates(), [Account(UsdAccount, Usd, 0m), Account(EurAccount, Eur, 500m, active: false)], general);

        coverage.Position(general.Id)!.Deficit.Should().Be(100m);
        coverage.GeneralDeficit.Should().Be(110m);
    }

    [Fact]
    public void RateChange_ChangesOnlyTheValuation_ThePositionsAreInput()
    {
        var position = General(Eur, 300m);
        var accounts = new[] { Account(UsdAccount, Usd, 1000m) };

        var at110 = Cover(Rates(1.10m), accounts, position);
        var at115 = Cover(Rates(1.15m), accounts, position);

        at110.Position(position.Id)!.Position.Should().Be(position);
        at115.Position(position.Id)!.Position.Should().Be(position);
        at110.Account(UsdAccount)!.Free.Should().Be(670m);
        at115.Account(UsdAccount)!.Free.Should().Be(655m);
    }
}
