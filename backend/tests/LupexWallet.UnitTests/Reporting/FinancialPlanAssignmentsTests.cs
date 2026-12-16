using FluentAssertions;
using LupexWallet.Planning.Application;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// R4 (issue #80, ADR-0020 §3/§5): numeric oracles of the assignments of a saved plan in the shared projection and of B in the
/// daily limit. asOf 2026-12-12, N = 20 days, free 1 600 USD in SpendableIncluded; without a plan the limit is 1 600 / 20 = 80.
/// </summary>
public sealed class FinancialPlanAssignmentsTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId NoRate = new(Guid.NewGuid());
    private static readonly DateOnly AsOf = new(2026, 12, 12);
    private static readonly WalletId Main = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly OperationTypeId Food = OperationTypeId.New();
    private static readonly OperationTypeId Cafe = OperationTypeId.New();
    private static readonly ExpenseCategoryId FoodCategory = ExpenseCategoryId.New();
    private static readonly Guid PlanId = Guid.NewGuid();
    private static readonly Guid FoodKey = Guid.NewGuid();

    private static DateOnly D(int month, int day, int year = 2026) => new(year, month, day);

    private static IReadOnlyList<ScopeWallet> Wallets() => [new(Main, IncludeInTotal: true, IsArchived: false, [new(Cash, false)])];

    private static PlanAccountInput Account(decimal balance) => new(Cash, Main, Usd, balance, 0m, D(1, 1, 2020), false);

    private static PlanLedgerOperationInput Expense(DateOnly date, decimal amount, OperationTypeId? type = null) =>
        new(OperationId.New(), PlanLedgerKind.Expense, date, Usd, amount, type ?? Food, [new PlanPostingInput(Cash, Main, Usd, -amount)]);

    private static PlanOccurrenceInput Planned(DateOnly date, decimal amount, OperationTypeId? type = null, CurrencyId? currency = null) =>
        new(PlannedTransactionId.New(), date, date, type ?? Food, PlanDirection.Expense, currency ?? Usd, Main, false, PlanItemStatus.Expected,
            amount, 0m, amount, 0m, 0m, []);

    private static PlanBudgetInput Budget(decimal limit, decimal actual = 0m) =>
        new(BudgetId.New(), D(12, 1), Usd, [new PlanBudgetCategoryInput(FoodCategory, "Продукты", limit, actual, [Food])], 0m, 0);

    private static FinancialPlanEntryView Everyday(decimal amount, params OperationTypeId[] types) =>
        new(FinancialPlanEntryKind.Everyday, FoodKey, "Еда", amount, (types.Length > 0 ? types : [Food]).Select(t => t.Value).ToList());

    private static FinancialPlanEntryView BudgetLink() => new(FinancialPlanEntryKind.BudgetCategory, FoodCategory.Value, null, null, []);

    /// <summary>An open saved plan of 3 months (by default December–February, SpendableIncluded, USD) with the same entries each month.</summary>
    private static FinancialPlanDefinitionView SavedPlan(
        CurrencyId? currency = null,
        DateOnly? from = null,
        FinancialPlanScopeKind scope = FinancialPlanScopeKind.SpendableIncluded,
        Guid? id = null,
        string name = "План",
        int months = 3,
        params FinancialPlanEntryView[] items)
    {
        var start = from ?? D(12, 1);
        return new FinancialPlanDefinitionView(
            id ?? PlanId, name, start, start.AddMonths(months).AddDays(-1), currency ?? Usd, scope, "Open", 1,
            Enumerable.Range(0, months).Select(i => new FinancialPlanMonthView(start.AddMonths(i), items)).ToList());
    }

    private static (DailyFinanceResult Daily, FinancialPlanResult Plan) Calculate(
        FinancialPlanDefinitionView? plan,
        decimal balance = 1600m,
        IEnumerable<PlanLedgerOperationInput>? ledger = null,
        IEnumerable<PlanOccurrenceInput>? occurrences = null,
        IEnumerable<PlanBudgetInput>? budgets = null,
        bool savedPlanMode = false) =>
        CalculateOpen(plan is null ? [] : [plan], balance, ledger, occurrences, budgets, savedPlanMode);

    /// <summary>
    /// The general projection of December 2026 (SpendableIncluded) with <paramref name="open"/> as the open plans — month by month
    /// applicability exactly as GetFinancialPlanQuery applies it (#114); <paramref name="savedPlanMode"/> — the matrix of the
    /// single plan instead (all its months).
    /// </summary>
    private static (DailyFinanceResult Daily, FinancialPlanResult Plan) CalculateOpen(
        IReadOnlyList<FinancialPlanDefinitionView> open,
        decimal balance = 1600m,
        IEnumerable<PlanLedgerOperationInput>? ledger = null,
        IEnumerable<PlanOccurrenceInput>? occurrences = null,
        IEnumerable<PlanBudgetInput>? budgets = null,
        bool savedPlanMode = false)
    {
        var from = D(12, 1);
        var to = D(12, 31);
        var application = savedPlanMode
            ? GetFinancialPlanQueryHandler.ApplySavedPlan(open.Single(), from, to)
            : GetFinancialPlanQueryHandler.ApplyOpenPlans(open, PlanScopeKind.SpendableIncluded, from, to, AsOf);
        var accounts = new[] { Account(balance) };
        var closings = FinancialPlanCalculator.RequiredClosingDates(from, to, AsOf)
            .ToDictionary(d => new PlanAccountDate(Cash, d), _ => balance);
        var input = new FinancialPlanInput(
            AsOf, from, to, ReportingScopePolicy.Resolve(PlanScopeKind.SpendableIncluded, Wallets()), accounts, closings,
            (occurrences ?? []).ToList(), [], (ledger ?? []).ToList(), [], Budgets: (budgets ?? []).ToList())
        {
            AssignmentPlans = application.AssignmentPlans,
            PlanConflicts = application.Conflicts,
        };
        var rates = new PlanRateTable.Builder(Usd, AsOf).WithLatest(Eur, 1.1m, AsOf).WithCode(NoRate, "XTS").Build();
        var result = FinancialPlanCalculator.Calculate(input, rates) with { PlanApplicability = application.Applicability };
        var projection = FinancialProjectionService.Project(
            new FinancialPlanView(result, ReportingScopePolicy.Resolve(PlanScopeKind.SpendableIncluded, Wallets()), true));
        var assigned = GetDailyFinanceQueryHandler.AssignedBudget(projection);
        var daily = DailyFinanceCalculator.Calculate(
            new DailyFinanceInput(projection, result.Actual, new DailyFinanceTotalBalance(balance, []))
            {
                AssignedDailyBudget = assigned.Status == DailyAssignedBudgetStatus.Applied && !assigned.Blocking ? assigned.Amount : null,
                AssignedBudget = assigned,
            });
        return (daily, result);
    }

    [Fact]
    public void Without_a_plan_the_limit_is_80_and_B_is_absent()
    {
        var (daily, plan) = Calculate(null);

        daily.DailyLimit.Amount.Should().Be(80m);
        daily.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.NoPlan);
        daily.FreeEnd.Should().Be(1600m);
        plan.AppliedPlans.Should().BeEmpty();
        plan.PlanApplicability.Should().ContainSingle().Which.Status.Should().Be(PlanApplicabilityStatus.NoPlan);
    }

    [Fact]
    public void Everyday_600_gives_B_600_and_limit_30_without_touching_the_mandatory_trajectory()
    {
        var (daily, plan) = Calculate(SavedPlan(items: Everyday(600m)));

        daily.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.Applied);
        daily.AssignedBudget.Amount.Should().Be(600m);
        daily.DailyLimit.Amount.Should().Be(30m);
        daily.DailyLimit.LimitingFactor.Should().Be(DailyLimitFactor.AssignedBudget);
        // The estimate is an accepted forecast expense (freeEnd) but no obligation: the rest for life is min(1600, B).
        daily.FreeEnd.Should().Be(1000m);
        daily.AvailableToMonthEnd.Should().Be(600m);
        plan.Assignments().Single(i => i.Month == D(12, 1)).Estimate.Should().Be(600m);
        plan.Forecast.Days.Sum(d => d.BudgetOutflow).Should().Be(600m);
    }

    [Fact]
    public void Spent_100_today_lowers_B_once_to_500_and_the_limit_to_25()
    {
        var (daily, _) = Calculate(SavedPlan(items: Everyday(600m)), balance: 1500m, ledger: [Expense(AsOf, 100m)]);

        daily.AssignedBudget.Amount.Should().Be(500m);
        daily.DailyLimit.Amount.Should().Be(25m);
        daily.FreeEnd.Should().Be(1000m);
        daily.Spending.Today.Should().Be(100m);
    }

    [Fact]
    public void Spending_of_another_type_does_not_lower_B()
    {
        var (daily, _) = Calculate(SavedPlan(items: Everyday(600m)), balance: 1500m, ledger: [Expense(AsOf, 100m, Cafe)]);

        daily.AssignedBudget.Amount.Should().Be(600m);
        daily.DailyLimit.Amount.Should().Be(30m);
    }

    [Fact]
    public void Planned_expense_of_the_assignment_type_is_subtracted_once_from_B()
    {
        var (daily, plan) = Calculate(SavedPlan(items: Everyday(600m)), occurrences: [Planned(D(12, 20), 200m)]);

        daily.AssignedBudget.Amount.Should().Be(400m);
        daily.DailyLimit.Amount.Should().Be(20m);
        daily.FreeEnd.Should().Be(1000m);
        plan.Assignments().Single(i => i.Month == D(12, 1)).Planned.Should().Be(200m);
    }

    [Fact]
    public void Budget_link_does_not_double_the_budget_and_bounds_B_by_its_estimate()
    {
        var (withLink, plan) = Calculate(SavedPlan(items: BudgetLink()), budgets: [Budget(600m)]);
        var (budgetOnly, _) = Calculate(null, budgets: [Budget(600m)]);

        plan.Forecast.Days.Sum(d => d.BudgetOutflow).Should().Be(600m);
        withLink.FreeEnd.Should().Be(budgetOnly.FreeEnd).And.Be(1000m);
        withLink.AssignedBudget.Amount.Should().Be(600m);
        withLink.DailyLimit.Amount.Should().Be(30m);
        budgetOnly.DailyLimit.Amount.Should().Be(80m);
        var link = plan.Assignments().Single(i => i.Month == D(12, 1));
        link.Name.Should().Be("Продукты");
        link.Limit.Should().Be(600m);
        link.InForecast.Should().BeTrue();
    }

    [Fact]
    public void Everyday_overlapping_an_unlinked_budget_is_not_added_to_the_forecast_but_still_bounds_B()
    {
        var (daily, plan) = Calculate(SavedPlan(items: Everyday(300m)), budgets: [Budget(600m)]);

        var item = plan.Assignments().Single(i => i.Month == D(12, 1));
        item.Status.Should().Be(PlanAssignmentStatus.Conflict);
        item.InForecast.Should().BeFalse();
        plan.Forecast.Days.Sum(d => d.BudgetOutflow).Should().Be(600m);
        daily.AssignedBudget.Amount.Should().Be(300m);
        daily.AssignedBudget.Reasons.Should().ContainSingle().Which.Should().Contain("Продукты");
        daily.DailyLimit.Amount.Should().Be(15m);
    }

    [Fact]
    public void Budget_link_without_a_budget_in_the_month_bounds_nothing()
    {
        var (daily, plan) = Calculate(SavedPlan(items: BudgetLink()));

        plan.Assignments().Single(i => i.Month == D(12, 1)).Status.Should().Be(PlanAssignmentStatus.NoBudget);
        daily.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.NoAssignments);
        daily.DailyLimit.Amount.Should().Be(80m);
    }

    [Fact]
    public void Plan_in_another_currency_changes_the_forecast_but_B_does_not_apply()
    {
        // 100 EUR at 1.1 → 110 USD in the forecast; the daily limit stays 1600/20, the mismatch is named.
        var (daily, _) = Calculate(SavedPlan(currency: Eur, items: Everyday(100m)));

        daily.FreeEnd.Should().Be(1490m);
        daily.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.CurrencyMismatch);
        daily.AssignedBudget.Amount.Should().BeNull();
        daily.DailyLimit.Amount.Should().Be(80m);
    }

    [Fact]
    public void Plan_without_a_rate_makes_B_unknown_and_the_limit_null_never_zero()
    {
        var (daily, plan) = Calculate(SavedPlan(currency: NoRate, items: Everyday(100m)));

        plan.Assignments().Single(i => i.Month == D(12, 1)).Status.Should().Be(PlanAssignmentStatus.RateMissing);
        daily.DailyLimit.Amount.Should().BeNull();
        daily.FreeEndCoverage.Status.Should().Be(PlanCoverageStatus.Partial);
    }

    // ---- Release blocker #99: unknown B is not absent B ----

    [Fact]
    public void Unknown_B_makes_the_rest_for_life_unknown_instead_of_the_mandatory_free_1000()
    {
        // Matching plan (month, SpendableIncluded, USD), a planned expense of its type without a rate: B is unknown; the
        // mandatory free at the end of the month is 1000 (the unvalued payment is not in the trajectory).
        var (daily, _) = Calculate(SavedPlan(items: Everyday(600m)), balance: 1000m, occurrences: [Planned(D(12, 20), 50m, currency: NoRate)]);

        daily.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.Applied);
        daily.AssignedBudget.Blocking.Should().BeTrue();
        ((decimal?)daily.AvailableToMonthEnd).Should().BeNull();
        daily.AvailableCoverage.Status.Should().Be(PlanCoverageStatus.Partial);
        daily.AvailableCoverage.Reasons.Should().Contain(r => r.Contains("Еда"));
        daily.DailyLimit.Amount.Should().BeNull();
        // freeEnd is separate: the closing free of the projection with its own coverage.
        daily.FreeEnd.Should().Be(1000m);
        daily.FreeEndCoverage.Status.Should().Be(PlanCoverageStatus.Partial);
    }

    [Fact]
    public void Unknown_budget_link_B_is_unknown_even_when_free_coverage_is_complete()
    {
        // A budget link whose budget has no rate: B is unknown whatever the coverage of the free trajectory.
        var noRateBudget = new PlanBudgetInput(
            BudgetId.New(), D(12, 1), NoRate, [new PlanBudgetCategoryInput(FoodCategory, "Продукты", 600m, 0m, [Food])], 0m, 0);
        var (daily, _) = Calculate(SavedPlan(items: BudgetLink()), balance: 1000m, budgets: [noRateBudget]);

        daily.AssignedBudget.Blocking.Should().BeTrue();
        ((decimal?)daily.AvailableToMonthEnd).Should().BeNull();
        daily.AvailableCoverage.Status.Should().Be(PlanCoverageStatus.Partial);
        daily.AvailableCoverage.Reasons.Should().Contain(r => r.Contains("Продукты"));
        daily.DailyLimit.Amount.Should().BeNull();
    }

    [Fact]
    public void Absent_B_leaves_the_rest_for_life_at_the_mandatory_free_1000_complete()
    {
        var (daily, _) = Calculate(null, balance: 1000m);

        daily.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.NoPlan);
        daily.AvailableToMonthEnd.Should().Be(1000m);
        daily.AvailableCoverage.Status.Should().Be(PlanCoverageStatus.Complete);
        daily.FreeEnd.Should().Be(1000m);
        daily.DailyLimit.Amount.Should().Be(50m);
    }

    [Fact]
    public void B_zero_is_a_known_bound_the_rest_for_life_and_the_limit_are_0_exactly()
    {
        // Everyday 600 already spent (600 of its type in the balance 1000): B = 0, not absent.
        var (daily, _) = Calculate(SavedPlan(items: Everyday(600m)), balance: 1000m, ledger: [Expense(D(12, 5), 600m)]);

        daily.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.Applied);
        daily.AssignedBudget.Amount.Should().Be(0m);
        daily.AvailableToMonthEnd.Should().Be(0m);
        daily.AvailableCoverage.Status.Should().Be(PlanCoverageStatus.Complete);
        daily.DailyLimit.Amount.Should().Be(0m);
        daily.DailyLimit.LimitingFactor.Should().Be(DailyLimitFactor.AssignedBudget);
        daily.FreeEnd.Should().Be(1000m);
    }

    [Fact]
    public void Plan_of_another_scope_is_absent_B_shown_as_a_mismatch_not_unknown()
    {
        // #114: the only open plan of the month is IncludedInTotal — not applied to SpendableIncluded, the reason is kept.
        var (daily, plan) = Calculate(SavedPlan(scope: FinancialPlanScopeKind.IncludedInTotal, items: Everyday(600m)), balance: 1000m);

        plan.AppliedPlans.Should().BeEmpty();
        plan.Forecast.Days.Sum(d => d.BudgetOutflow).Should().Be(0m);
        daily.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.ScopeMismatch);
        daily.AssignedBudget.PlanId.Should().Be(PlanId);
        daily.AssignedBudget.Amount.Should().BeNull();
        daily.AvailableToMonthEnd.Should().Be(1000m);
        daily.AvailableCoverage.Status.Should().Be(PlanCoverageStatus.Complete);
        daily.DailyLimit.Amount.Should().Be(50m);
    }

    [Fact]
    public void Plan_that_starts_next_month_does_not_cover_today()
    {
        var (daily, plan) = Calculate(SavedPlan(from: D(1, 1, 2027), items: Everyday(600m)));

        daily.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.NoPlan);
        daily.DailyLimit.Amount.Should().Be(80m);
        daily.FreeEnd.Should().Be(1600m);
        plan.AppliedPlans.Should().BeEmpty("a future plan does not affect the limit outside its months");
    }

    [Fact]
    public void Closed_month_has_only_its_limit_and_no_estimate()
    {
        var (_, plan) = Calculate(SavedPlan(from: D(11, 1), items: Everyday(600m)), savedPlanMode: true);

        var november = plan.Assignments().Single(i => i.Month == D(11, 1));
        november.Status.Should().Be(PlanAssignmentStatus.Closed);
        november.Limit.Should().Be(600m);
        november.Estimate.Should().BeNull();
    }

    [Fact]
    public void Expansion_maps_limits_and_totals_in_the_plan_currency()
    {
        var (_, result) = Calculate(SavedPlan(items: Everyday(600m)));
        var definition = new FinancialPlanDefinitionView(
            PlanId, "План", D(12, 1), D(2, 28, 2027), Usd, FinancialPlanScopeKind.SpendableIncluded, "Open", 1,
            [new FinancialPlanMonthView(D(12, 1), [new FinancialPlanEntryView(FinancialPlanEntryKind.Everyday, FoodKey, "Еда", 600m, [Food.Value])])]);

        var expansion = FinancialPlanExpansionService.Map(definition, result);

        var december = expansion.Months.Single();
        december.Items.Single().Amount.Should().Be(600m);
        december.Income.Should().Be(0m);
        december.Assigned.Should().Be(600m);
        december.Unallocated.Should().Be(-600m);
        expansion.CoverageStatus.Should().Be("Complete");
    }

    [Fact]
    public void Expansion_shows_an_unavailable_source_explicitly_without_an_amount()
    {
        var (_, result) = Calculate(null);
        var definition = new FinancialPlanDefinitionView(
            PlanId, "План", D(12, 1), D(12, 31), Usd, FinancialPlanScopeKind.SpendableIncluded, "Open", 1,
            [new FinancialPlanMonthView(D(12, 1),
                [new FinancialPlanEntryView(FinancialPlanEntryKind.Loan, Guid.NewGuid(), "Ипотека", null, []) { UnavailableReason = "Кредит удалён" }])]);

        var expansion = FinancialPlanExpansionService.Map(definition, result);

        var item = expansion.Months.Single().Items.Single();
        item.Status.Should().Be("Unavailable");
        item.Amount.Should().BeNull();
        item.Reason.Should().Be("Кредит удалён");
        expansion.CoverageStatus.Should().Be("Partial");
    }
}

/// <summary>Reads of the applied plan block in the oracles.</summary>
internal static class AppliedPlanReads
{
    /// <summary>The assignments of the single applied plan.</summary>
    public static IReadOnlyList<PlanAssignmentResult> Assignments(this FinancialPlanResult result) =>
        result.AppliedPlans.Should().ContainSingle().Subject.Items;
}
