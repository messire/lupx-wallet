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
    private static readonly OperationTypeId FoodChild = OperationTypeId.New();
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

    /// <summary>#143: a category limit of the plan — its own amount (null — not set), the types come from the category.</summary>
    private static FinancialPlanEntryView CategoryLimit(decimal? amount, CurrencyId? currency = null) =>
        new(FinancialPlanEntryKind.BudgetCategory, FoodCategory.Value, null, amount, []) { CurrencyId = currency?.Value };

    /// <summary>The category «Продукты» covers Food and its child type (#141), whatever the monthly budgets hold.</summary>
    private static readonly LupexWallet.Budgeting.Application.ExpenseCategoryMembership[] Memberships =
        [new(FoodCategory, "Продукты", true, [Food, FoodChild])];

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
            AssignmentPlans = application.AssignmentPlans.Select(p => GetFinancialPlanQueryHandler.WithCategoryCoverage(p, Memberships)).ToList(),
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
    public void Category_limit_100_without_any_budget_is_in_the_forecast_and_counts_a_child_type()
    {
        // #143 п. 1: no monthly budget at all; an expense of 35 by a child type of the category (#141).
        var (daily, plan) = Calculate(SavedPlan(items: CategoryLimit(100m)), ledger: [Expense(AsOf, 35m, FoodChild)]);

        var limit = plan.Assignments().Single(i => i.Month == D(12, 1));
        limit.Status.Should().Be(PlanAssignmentStatus.Ok);
        limit.Name.Should().Be("Продукты");
        limit.Limit.Should().Be(100m);
        limit.Actual.Should().Be(35m);
        limit.Estimate.Should().Be(65m);
        limit.InForecast.Should().BeTrue();
        limit.OperationTypeIds.Should().BeEquivalentTo([Food, FoodChild]);
        plan.Forecast.Days.Sum(d => d.BudgetOutflow).Should().Be(65m);
        daily.AssignedBudget.Amount.Should().Be(65m);
        daily.AssignedBudget.Reasons.Should().BeEmpty();
        // The months without a fact keep the whole amount.
        plan.Assignments().Should().OnlyContain(i => i.Limit == 100m);
    }

    [Fact]
    public void Category_limit_100_and_a_budget_of_200_for_the_same_category_put_one_limit_in_the_forecast()
    {
        // #143 п. 4: the plan shows 100, the budget shows 200, the forecast takes the plan's amount once.
        var (withLimit, plan) = Calculate(SavedPlan(items: CategoryLimit(100m)), budgets: [Budget(200m)]);
        var (budgetOnly, budgetPlan) = Calculate(null, budgets: [Budget(200m)]);

        plan.Forecast.Days.Sum(d => d.BudgetOutflow).Should().Be(100m);
        budgetPlan.Forecast.Days.Sum(d => d.BudgetOutflow).Should().Be(200m);
        withLimit.FreeEnd.Should().Be(1500m);
        budgetOnly.FreeEnd.Should().Be(1400m);
        var limit = plan.Assignments().Single(i => i.Month == D(12, 1));
        limit.Limit.Should().Be(100m);
        limit.Status.Should().Be(PlanAssignmentStatus.Ok);
        limit.InForecast.Should().BeTrue();
        var budget = plan.Budgets.Single(b => b.Month == "2026-12").Budgets.Single().Categories.Single();
        budget.Limit.Should().Be(200m);
        budget.Estimate.Should().Be(200m);
        budget.EstimateInForecast.Should().BeFalse("the plan's own limit of the category replaces the budget's estimate in the forecast");
        withLimit.AssignedBudget.Amount.Should().Be(100m);
        withLimit.AssignedBudget.Reasons.Should().BeEmpty();
    }

    [Fact]
    public void Category_limit_of_a_necessary_category_stays_in_the_mandatory_trajectory()
    {
        var necessary = Memberships[0] with { IsNecessary = true };
        var application = GetFinancialPlanQueryHandler.ApplyOpenPlans([SavedPlan(items: CategoryLimit(100m))], PlanScopeKind.SpendableIncluded, D(12, 1), D(12, 31), AsOf);
        var item = GetFinancialPlanQueryHandler.WithCategoryCoverage(application.AssignmentPlans.Single(), [necessary]).Months[0].Items.Single();

        item.IsNecessary.Should().BeTrue();
        item.OperationTypeIds.Should().BeEquivalentTo([Food, FoodChild]);
    }

    [Fact]
    public void Category_limit_of_a_deleted_category_limits_nothing()
    {
        var application = GetFinancialPlanQueryHandler.ApplyOpenPlans([SavedPlan(items: CategoryLimit(100m))], PlanScopeKind.SpendableIncluded, D(12, 1), D(12, 31), AsOf);
        var item = GetFinancialPlanQueryHandler.WithCategoryCoverage(application.AssignmentPlans.Single(), []).Months[0].Items.Single();

        item.Amount.Should().BeNull();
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
    public void Category_limit_without_an_amount_bounds_nothing_and_warns_about_nothing()
    {
        // #143: a link made before it whose template was never set — no amount is not a 0 and not the limit of a budget.
        var (daily, plan) = Calculate(SavedPlan(items: CategoryLimit(null)), budgets: [Budget(600m)]);

        var limit = plan.Assignments().Single(i => i.Month == D(12, 1));
        limit.Status.Should().Be(PlanAssignmentStatus.NoAmount);
        limit.Limit.Should().BeNull();
        limit.Reason.Should().BeNull();
        daily.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.NoAssignments);
        daily.AssignedBudget.Reasons.Should().BeEmpty();
        // The budget of the month is still in the forecast: the plan replaces nothing.
        plan.Forecast.Days.Sum(d => d.BudgetOutflow).Should().Be(600m);
        plan.Budgets.Single(b => b.Month == "2026-12").Budgets.Single().Categories.Single().EstimateInForecast.Should().BeTrue();
        daily.DailyLimit.Amount.Should().Be(80m);
    }

    [Fact]
    public void Category_limit_of_zero_is_a_known_limit_not_an_absent_one()
    {
        var (daily, plan) = Calculate(SavedPlan(items: CategoryLimit(0m)), budgets: [Budget(600m)]);

        var limit = plan.Assignments().Single(i => i.Month == D(12, 1));
        limit.Status.Should().Be(PlanAssignmentStatus.Ok);
        limit.Limit.Should().Be(0m);
        limit.Estimate.Should().Be(0m);
        plan.Forecast.Days.Sum(d => d.BudgetOutflow).Should().Be(0m);
        daily.AssignedBudget.Status.Should().Be(DailyAssignedBudgetStatus.Applied);
        daily.AssignedBudget.Amount.Should().Be(0m);
    }

    [Fact]
    public void Category_limit_carried_over_in_another_currency_is_converted_by_the_latest_rate()
    {
        // 100 EUR at 1.1 → 110 USD: an amount the migration of #143 could not convert is converted on reading.
        var (_, plan) = Calculate(SavedPlan(items: CategoryLimit(100m, Eur)));

        var limit = plan.Assignments().Single(i => i.Month == D(12, 1));
        limit.Limit.Should().Be(110m);
        limit.Status.Should().Be(PlanAssignmentStatus.Ok);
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
    public void Category_limit_without_a_rate_is_unknown_and_the_error_is_not_hidden()
    {
        // #143: a real conversion error stays visible — B is unknown whatever the coverage of the free trajectory.
        var (daily, plan) = Calculate(SavedPlan(items: CategoryLimit(600m, NoRate)), balance: 1000m);

        var limit = plan.Assignments().Single(i => i.Month == D(12, 1));
        limit.Status.Should().Be(PlanAssignmentStatus.RateMissing);
        limit.Limit.Should().BeNull();
        limit.Reason.Should().Be("Нет курса валюты лимита");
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
