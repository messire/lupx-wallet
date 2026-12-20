using FluentAssertions;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// #142 (ADR-0031): when the financial plan warns. asOf 2026-12-12, calculation currency USD, scope IncludedInTotal. The regular
/// limits of the model (no reserve history, a budget item without an account or a day) leave nothing partial; a real gap is a
/// structured reason that names its exclusions, and an exclusion names every metric it leaves incomplete.
/// </summary>
public sealed class FinancialPlanCoverageReasonsTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Gbp = new(Guid.NewGuid());
    private static readonly CurrencyId Chf = new(Guid.NewGuid());
    private static readonly WalletId Main = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly DateOnly AsOf = new(2026, 12, 12);
    private static readonly DateOnly Dec = new(2026, 12, 1);
    private static readonly DateOnly DecEnd = new(2026, 12, 31);
    private static readonly Guid PlanId = Guid.NewGuid();
    private static readonly Guid DebtEntry = Guid.NewGuid();

    private static PlanAccountInput Account(decimal balance, CurrencyId? currency = null, AccountId? id = null) =>
        new(id ?? (currency is null ? Cash : AccountId.New()), Main, currency ?? Usd, balance, 0m, new DateOnly(2020, 1, 1));

    private static PlanOccurrenceInput Expense(DateOnly date, decimal amount, CurrencyId? currency = null) =>
        new(PlannedTransactionId.New(), date, date, OperationTypeId.New(), PlanDirection.Expense, currency ?? Usd, Main, false,
            PlanItemStatus.Expected, amount, 0m, amount, 0m, 0m, []);

    private static PlanFundInput Debt(string name, decimal remaining) =>
        new(FundId.New(), name, Usd, remaining, remaining, null, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
        {
            Kind = "Debt", InDebtQueue = true,
        };

    private static PlanFundInput Goal(string name, decimal remaining) =>
        new(FundId.New(), name, Usd, remaining, remaining, null, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)) { Kind = "Goal" };

    private static FinancialPlanResult Calculate(
        IEnumerable<PlanAccountInput>? accounts = null,
        IEnumerable<PlanOccurrenceInput>? occurrences = null,
        IEnumerable<LoanScheduleInput>? loans = null,
        IEnumerable<PlanLedgerOperationInput>? ledger = null,
        IEnumerable<PlanFundInput>? funds = null,
        IEnumerable<PlanFundBudgetInput>? budgets = null,
        DateOnly? from = null,
        DateOnly? to = null,
        Func<PlanRateTable.Builder, PlanRateTable.Builder>? rates = null)
    {
        var start = from ?? Dec;
        var end = to ?? DecEnd;
        var accountList = (accounts ?? [Account(10_000m)]).ToList();
        var closings = FinancialPlanCalculator.RequiredClosingDates(start, end, AsOf)
            .SelectMany(d => accountList.Select(a => (Key: new PlanAccountDate(a.AccountId, d), a.CurrentBalance)))
            .ToDictionary(x => x.Key, x => x.CurrentBalance);
        var input = new FinancialPlanInput(
            AsOf, start, end,
            new PlanScopeInput(PlanScopeKind.IncludedInTotal, new HashSet<WalletId> { Main }, new HashSet<WalletId>()),
            accountList, closings, (occurrences ?? []).ToList(), (loans ?? []).ToList(), (ledger ?? []).ToList(), [],
            Funds: (funds ?? []).ToList())
        {
            FundBudgets = (budgets ?? []).ToList(),
        };
        var builder = new PlanRateTable.Builder(Usd, AsOf)
            .WithLatest(Eur, 1.10m, AsOf)
            .WithCode(Eur, "EUR").WithCode(Gbp, "GBP").WithCode(Chf, "CHF");
        return FinancialPlanCalculator.Calculate(input, (rates?.Invoke(builder) ?? builder).Build());
    }

    private static PlanMetricCoverage Of(PlanTotals totals, PlanMetric metric) => totals.Coverage.Single(c => c.Metric == metric);

    private static IEnumerable<PlanTotals> EveryTotals(FinancialPlanResult result) => result.Months.Select(m => m.Totals).Append(result.Totals);

    // ---- «Когда предупреждать» ----

    [Fact]
    public void Current_month_without_exclusions_has_no_reason_at_all()
    {
        var result = Calculate(occurrences: [Expense(new DateOnly(2026, 12, 20), 300m)]);

        result.Exclusions.Should().BeEmpty();
        foreach (var totals in EveryTotals(result))
        {
            totals.Coverage.Should().OnlyContain(c => c.Status == PlanCoverageStatus.Complete && c.Details.Count == 0);
        }

        // The unknown reserve at the start is told at the start values only; the amounts at the end are known.
        var balances = result.Totals.Balances;
        (balances.ReservedStart, balances.FreeStart).Should().Be(((decimal?)null, (decimal?)null));
        balances.ReservedStartReason.Should().Match<PlanCoverageReason>(r =>
            r.Code == PlanReasonCodes.ReserveHistoryNotStored && r.Kind == PlanReasonKind.Limitation && r.Scope == PlanReasonScope.Start);
        (balances.CashEnd, balances.ReservedEnd, balances.FreeEnd).Should().Be(((decimal?)9_700m, (decimal?)0m, (decimal?)9_700m));
        result.TrajectoryCoverage.Should().OnlyContain(c => c.Status == PlanCoverageStatus.Complete);
    }

    [Fact]
    public void Past_month_has_no_reserve_history_as_a_limitation_and_nothing_to_fix()
    {
        var result = Calculate(from: new DateOnly(2026, 11, 1), to: new DateOnly(2026, 11, 30));

        foreach (var metric in new[] { PlanMetric.ReservedBalance, PlanMetric.FreeBalance })
        {
            var coverage = Of(result.Totals, metric);
            coverage.Status.Should().Be(PlanCoverageStatus.Unavailable);
            coverage.Details.Should().ContainSingle().Which.Should().Match<PlanCoverageReason>(r =>
                r.Code == PlanReasonCodes.ReserveHistoryNotStored && r.Kind == PlanReasonKind.Limitation);
        }

        (result.Totals.Balances.ReservedEnd, result.Totals.Balances.FreeEnd).Should().Be(((decimal?)null, (decimal?)null), "no zero is put in");
        result.Totals.Balances.ReservedStartReason.Should().BeNull("the metric itself says it for a past period");
        result.Totals.Coverage.SelectMany(c => c.Details).Should().OnlyContain(r => r.Kind == PlanReasonKind.Limitation);
        result.Exclusions.Should().BeEmpty();
    }

    [Fact]
    public void Future_month_is_not_reconciled_as_a_limitation()
    {
        var result = Calculate(from: new DateOnly(2027, 1, 1), to: new DateOnly(2027, 1, 31));

        var reconciliation = Of(result.Totals, PlanMetric.Reconciliation);
        reconciliation.Status.Should().Be(PlanCoverageStatus.Unavailable);
        reconciliation.Details.Should().ContainSingle().Which.Should().Match<PlanCoverageReason>(r =>
            r.Code == PlanReasonCodes.FutureNotReconciled && r.Kind == PlanReasonKind.Limitation);
        result.Totals.Coverage.Where(c => c.Metric != PlanMetric.Reconciliation).Should().OnlyContain(c => c.Status == PlanCoverageStatus.Complete);
        result.Totals.Balances.ReservedStartReason.Should().BeNull("the start of a future period is projected");
    }

    [Fact]
    public void Two_accounts_without_rates_are_two_exclusions_with_their_own_pairs_named_by_the_reasons()
    {
        var gbp = Account(350m, Gbp);
        var chf = Account(120m, Chf);

        var result = Calculate(accounts: [Account(1_000m), gbp, chf]);

        // Each account: its current balance (the latest rate) and its balance of 30.11 (the rate of that date) — four amounts.
        var latest = result.Exclusions.Where(e => e.Basis == PlanRateBasis.Latest).ToList();
        latest.Should().HaveCount(2);
        var first = latest.Single(e => e.Item.AccountId == gbp.AccountId);
        var second = latest.Single(e => e.Item.AccountId == chf.AccountId);
        (first.Amount, first.CurrencyId, first.RateCurrencyId, first.ValuationDate)
            .Should().Be((350m, Gbp, Gbp, (DateOnly?)null), "the latest rate has no date — none is made up");
        (second.Amount, second.RateCurrencyId).Should().Be((120m, Chf));
        result.Exclusions.Select(e => e.Id).Should().Equal(1, 2, 3, 4);
        foreach (var exclusion in latest)
        {
            exclusion.Metrics.Should().Equal(PlanMetric.CashBalance, PlanMetric.ReservedBalance, PlanMetric.FreeBalance);
        }

        var ids = latest.Select(e => e.Id).Order().ToArray();
        foreach (var metric in new[] { PlanMetric.CashBalance, PlanMetric.ReservedBalance, PlanMetric.FreeBalance })
        {
            var coverage = Of(result.Totals, metric);
            coverage.Status.Should().Be(PlanCoverageStatus.Partial);
            coverage.Details.Where(r => r.Scope == PlanReasonScope.Metric).Should().NotBeEmpty().And.OnlyContain(r =>
                r.Kind == PlanReasonKind.RateMissing && r.ExclusionIds.SequenceEqual(ids));
        }

        // The balances of 30.11 are a reason of the cash at the start only.
        var historical = result.Exclusions.Where(e => e.Basis == PlanRateBasis.Historical).ToList();
        historical.Should().OnlyContain(e => e.ValuationDate == new DateOnly(2026, 11, 30) && !e.Metrics.Contains(PlanMetric.FreeBalance));
        Of(result.Totals, PlanMetric.CashBalance).Details.Single(r => r.Scope == PlanReasonScope.Start).ExclusionIds
            .Should().BeEquivalentTo(historical.Select(e => e.Id));
        Of(result.Totals, PlanMetric.FreeBalance).Details.Should().OnlyContain(r => r.Scope == PlanReasonScope.Metric);

        result.Totals.Balances.CashEnd.Should().Be(1_000m, "the amounts without a rate are left out, not counted as zero or 1:1");
    }

    [Fact]
    public void One_missing_rate_is_one_exclusion_that_names_every_metric_it_leaves_incomplete()
    {
        var result = Calculate(occurrences: [Expense(new DateOnly(2026, 12, 20), 350m, Gbp)]);

        var exclusion = result.Exclusions.Should().ContainSingle().Subject;
        exclusion.Metrics.Should().Equal(PlanMetric.Schedule, PlanMetric.Forecast, PlanMetric.CashBalance, PlanMetric.FreeBalance);
        (exclusion.Amount, exclusion.RateCurrencyId, exclusion.ValuationDate).Should().Be((350m, Gbp, (DateOnly?)null));
        foreach (var metric in exclusion.Metrics)
        {
            Of(result.Totals, metric).Details.Should().Contain(r => r.Kind == PlanReasonKind.RateMissing && r.ExclusionIds.Contains(exclusion.Id));
        }

        // The reserve does not depend on the movement: it stays complete.
        Of(result.Totals, PlanMetric.ReservedBalance).Status.Should().Be(PlanCoverageStatus.Complete);
        Of(result.Totals, PlanMetric.CashBalance).Details.Should().Contain(r => r.Code == PlanReasonCodes.ForecastIncomplete && r.Kind == PlanReasonKind.Derived);
    }

    [Fact]
    public void A_missing_rate_and_a_loan_without_a_schedule_are_both_told()
    {
        var loan = new LoanScheduleInput(LoanId.New(), "Кредит", Usd, [], 500m, 0m, 500m, 0m, 0m);

        var result = Calculate(occurrences: [Expense(new DateOnly(2026, 12, 20), 350m, Gbp)], loans: [loan]);

        var forecast = Of(result.Totals, PlanMetric.Forecast).Details;
        forecast.Should().Contain(r => r.Kind == PlanReasonKind.RateMissing && r.ExclusionIds.Count == 1);
        forecast.Should().Contain(r => r.Code == PlanReasonCodes.LoanUnscheduled && r.Kind == PlanReasonKind.Problem);
        // The free at the end names both causes itself (not only «the forecast is incomplete»).
        var free = Of(result.Totals, PlanMetric.FreeBalance).Details;
        free.Should().Contain(r => r.Code == PlanReasonCodes.LoanUnscheduled);
        free.Should().Contain(r => r.Kind == PlanReasonKind.RateMissing && r.ExclusionIds.Count == 1);
    }

    [Fact]
    public void A_start_balance_without_a_historical_rate_does_not_make_the_free_at_the_end_partial()
    {
        // GBP has a latest rate but no history on 30.11: the cash at the start of December misses the account, the end does not.
        var gbp = Account(350m, Gbp);

        var result = Calculate(accounts: [Account(1_000m), gbp], rates: b => b.WithLatest(Gbp, 1.25m, AsOf));

        var cash = Of(result.Totals, PlanMetric.CashBalance);
        cash.Status.Should().Be(PlanCoverageStatus.Partial);
        var reason = cash.Details.Should().ContainSingle().Subject;
        (reason.Kind, reason.Scope).Should().Be((PlanReasonKind.RateMissing, PlanReasonScope.Start));
        var exclusion = result.Exclusions.Single(e => e.Id == reason.ExclusionIds.Single());
        (exclusion.Basis, exclusion.ValuationDate, exclusion.RateCurrencyId).Should().Be((PlanRateBasis.Historical, (DateOnly?)new DateOnly(2026, 11, 30), Gbp));
        exclusion.Metrics.Should().NotContain(PlanMetric.FreeBalance);

        Of(result.Totals, PlanMetric.FreeBalance).Status.Should().Be(PlanCoverageStatus.Complete);
        Of(result.Totals, PlanMetric.ReservedBalance).Status.Should().Be(PlanCoverageStatus.Complete);
        result.Totals.Balances.FreeEnd.Should().Be(1_000m + 350m * 1.25m);
    }

    // ---- «Редактор и матрица»: a budget item without an account or a day ----

    [Fact]
    public void Debt_budget_of_500_a_month_without_an_account_is_counted_once_and_leaves_nothing_partial()
    {
        var debt = Debt("Иван", 3_000m);
        var budgets = Enumerable.Range(0, 3)
            .Select(i => new PlanFundBudgetInput(PlanId, Dec.AddMonths(i), PlanFundBudgetKind.DebtRepayment, DebtEntry, null, 500m, Usd));

        var result = Calculate(funds: [debt], budgets: budgets, to: new DateOnly(2027, 2, 28));

        result.Months.Should().HaveCount(3);
        foreach (var month in result.Months)
        {
            month.Totals.Forecast.PlannedReserve.Should().Be(500m, $"{month.Month}: the whole amount, once");
            month.Totals.Coverage.Where(c => c.Metric is PlanMetric.ReservedBalance or PlanMetric.FreeBalance or PlanMetric.CashBalance or PlanMetric.Forecast)
                .Should().OnlyContain(c => c.Status == PlanCoverageStatus.Complete && c.Details.Count == 0, $"{month.Month}");
        }

        result.Reserves.PlannedReserves.Should().HaveCount(3).And.OnlyContain(p =>
            p.Status == PlanPlannedReserveStatus.Estimated && p.AccountId == null && p.Reserved == 500m);
        (result.Totals.Balances.ReservedEnd, result.Totals.Balances.FreeEnd).Should().Be(((decimal?)1_500m, (decimal?)8_500m));
        result.Months.Select(m => m.Totals.Balances.FreeEnd).Should().Equal(9_500m, 9_000m, 8_500m);
        Of(result.Totals, PlanMetric.FreeBalance).Status.Should().Be(PlanCoverageStatus.Complete);
        result.TrajectoryCoverage.Should().OnlyContain(c => c.Status == PlanCoverageStatus.Complete, "the daily limit of the main page reads it");
        result.Exclusions.Should().BeEmpty();
    }

    [Fact]
    public void Goal_saving_without_an_account_leaves_nothing_partial_either()
    {
        var goal = Goal("Отпуск", 2_000m);
        var budgets = Enumerable.Range(0, 2)
            .Select(i => new PlanFundBudgetInput(PlanId, Dec.AddMonths(i), PlanFundBudgetKind.GoalSaving, goal.FundId.Value, goal.FundId, 200m, Usd));

        var result = Calculate(funds: [goal], budgets: budgets, to: new DateOnly(2027, 1, 31));

        result.Months.Select(m => m.Totals.Forecast.PlannedReserve).Should().Equal(200m, 200m);
        foreach (var totals in EveryTotals(result))
        {
            Of(totals, PlanMetric.FreeBalance).Should().Match<PlanMetricCoverage>(c => c.Status == PlanCoverageStatus.Complete && c.Details.Count == 0);
            Of(totals, PlanMetric.ReservedBalance).Status.Should().Be(PlanCoverageStatus.Complete);
        }
    }

    [Fact]
    public void An_unrelated_reconciliation_gap_does_not_mark_the_free_of_a_debt_budget()
    {
        // An expense of 5.12 in GBP: a latest rate, no rate of its date — the historical fact and the reconciliation are partial.
        var debt = Debt("Иван", 3_000m);
        var gbp = Account(350m, Gbp);
        var expense = new PlanLedgerOperationInput(
            OperationId.New(), PlanLedgerKind.Expense, new DateOnly(2026, 12, 5), Gbp, 40m, OperationTypeId.New(),
            [new PlanPostingInput(gbp.AccountId, Main, Gbp, -40m)]);

        var result = Calculate(
            accounts: [Account(10_000m), gbp], ledger: [expense], funds: [debt],
            budgets: [new PlanFundBudgetInput(PlanId, Dec, PlanFundBudgetKind.DebtRepayment, DebtEntry, null, 500m, Usd)],
            rates: b => b.WithLatest(Gbp, 1.25m, AsOf));

        Of(result.Totals, PlanMetric.ActualHistorical).Status.Should().Be(PlanCoverageStatus.Partial);
        Of(result.Totals, PlanMetric.Reconciliation).Status.Should().Be(PlanCoverageStatus.Partial);
        Of(result.Totals, PlanMetric.FreeBalance).Should().Match<PlanMetricCoverage>(c => c.Status == PlanCoverageStatus.Complete && c.Details.Count == 0);
        Of(result.Totals, PlanMetric.ReservedBalance).Status.Should().Be(PlanCoverageStatus.Complete);
        result.Totals.Forecast.PlannedReserve.Should().Be(500m);
    }

    [Fact]
    public void A_debt_budget_without_a_rate_is_a_real_gap_of_the_reserve_and_the_free()
    {
        // The budget is in GBP, which has no rate: its amount cannot be valued — the reserve and the free miss it.
        var debt = Debt("Иван", 3_000m);

        var result = Calculate(
            funds: [debt], budgets: [new PlanFundBudgetInput(PlanId, Dec, PlanFundBudgetKind.DebtRepayment, DebtEntry, null, 500m, Gbp)]);

        var exclusion = result.Exclusions.Should().ContainSingle().Subject;
        (exclusion.Item.SourceType, exclusion.Amount, exclusion.CurrencyId, exclusion.RateCurrencyId)
            .Should().Be((PlanExclusionSource.FundReservePlan, 500m, Gbp, Gbp));
        exclusion.Metrics.Should().Equal(PlanMetric.ReservedBalance, PlanMetric.FreeBalance);
        foreach (var metric in new[] { PlanMetric.ReservedBalance, PlanMetric.FreeBalance })
        {
            var coverage = Of(result.Totals, metric);
            coverage.Status.Should().Be(PlanCoverageStatus.Partial);
            coverage.Details.Should().OnlyContain(r => r.Kind == PlanReasonKind.RateMissing && r.ExclusionIds.Contains(exclusion.Id));
        }

        Of(result.Totals, PlanMetric.CashBalance).Status.Should().Be(PlanCoverageStatus.Complete);
    }
}
