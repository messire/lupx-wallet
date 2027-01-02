using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// #160 (ADR-0032 §2–§4, contract #159/#160) on the pure <see cref="FinancialPlanCalculator"/>: the position takes the reserved of
/// each account after the coverage (AccountReservations — the numbers of free-funds), whole-wallet and other-currency positions are
/// in the reserves block, a forecast payment releases them by <see cref="PaymentReleasePlanner"/> at the Current rates of the plan,
/// a missing rate is an incomplete estimate with the pair and the amount (never a false zero). asOf 2026-12-06, USD, EUR→USD 1.10.
/// </summary>
public sealed class FinancialPlanWholeWalletReservesTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Gbp = new(Guid.NewGuid());
    private static readonly WalletId Main = WalletId.New();
    private static readonly WalletId Outside = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly AccountId EurCash = AccountId.New();
    private static readonly DateOnly AsOf = new(2026, 12, 6);

    private static DateOnly D(int day) => new(2026, 12, day);

    private static PlanFundInput Fund(string name, CurrencyId currency, int createdDay = 1) =>
        new(FundId.New(), name, currency, 1000m, 1000m, null, new DateTimeOffset(2026, 1, createdDay, 0, 0, 0, TimeSpan.Zero));

    private static PlanAccountInput Account(AccountId id, CurrencyId currency, decimal balance) =>
        new(id, Main, currency, balance, 0m, new DateOnly(2020, 1, 1));

    private static PlanFundAllocationInput General(FundId fund, CurrencyId currency, decimal amount) =>
        new(fund, null, amount, null) { AllocationId = Guid.NewGuid(), WalletId = Main, CurrencyId = currency };

    private static PlanOccurrenceInput Payment(DateOnly date, decimal amount, FundId fund, CurrencyId? currency = null) =>
        new(PlannedTransactionId.New(), date, date, OperationTypeId.New(), PlanDirection.Expense, currency ?? Usd, Main, false,
            PlanItemStatus.Expected, amount, 0m, amount, 0m, 0m, [])
        {
            FundId = fund,
        };

    private static FinancialPlanResult Calculate(
        IReadOnlyList<PlanAccountInput> accounts,
        IReadOnlyList<PlanFundInput> funds,
        IReadOnlyList<PlanFundAllocationInput> positions,
        IReadOnlyDictionary<AccountId, decimal>? reservations,
        IReadOnlyList<PlanOccurrenceInput>? occurrences = null,
        IReadOnlyList<PlanReserveMissingRate>? missing = null,
        bool gbpRate = true)
    {
        var closings = FinancialPlanCalculator.RequiredClosingDates(D(1), D(31), AsOf)
            .SelectMany(d => accounts.Select(a => (Key: new PlanAccountDate(a.AccountId, d), a.CurrentBalance)))
            .ToDictionary(x => x.Key, x => x.CurrentBalance);
        var input = new FinancialPlanInput(
            AsOf, D(1), D(31),
            new PlanScopeInput(PlanScopeKind.IncludedInTotal, new HashSet<WalletId> { Main }, new HashSet<WalletId> { Outside }),
            accounts, closings, occurrences ?? [], [], [], positions, Funds: funds)
        {
            AccountReservations = reservations,
            ReserveMissingRates = missing ?? [],
        };
        var builder = new PlanRateTable.Builder(Usd, AsOf).WithCode(Usd, "USD").WithCode(Eur, "EUR").WithCode(Gbp, "GBP")
            .WithLatest(Eur, 1.10m, AsOf);
        if (gbpRate)
        {
            builder = builder.WithLatest(Gbp, 1.25m, AsOf);
        }

        return FinancialPlanCalculator.Calculate(input, builder.Build());
    }

    [Fact]
    public void R1_PositionTakesTheCoverage_WholeWalletReserve300Eur_Free670_FundBlockInScope()
    {
        var fund = Fund("Отпуск", Eur);
        var result = Calculate(
            [Account(Cash, Usd, 1000m)], [fund], [General(fund.FundId, Eur, 300m)], new Dictionary<AccountId, decimal> { [Cash] = 330m });

        result.Position.Should().Be(new PlanPosition(AsOf, 1000m, 330m, 670m));
        var block = result.Reserves.Funds.Single();
        (block.Reserved.Amount, block.ReservedInScope).Should().Be((300m, (decimal?)330m), "the whole-wallet position of the scope wallet");
        result.Totals.StatusOf(PlanMetric.ReservedBalance).Should().Be(PlanCoverageStatus.Complete);
    }

    [Fact]
    public void WithoutCoverage_OnlyAddressedPositionsInTheAccountCurrency_AreSummed()
    {
        var fund = Fund("Отпуск", Usd);
        var result = Calculate(
            [Account(Cash, Usd, 1000m)], [fund],
            [new PlanFundAllocationInput(fund.FundId, Cash, 100m, null), General(fund.FundId, Usd, 50m)], reservations: null);

        result.Position.Reserved.Should().Be(100m, "the legacy shape of the callers without a coverage");
    }

    [Fact]
    public void R3_ForecastPayment_ReleasesTheWholeWalletPositionOnce_ByThePlanner_AtTheCurrentRate()
    {
        var fund = Fund("Отпуск", Eur);
        var position = General(fund.FundId, Eur, 300m);
        var result = Calculate(
            [Account(Cash, Usd, 1000m)], [fund], [position], new Dictionary<AccountId, decimal> { [Cash] = 330m },
            [Payment(D(10), 110m, fund.FundId), Payment(D(12), 330m, fund.FundId)]);

        var releases = result.Forecast.Movements.OrderBy(m => m.ProjectionDate).Select(m => m.Releases.Single()).ToList();
        releases.Select(r => (r.AllocationId, r.PositionCurrencyId, r.PositionAmount, r.Amount.Amount, r.AccountId)).Should().Equal(
            (position.AllocationId, Eur, 100m, 110m, Cash),
            (position.AllocationId, Eur, 200m, 220m, Cash));
        (result.Totals.Balances.ReservedEnd, result.Totals.Balances.FreeEnd).Should().Be((0m, 560m));

        // U8: the forecast line equals the fact planned with the same rate (the one rule of ADR-0032 §4).
        var fact = PaymentReleasePlanner.Plan(
            new PaymentReleaseRequest(Main, [new PaymentShare(Cash, Usd, 110m)]),
            [new ReleasableFund(fund.FundId, fund.CreatedAt, [new ReservePosition(position.AllocationId, fund.FundId, Main, null, Eur, 300m)])],
            new ReleaseRates(
                new Dictionary<(CurrencyId, CurrencyId), ReleaseRate> { [(Usd, Eur)] = ForecastReleaseRate.Current(1m / 1.10m, AsOf) },
                new Dictionary<CurrencyId, string> { [Usd] = "USD", [Eur] = "EUR" }));
        fact.Releases.Single().Should().Match<PlannedRelease>(r => r.Amount == releases[0].PositionAmount && r.SourceAmount == 110m);
    }

    [Fact]
    public void ForecastPayment_AddressedOnItsAccountFirst_ThenWholeWallet()
    {
        var fund = Fund("Отпуск", Usd);
        var addressed = new PlanFundAllocationInput(fund.FundId, Cash, 50m, null) { AllocationId = Guid.NewGuid() };
        var general = General(fund.FundId, Usd, 100m);
        var result = Calculate(
            [Account(Cash, Usd, 1000m)], [fund], [general, addressed], new Dictionary<AccountId, decimal> { [Cash] = 150m },
            [Payment(D(10), 120m, fund.FundId)]);

        result.Forecast.Movements.Single().Releases.Select(r => (r.AllocationId, r.PositionAmount))
            .Should().Equal((addressed.AllocationId, 50m), (general.AllocationId, 70m));
    }

    [Fact]
    public void R4_NoRateForTheRelease_IsAnIncompleteEstimate_WithThePairAndTheAmount_TheReserveStays()
    {
        var fund = Fund("Лондон", Gbp);
        var result = Calculate(
            [Account(Cash, Usd, 1000m)], [fund], [General(fund.FundId, Gbp, 50m)], new Dictionary<AccountId, decimal>(),
            [Payment(D(10), 100m, fund.FundId)],
            [new PlanReserveMissingRate(Main, Gbp, Usd, 50m)],
            gbpRate: false);

        var movement = result.Forecast.Movements.Single();
        movement.ReserveRelease.Should().Be(PlanReserveReleaseStatus.Released);
        movement.Releases.Should().BeEmpty("no partial plan");
        movement.ReleaseMissingRates.Should().Equal(new MissingCoverageRate(Usd, Gbp, 100m));
        var reasons = result.Totals.Coverage.Single(c => c.Metric == PlanMetric.FreeBalance).Details;
        reasons.Should().Contain(r => r.Code == PlanReasonCodes.ReserveRateMissing && r.Text == "Нет курса GBP→USD: резерв 50 GBP не оценён"
                                      && r.Amount == 50m && r.RateCurrencyId == Gbp && r.RateToCurrencyId == Usd);
        reasons.Should().Contain(r => r.Code == PlanReasonCodes.ReserveReleaseRateMissing
                                      && r.Text == "Нет курса USD→GBP: освобождение резерва по платежу 100 USD не оценено" && r.Amount == 100m);
        result.Totals.StatusOf(PlanMetric.ReservedBalance).Should().Be(PlanCoverageStatus.Partial, "never a complete zero");
        result.ReserveRateReasons.Should().ContainSingle();
        result.Reserves.Funds.Single().ReservedInScope.Should().BeNull("the value of the reserve is unknown, not 0");
    }

    [Fact]
    public void MissingRateOfAnotherWallet_IsNotAReasonOfTheScope()
    {
        var fund = Fund("Лондон", Gbp);
        var result = Calculate(
            [Account(Cash, Usd, 1000m)], [fund], [], new Dictionary<AccountId, decimal>(),
            missing: [new PlanReserveMissingRate(Outside, Gbp, Usd, 50m)]);

        result.Totals.StatusOf(PlanMetric.ReservedBalance).Should().Be(PlanCoverageStatus.Complete);
        result.ReserveRateReasons.Should().BeEmpty();
    }

    [Fact]
    public void PositionOfAnotherWallet_IsNotReleasedByAPaymentOfThisWallet()
    {
        var fund = Fund("Отпуск", Usd);
        var foreign = new PlanFundAllocationInput(fund.FundId, null, 100m, null) { AllocationId = Guid.NewGuid(), WalletId = Outside, CurrencyId = Usd };
        var result = Calculate(
            [Account(Cash, Usd, 1000m)], [fund], [foreign], new Dictionary<AccountId, decimal>(), [Payment(D(10), 50m, fund.FundId)]);

        result.Forecast.Movements.Single().Releases.Should().BeEmpty();
        result.Reserves.Funds.Single().ReservedInScope.Should().Be(0m, "the whole-wallet position of a wallet outside the scope");
    }
}
