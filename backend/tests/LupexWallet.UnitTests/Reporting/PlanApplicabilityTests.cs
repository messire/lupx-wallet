using FluentAssertions;
using LupexWallet.Planning.Application;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// #114 (ADR-0024 §3–4): numeric oracles of the month-by-month applicability of the open saved plans in the general projection —
/// neighbouring plans each give the assignments of their own months, a month without a plan keeps R1–R3, a legacy overlap gives
/// no exact plan-dependent assignment (Conflict, partial forecast, no exact daily limit), another scope is not merged, an empty
/// plan zeroes nothing. asOf 2026-12-12, free 1 600 USD in SpendableIncluded; projection December 2026 – February 2027.
/// </summary>
public sealed class PlanApplicabilityTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly DateOnly AsOf = new(2026, 12, 12);
    private static readonly WalletId Main = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly OperationTypeId Food = OperationTypeId.New();

    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    private static IReadOnlyList<ScopeWallet> Wallets() => [new(Main, IncludeInTotal: true, IsArchived: false, [new(Cash, false)])];

    private static FinancialPlanEntryView Everyday(decimal amount) =>
        new(FinancialPlanEntryKind.Everyday, Guid.NewGuid(), "Еда", amount, [Food.Value]);

    private static FinancialPlanDefinitionView Plan(
        string name, DateOnly from, int months, decimal? everyday,
        FinancialPlanScopeKind scope = FinancialPlanScopeKind.SpendableIncluded)
    {
        var entry = everyday is { } amount ? Everyday(amount) : null;
        return new FinancialPlanDefinitionView(
            Guid.NewGuid(), name, from, from.AddMonths(months).AddDays(-1), Usd, scope, "Open", 1,
            Enumerable.Range(0, months)
                .Select(i => new FinancialPlanMonthView(from.AddMonths(i), entry is null ? [] : [entry]))
                .ToList());
    }

    private static (FinancialPlanResult Plan, DailyFinanceResult Daily) Calculate(
        IReadOnlyList<FinancialPlanDefinitionView> open,
        DateOnly? to = null,
        PlanScopeKind scope = PlanScopeKind.SpendableIncluded,
        IReadOnlyList<LoanScheduleInput>? loans = null,
        DateOnly? asOf = null)
    {
        const decimal balance = 1600m;
        var today = asOf ?? AsOf;
        var from = D(2026, 12, 1);
        var end = to ?? D(2027, 2, 28);
        var application = GetFinancialPlanQueryHandler.ApplyOpenPlans(open, scope, from, end, today);
        var resolvedScope = ReportingScopePolicy.Resolve(scope, Wallets());
        var closings = FinancialPlanCalculator.RequiredClosingDates(from, end, today)
            .ToDictionary(d => new PlanAccountDate(Cash, d), _ => balance);
        var input = new FinancialPlanInput(
            today, from, end, resolvedScope, [new PlanAccountInput(Cash, Main, Usd, balance, 0m, D(2020, 1, 1), false)], closings,
            [], loans ?? [], [], [])
        {
            AssignmentPlans = application.AssignmentPlans,
            PlanConflicts = application.Conflicts,
        };
        var rates = new PlanRateTable.Builder(Usd, today).Build();
        var result = FinancialPlanCalculator.Calculate(input, rates) with { PlanApplicability = application.Applicability };

        // The main page: the same projection of the month of asOf (it follows the change of month).
        var monthFrom = new DateOnly(today.Year, today.Month, 1);
        var monthTo = monthFrom.AddMonths(1).AddDays(-1);
        var monthApplication = GetFinancialPlanQueryHandler.ApplyOpenPlans(open, scope, monthFrom, monthTo, today);
        var monthInput = input with { From = monthFrom, To = monthTo };
        monthInput = monthInput with
        {
            AssignmentPlans = monthApplication.AssignmentPlans,
            PlanConflicts = monthApplication.Conflicts,
            ClosingBalances = FinancialPlanCalculator.RequiredClosingDates(monthFrom, monthTo, today)
                .ToDictionary(d => new PlanAccountDate(Cash, d), _ => balance),
        };
        var month = FinancialPlanCalculator.Calculate(monthInput, rates) with { PlanApplicability = monthApplication.Applicability };
        var projection = FinancialProjectionService.Project(new FinancialPlanView(month, resolvedScope, true));
        var assigned = GetDailyFinanceQueryHandler.AssignedBudget(projection);
        var daily = DailyFinanceCalculator.Calculate(
            new DailyFinanceInput(projection, month.Actual, new DailyFinanceTotalBalance(balance, []))
            {
                AssignedDailyBudget = assigned.Status == DailyAssignedBudgetStatus.Applied && !assigned.Blocking ? assigned.Amount : null,
                AssignedBudget = assigned,
            });
        return (result, daily);
    }

    private static decimal Outflow(FinancialPlanResult plan, int year, int month) =>
        plan.Forecast.Days.Where(d => d.Date.Year == year && d.Date.Month == month).Sum(d => d.BudgetOutflow);

    [Fact]
    public void Neighbouring_plans_each_give_the_assignments_of_their_own_months_without_summing()
    {
        var december = Plan("Декабрь–январь", D(2026, 12, 1), 2, 600m);
        var february = Plan("Февраль", D(2027, 2, 1), 1, 300m);

        var (plan, daily) = Calculate([december, february]);

        plan.PlanApplicability.Select(a => (a.Month, a.Status)).Should().Equal(
            (D(2026, 12, 1), PlanApplicabilityStatus.Applied),
            (D(2027, 1, 1), PlanApplicabilityStatus.Applied),
            (D(2027, 2, 1), PlanApplicabilityStatus.Applied));
        plan.PlanApplicability[2].Plans.Should().ContainSingle().Which.PlanId.Should().Be(february.Id);
        plan.AppliedPlans.Should().HaveCount(2);
        plan.AppliedPlans.Single(p => p.PlanId == december.Id).Months.Should().Equal(D(2026, 12, 1), D(2027, 1, 1));
        plan.AppliedPlans.Single(p => p.PlanId == february.Id).Months.Should().Equal(D(2027, 2, 1));
        Outflow(plan, 2026, 12).Should().Be(600m);
        Outflow(plan, 2027, 1).Should().Be(600m);
        Outflow(plan, 2027, 2).Should().Be(300m, "February takes only the February plan, never 600 + 300");
        daily.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.Applied);
        daily.AssignedBudget.PlanId.Should().Be(december.Id);
        daily.AssignedBudget.Amount.Should().Be(600m);
    }

    [Fact]
    public void Change_of_month_moves_the_main_page_to_the_plan_of_the_new_month()
    {
        var december = Plan("Декабрь", D(2026, 12, 1), 1, 600m);
        var january = Plan("Январь", D(2027, 1, 1), 1, 300m);

        var (_, inDecember) = Calculate([december, january]);
        var (plan, inJanuary) = Calculate([december, january], asOf: D(2027, 1, 5));

        inDecember.AssignedBudget.PlanId.Should().Be(december.Id);
        inDecember.AssignedBudget.Amount.Should().Be(600m);
        inJanuary.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.Applied);
        inJanuary.AssignedBudget.PlanId.Should().Be(january.Id, "after the change of month the December plan no longer drives the main page");
        inJanuary.AssignedBudget.Amount.Should().Be(300m);
        plan.PlanApplicability.Select(a => (a.Month, a.Status)).Should().Equal(
            (D(2026, 12, 1), PlanApplicabilityStatus.Applied),
            (D(2027, 1, 1), PlanApplicabilityStatus.Applied),
            (D(2027, 2, 1), PlanApplicabilityStatus.NoPlan));
    }

    [Fact]
    public void Plan_of_a_future_month_does_not_touch_the_daily_limit_of_the_current_month()
    {
        var january = Plan("Январь", D(2027, 1, 1), 1, 300m);

        var (plan, withFuture) = Calculate([january]);
        var (_, without) = Calculate([]);

        withFuture.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.NoPlan);
        withFuture.AssignedBudget.PlanId.Should().BeNull();
        withFuture.DailyLimit.Amount.Should().Be(without.DailyLimit.Amount);
        withFuture.FreeEnd.Should().Be(without.FreeEnd);
        Outflow(plan, 2026, 12).Should().Be(0m);
        Outflow(plan, 2027, 1).Should().Be(300m, "the future plan forecasts its own month");
    }

    [Fact]
    public void Month_without_a_plan_keeps_the_projection_without_assignments()
    {
        var december = Plan("Декабрь", D(2026, 12, 1), 1, 600m);

        var (plan, _) = Calculate([december]);

        plan.PlanApplicability.Select(a => a.Status).Should().Equal(
            PlanApplicabilityStatus.Applied, PlanApplicabilityStatus.NoPlan, PlanApplicabilityStatus.NoPlan);
        Outflow(plan, 2026, 12).Should().Be(600m);
        Outflow(plan, 2027, 1).Should().Be(0m);
        Outflow(plan, 2027, 2).Should().Be(0m);
        plan.Totals.Coverage.Single(c => c.Metric == PlanMetric.Forecast).Status.Should().Be(PlanCoverageStatus.Complete);
    }

    [Fact]
    public void Legacy_overlap_of_a_future_month_gives_no_assignment_there_and_a_partial_forecast_naming_the_plans()
    {
        var year = Plan("Годовой", D(2026, 12, 1), 3, 600m);
        var january = Plan("Январь", D(2027, 1, 1), 1, 900m);

        var (plan, daily) = Calculate([year, january]);

        var conflict = plan.PlanApplicability.Single(a => a.Month == D(2027, 1, 1));
        conflict.Status.Should().Be(PlanApplicabilityStatus.Conflict);
        conflict.Plans.Select(p => p.Name).Should().BeEquivalentTo("Годовой", "Январь");
        plan.AppliedPlans.Should().ContainSingle().Which.Months.Should().Equal(D(2026, 12, 1), D(2027, 2, 1));
        Outflow(plan, 2027, 1).Should().Be(0m, "competing plans are neither summed nor prioritised");
        Outflow(plan, 2027, 2).Should().Be(600m);
        var forecast = plan.Totals.Coverage.Single(c => c.Metric == PlanMetric.Forecast);
        forecast.Status.Should().Be(PlanCoverageStatus.Partial);
        forecast.Reasons.Should().Contain("Пересекаются планы «Годовой» и «Январь» (2027-01)");
        // December is not in conflict: the daily limit keeps B of the year plan.
        daily.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.Applied);
        daily.AssignedBudget.Amount.Should().Be(600m);
    }

    [Fact]
    public void Legacy_overlap_of_the_current_month_gives_no_exact_daily_limit_but_keeps_facts_and_free_end()
    {
        var first = Plan("Старый", D(2026, 12, 1), 1, 600m);
        var second = Plan("Новый", D(2026, 12, 1), 2, 300m);

        var (_, daily) = Calculate([first, second]);

        daily.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.Conflict);
        daily.AssignedBudget.PlanId.Should().BeNull();
        daily.AssignedBudget.Reasons.Should().ContainSingle().Which.Should().Be("Пересекаются планы «Старый» и «Новый» (2026-12)");
        daily.DailyLimit.Amount.Should().BeNull();
        ((decimal?)daily.AvailableToMonthEnd).Should().BeNull();
        daily.AvailableCoverage.Status.Should().Be(PlanCoverageStatus.Partial);
        daily.FreeEnd.Should().Be(1600m, "no assignment of either plan is applied");
        daily.FreeEndCoverage.Status.Should().Be(PlanCoverageStatus.Partial);
    }

    [Fact]
    public void Plans_of_another_scope_are_not_applied_and_each_scope_takes_only_its_own_plan()
    {
        var spendable = Plan("Доступные", D(2026, 12, 1), 3, 600m);
        var total = Plan("Все", D(2026, 12, 1), 3, 100m, FinancialPlanScopeKind.IncludedInTotal);

        var (inSpendable, _) = Calculate([spendable, total]);
        var (inTotal, _) = Calculate([spendable, total], scope: PlanScopeKind.IncludedInTotal);
        var (allWallets, _) = Calculate([spendable, total], scope: PlanScopeKind.AllWallets);

        inSpendable.AppliedPlans.Should().ContainSingle().Which.PlanId.Should().Be(spendable.Id);
        inSpendable.PlanApplicability.Should().OnlyContain(a => a.Status == PlanApplicabilityStatus.Applied);
        Outflow(inSpendable, 2027, 1).Should().Be(600m);
        inTotal.AppliedPlans.Should().ContainSingle().Which.PlanId.Should().Be(total.Id);
        Outflow(inTotal, 2027, 1).Should().Be(100m);
        allWallets.AppliedPlans.Should().BeEmpty();
        allWallets.PlanApplicability.Should().OnlyContain(a => a.Status == PlanApplicabilityStatus.ScopeMismatch);
    }

    [Fact]
    public void Empty_plan_zeroes_neither_the_loan_payment_nor_the_free_end()
    {
        var loan = new LoanScheduleInput(LoanId.New(), "Ипотека", Usd,
            [new LoanScheduleItemInput(1, D(2026, 12, 20), 300m, 300m, 0m, 0m, 300m, 0m, PlanItemStatus.Expected, PlanItemStatus.Expected)],
            0m, 0m, 0m, 0m, 0m) { DefaultWalletId = Main };
        var empty = Plan("Пустой", D(2026, 12, 1), 3, everyday: null);

        var (withPlan, withDaily) = Calculate([empty], loans: [loan]);
        var (without, withoutDaily) = Calculate([], loans: [loan]);

        withPlan.AppliedPlans.Should().ContainSingle().Which.Items.Should().BeEmpty();
        withDaily.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.NoAssignments);
        withDaily.FreeEnd.Should().Be(withoutDaily.FreeEnd).And.Be(1300m, "the loan payment of 300 stays in the forecast");
        withDaily.DailyLimit.Amount.Should().Be(withoutDaily.DailyLimit.Amount);
        withPlan.Forecast.Days.Last().FreeClose.Should().Be(without.Forecast.Days.Last().FreeClose);
    }

    [Fact]
    public void Policy_reports_the_months_of_the_request_and_names_the_plans()
    {
        var a = Plan("А", D(2027, 1, 1), 12, 1m);
        var b = Plan("Б", D(2027, 2, 1), 1, 1m);
        var other = Plan("В", D(2027, 3, 1), 1, 1m, FinancialPlanScopeKind.IncludedInTotal);

        var months = PlanApplicabilityPolicy.Resolve([a, b, other], PlanScopeKind.SpendableIncluded, D(2026, 12, 1), D(2027, 3, 1));

        months.Select(m => m.Status).Should().Equal(
            PlanApplicabilityStatus.NoPlan, PlanApplicabilityStatus.Applied, PlanApplicabilityStatus.Conflict, PlanApplicabilityStatus.Applied);
        months[2].Reason.Should().Be("Пересекаются планы «А» и «Б» (2027-02)");
        PlanApplicabilityPolicy.Resolve([other], PlanScopeKind.SpendableIncluded, D(2027, 3, 1), D(2027, 3, 1))
            .Single().Should().Match<PlanMonthApplicability>(m => m.Status == PlanApplicabilityStatus.ScopeMismatch && m.Plans[0].Name == "В");
    }
}
