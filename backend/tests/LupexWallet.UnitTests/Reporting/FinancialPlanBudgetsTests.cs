using FluentAssertions;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// Бюджеты в прогнозе (ADR-0017 §13, правило владельца; оракулы §12 п. 20–22) на синтетических входах чистого
/// <see cref="FinancialPlanCalculator"/>: asOf 2026-12-06, валюта расчёта USD, область IncludedInTotal, период — декабрь.
/// Оценка = max(0, лимит − факт месяца − ещё ожидаемые плановые расходы категории), поровну по оставшимся дням месяца.
/// </summary>
public sealed class FinancialPlanBudgetsTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId NoRate = new(Guid.NewGuid());
    private static readonly WalletId Main = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly OperationTypeId Food = OperationTypeId.New();
    private static readonly OperationTypeId Other = OperationTypeId.New();
    private static readonly ExpenseCategoryId FoodCategory = ExpenseCategoryId.New();
    private static readonly DateOnly AsOf = new(2026, 12, 6);

    private static DateOnly D(int month, int day, int year = 2026) => new(year, month, day);

    private static PlanRateTable Rates() =>
        new PlanRateTable.Builder(Usd, AsOf)
            .WithCode(NoRate, "XTS")
            .WithLatest(Eur, 1.10m, AsOf)
            .Build();

    private static PlanBudgetInput Budget(
        decimal limit, decimal actual, DateOnly? month = null, CurrencyId? currency = null, int excluded = 0, BudgetId? id = null) =>
        new(
            id ?? BudgetId.New(),
            month ?? D(12, 1),
            currency ?? Usd,
            [new PlanBudgetCategoryInput(FoodCategory, "Еда", limit, actual, [Food])],
            0m,
            excluded);

    private static PlanOccurrenceInput Plan(DateOnly date, decimal amount, OperationTypeId? type = null, CurrencyId? currency = null, decimal executed = 0m) =>
        new(
            PlannedTransactionId.New(), date, date, type ?? Food, PlanDirection.Expense, currency ?? Usd, Main, false,
            PlanItemStatus.Expected, amount, executed, amount - executed, 0m, 0m, []);

    private static PlanLedgerOperationInput Expense(DateOnly date, decimal amount) =>
        new(OperationId.New(), PlanLedgerKind.Expense, date, Usd, amount, Food, [new PlanPostingInput(Cash, Main, Usd, -amount)]);

    private static FinancialPlanResult Calculate(
        IEnumerable<PlanBudgetInput> budgets,
        IEnumerable<PlanOccurrenceInput>? occurrences = null,
        IEnumerable<PlanLedgerOperationInput>? ledger = null,
        DateOnly? from = null,
        DateOnly? to = null,
        PlanScopeKind scope = PlanScopeKind.IncludedInTotal,
        decimal cash = 1000m,
        IEnumerable<PlanOccurrenceInput>? tail = null)
    {
        var f = from ?? D(12, 1);
        var t = to ?? D(12, 31);
        var account = new PlanAccountInput(Cash, Main, Usd, cash, 0m, D(1, 1, 2020));
        var closings = FinancialPlanCalculator.RequiredClosingDates(f, t, AsOf)
            .ToDictionary(d => new PlanAccountDate(Cash, d), _ => cash);
        var input = new FinancialPlanInput(
            AsOf, f, t,
            new PlanScopeInput(scope, new HashSet<WalletId> { Main }, new HashSet<WalletId>()),
            [account], closings, (occurrences ?? []).ToList(), [], (ledger ?? []).ToList(), [],
            budgets.ToList(), (tail ?? []).ToList());
        return FinancialPlanCalculator.Calculate(input, Rates());
    }

    private static PlanBudgetCategoryResult Category(FinancialPlanResult result, string month) =>
        result.Budgets.Single(m => m.Month == month).Budgets.Single().Categories.Single();

    // ---- Оракул 20: 500 / 100, планов нет → 400 поровну по 26 дням 06.12–31.12 ----

    [Fact]
    public void Oracle20_limit_500_actual_100_without_plans_expects_400_spread_over_the_remaining_days()
    {
        var result = Calculate([Budget(500m, 100m)], ledger: [Expense(D(12, 3), 100m)]);

        var category = Category(result, "2026-12");
        (category.Limit, category.Actual, category.Remaining, category.RemainingPlannedExpense).Should().Be((500m, 100m, 400m, 0m));
        (category.Estimate, category.EstimateFrom, category.EstimateTo, category.EstimateInForecast)
            .Should().Be((400m, AsOf, D(12, 31), true));

        var budgetDays = result.Forecast.Days.Where(d => d.BudgetOutflow > 0m).ToList();
        budgetDays.Select(d => d.Date).Should().Equal(Enumerable.Range(0, 26).Select(i => AsOf.AddDays(i)));
        budgetDays.Take(25).Should().OnlyContain(d => d.BudgetOutflow == 15.38461538m, "доля округляется вниз до 8 знаков");
        budgetDays[^1].BudgetOutflow.Should().Be(400m - 15.38461538m * 25, "остаток округления — в последний день");
        budgetDays.Sum(d => d.BudgetOutflow).Should().Be(400m);

        var totals = result.Totals;
        totals.Forecast.BudgetExpense.Should().Be(400m);
        totals.Forecast.Expense.Should().Be(0m, "оценка по бюджету — отдельной строкой");
        totals.Forecast.ExpectedExpense.Should().Be(500m, "факт 100 + оценка 400");
        totals.Schedule.ActiveExpense.Should().Be(0m, "в расписание оценка не входит");
        totals.Balances.CashEnd.Should().Be(600m);
        totals.Balances.FreeEnd.Should().Be(600m);
        totals.StatusOf(PlanMetric.Budgets).Should().Be(PlanCoverageStatus.Complete);

        var row = result.Months.Single().Rows.Single(r => r.GroupKind == PlanRowGroupKind.Budget);
        (row.Direction, row.ExpenseCategoryId, row.Forecast, row.Assigned, row.Actual)
            .Should().Be((PlanDirection.Expense, FoodCategory, 400m, 0m, 0m));
    }

    // ---- Правило владельца для вкладки «Бюджеты»: осталось max(0, лимит − факт), поровну по оставшимся дням ----

    [Fact]
    public void Remaining_to_spend_is_limit_minus_actual_spread_over_the_remaining_days_without_rounding()
    {
        var result = Calculate([Budget(500m, 100m)], ledger: [Expense(D(12, 3), 100m)]);

        var category = Category(result, "2026-12");
        (category.RemainingToSpend, category.RemainingDays).Should().Be((400m, (int?)26), "06.12–31.12 включительно");
        category.RemainingPerDay.Should().Be(400m / 26m, "без округления на сервере");
    }

    [Fact]
    public void Remaining_to_spend_does_not_subtract_planned_expenses_unlike_the_estimate()
    {
        var result = Calculate([Budget(500m, 100m)], occurrences: [Plan(D(12, 20), 300m)]);

        var category = Category(result, "2026-12");
        category.Estimate.Should().Be(100m, "оценка для прогноза вычитает план");
        category.RemainingToSpend.Should().Be(400m, "«осталось» — только лимит минус факт");
        category.RemainingPerDay.Should().Be(400m / 26m);
    }

    [Fact]
    public void Remaining_to_spend_is_zero_when_overspent()
    {
        var category = Category(Calculate([Budget(500m, 600m)]), "2026-12");

        (category.Remaining, category.RemainingToSpend, category.RemainingPerDay, category.RemainingDays)
            .Should().Be((-100m, 0m, (decimal?)0m, (int?)26));
    }

    [Fact]
    public void Remaining_days_cover_the_whole_future_month_and_are_null_for_a_past_month()
    {
        var result = Calculate(
            [Budget(310m, 0m, D(1, 1, 2027)), Budget(500m, 120m, D(11, 1))],
            from: D(11, 1), to: D(1, 31, 2027));

        var january = Category(result, "2027-01");
        (january.RemainingToSpend, january.RemainingPerDay, january.RemainingDays).Should().Be((310m, (decimal?)10m, (int?)31));
        var november = Category(result, "2026-11");
        (november.RemainingToSpend, november.RemainingPerDay, november.RemainingDays).Should().Be((380m, (decimal?)null, (int?)null));
    }

    // ---- Оракул 21: с планом 300 → 100; факт 600 → 0 ----

    [Fact]
    public void Oracle21_planned_expense_of_the_category_is_not_counted_twice()
    {
        var result = Calculate([Budget(500m, 100m)], occurrences: [Plan(D(12, 20), 300m)]);

        Category(result, "2026-12").Estimate.Should().Be(100m);
        Category(result, "2026-12").RemainingPlannedExpense.Should().Be(300m);
        result.Totals.Forecast.Expense.Should().Be(300m);
        result.Totals.Forecast.BudgetExpense.Should().Be(100m);
        (result.Totals.Forecast.Expense + result.Totals.Forecast.BudgetExpense).Should().Be(400m, "сверх факта ожидается 400, без задвоения");
        result.Totals.Balances.CashEnd.Should().Be(600m);

        var overspent = Calculate([Budget(500m, 600m)], occurrences: [Plan(D(12, 20), 300m)]);
        Category(overspent, "2026-12").Estimate.Should().Be(0m);
        Category(overspent, "2026-12").IsOverspent.Should().BeTrue();
        overspent.Totals.Forecast.BudgetExpense.Should().Be(0m);
    }

    [Fact]
    public void Actual_250_and_plan_300_estimate_zero_and_forecast_above_the_limit_by_50()
    {
        var result = Calculate([Budget(500m, 250m)], occurrences: [Plan(D(12, 20), 300m)], ledger: [Expense(D(12, 2), 250m)]);

        var category = Category(result, "2026-12");
        category.Estimate.Should().Be(0m);
        category.IsPlanAboveRemaining.Should().BeTrue("план 300 больше остатка лимита 250");
        result.Totals.Forecast.BudgetExpense.Should().Be(0m);
        result.Totals.Forecast.ExpectedExpense.Should().Be(550m, "250 + 300 — на 50 выше лимита, ничего не обнуляется");
        result.Forecast.Days.Should().OnlyContain(d => d.BudgetOutflow == 0m);
    }

    [Fact]
    public void Plans_of_other_types_or_executed_parts_do_not_reduce_the_estimate_but_carried_overdue_does()
    {
        var result = Calculate(
            [Budget(500m, 0m)],
            occurrences:
            [
                Plan(D(12, 20), 100m, type: Other),
                Plan(D(12, 22), 100m, executed: 60m),
                Plan(D(11, 20), 50m), // просрочка — на asOf, в текущем месяце
                Plan(D(1, 10, 2027), 70m), // январь — не декабрь
            ]);

        Category(result, "2026-12").RemainingPlannedExpense.Should().Be(90m, "40 остатка + 50 просрочки");
        Category(result, "2026-12").Estimate.Should().Be(410m);
    }

    [Fact]
    public void Tail_occurrences_after_the_period_count_for_the_month_of_To_but_not_in_the_trajectory()
    {
        var result = Calculate(
            [Budget(500m, 0m)], to: D(12, 15), tail: [Plan(D(12, 20), 300m)]);

        Category(result, "2026-12").Estimate.Should().Be(200m);
        result.Totals.Forecast.Expense.Should().Be(0m);
        result.Totals.Forecast.BudgetExpense.Should().Be(Math.Round(200m / 26, 8, MidpointRounding.ToZero) * 10,
            "в период входят только доли дней 06.12–15.12");
    }

    // ---- Валюты: каждый бюджет в своей валюте против своего факта ----

    [Fact]
    public void Budget_in_another_currency_is_estimated_in_its_currency_and_converted_by_Latest()
    {
        var eurBudget = new PlanBudgetInput(
            BudgetId.New(), D(12, 1), Eur,
            [new PlanBudgetCategoryInput(FoodCategory, "Еда", 500m, 100m, [Food])], 0m, 0);
        var usdBudget = Budget(200m, 50m);

        var result = Calculate([eurBudget, usdBudget], occurrences: [Plan(D(12, 20), 110m)]);

        var budgets = result.Budgets.Single().Budgets;
        var eur = budgets.Single(b => b.CurrencyId == Eur).Categories.Single();
        eur.RemainingPlannedExpense.Should().Be(100m, "110 USD = 100 EUR по последнему курсу");
        eur.Estimate.Should().Be(300m);
        var usd = budgets.Single(b => b.CurrencyId == Usd).Categories.Single();
        usd.RemainingPlannedExpense.Should().Be(110m);
        usd.Estimate.Should().Be(40m);
        result.Totals.Forecast.BudgetExpense.Should().Be(330m + 40m, "300 EUR × 1.10 + 40 USD");
        result.Rates.Should().Contain(r => r.FromCurrencyId == Eur && r.Basis == PlanRateBasis.Latest);
    }

    [Fact]
    public void Budget_currency_without_rate_goes_to_exclusions_and_marks_Forecast_and_Budgets_partial()
    {
        var budget = Budget(500m, 100m, currency: NoRate);

        var result = Calculate([budget]);

        var category = Category(result, "2026-12");
        category.Estimate.Should().Be(400m, "в валюте бюджета оценка считается");
        category.EstimateInForecast.Should().BeFalse();
        result.Totals.Forecast.BudgetExpense.Should().Be(0m);
        var exclusion = result.Exclusions.Should().ContainSingle(e => e.Item.SourceType == PlanExclusionSource.BudgetEstimate).Subject;
        (exclusion.Item.BudgetId, exclusion.Item.ExpenseCategoryId, exclusion.Amount, exclusion.CurrencyId)
            .Should().Be((budget.BudgetId, FoodCategory, 400m, NoRate));
        result.Totals.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Partial);
        result.Totals.StatusOf(PlanMetric.Budgets).Should().Be(PlanCoverageStatus.Partial);
    }

    [Fact]
    public void A_month_names_only_the_exclusions_of_its_own_budgets()
    {
        var december = Budget(500m, 100m, currency: NoRate);
        var january = Budget(300m, 0m, month: D(1, 1, 2027), currency: NoRate);

        var result = Calculate(
            [december, january],
            occurrences: [Plan(D(1, 10, 2027), 50m, currency: NoRate)],
            to: D(1, 31, 2027));

        int[] Ids(string month, PlanMetric metric) => result.Months.Single(m => m.Month == month).Totals.Coverage
            .Single(c => c.Metric == metric).Details.SelectMany(d => d.ExclusionIds).Distinct().Order().ToArray();
        int[] Of(BudgetId budget) => result.Exclusions.Where(e => e.Item.BudgetId == budget).Select(e => e.Id).Order().ToArray();

        Of(december.BudgetId).Should().NotBeEmpty();
        Of(january.BudgetId).Should().NotBeEmpty();
        Ids("2026-12", PlanMetric.Budgets).Should().Equal(Of(december.BudgetId));
        Ids("2027-01", PlanMetric.Budgets).Should().Equal(Of(january.BudgetId));
        Ids("2026-12", PlanMetric.Forecast).Should().Equal(Of(december.BudgetId), "the January budget is not a cause of an incomplete December forecast");
    }

    [Fact]
    public void Planned_expense_without_rate_leaves_the_estimate_null()
    {
        var result = Calculate([Budget(500m, 0m)], occurrences: [Plan(D(12, 20), 100m, currency: NoRate)]);

        var category = Category(result, "2026-12");
        (category.RemainingPlannedExpense, category.Estimate, category.EstimateInForecast).Should().Be(((decimal?)null, (decimal?)null, false));
        result.Exclusions.Should().Contain(e => e.Item.SourceType == PlanExclusionSource.BudgetPlannedExpense && e.Amount == 100m);
        result.Totals.StatusOf(PlanMetric.Budgets).Should().Be(PlanCoverageStatus.Partial);
    }

    [Fact]
    public void Excluded_operations_of_the_execution_mark_Budgets_partial()
    {
        var result = Calculate([Budget(500m, 100m, excluded: 2)]);

        result.Totals.StatusOf(PlanMetric.Budgets).Should().Be(PlanCoverageStatus.Partial);
        result.Totals.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Complete);
        result.Budgets.Single().Budgets.Single().ExcludedOperationCount.Should().Be(2);
    }

    // ---- Оракул 22: будущий и прошедший месяц, без переноса ----

    [Fact]
    public void Oracle22_future_month_spreads_over_all_days_past_month_only_actual_no_carry_over()
    {
        var result = Calculate(
            [Budget(310m, 0m, D(1, 1, 2027)), Budget(500m, 120m, D(11, 1))],
            from: D(11, 1), to: D(2, 28, 2027));

        var january = Category(result, "2027-01");
        (january.Estimate, january.EstimateFrom, january.EstimateTo).Should().Be((310m, D(1, 1, 2027), D(1, 31, 2027)));
        var januaryDays = result.Forecast.Days.Where(d => d.Date.Month == 1 && d.BudgetOutflow > 0m).ToList();
        januaryDays.Should().HaveCount(31).And.OnlyContain(d => d.BudgetOutflow == 10m);

        var november = Category(result, "2026-11");
        (november.Actual, november.Estimate, november.EstimateFrom, november.EstimateInForecast)
            .Should().Be((120m, (decimal?)null, (DateOnly?)null, false));
        result.Budgets.Single(m => m.Month == "2027-02").Budgets.Should().BeEmpty();
        result.Months.Single(m => m.Month == "2027-02").Totals.Forecast.BudgetExpense.Should().Be(0m);
        result.Months.Single(m => m.Month == "2027-01").Totals.Forecast.BudgetExpense.Should().Be(310m);
        result.Months.Single(m => m.Month == "2026-11").Totals.Forecast.BudgetExpense.Should().Be(0m);
        result.Totals.Forecast.BudgetExpense.Should().Be(310m);
    }

    [Fact]
    public void Future_period_starts_from_the_trajectory_including_the_estimates_of_the_months_before_it()
    {
        var result = Calculate([Budget(500m, 100m), Budget(310m, 0m, D(1, 1, 2027))], from: D(1, 1, 2027), to: D(1, 31, 2027));

        result.Budgets.Single().Month.Should().Be("2027-01");
        var balances = result.Totals.Balances;
        balances.CashStart.Should().Be(600m, "1000 − декабрьская оценка 400");
        balances.CashEnd.Should().Be(290m);
        result.Totals.Forecast.BudgetExpense.Should().Be(310m);
    }

    // ---- Область ----

    [Fact]
    public void Wallets_scope_shows_the_estimate_but_keeps_it_out_of_the_trajectory()
    {
        var result = Calculate([Budget(500m, 100m)], scope: PlanScopeKind.Wallets);

        var category = Category(result, "2026-12");
        (category.Estimate, category.EstimateInForecast).Should().Be((400m, false));
        result.Totals.Forecast.BudgetExpense.Should().Be(0m);
        result.Totals.Balances.CashEnd.Should().Be(1000m);
        result.Months.Single().Rows.Should().NotContain(r => r.GroupKind == PlanRowGroupKind.Budget);
        result.Assumptions.Should().Contain(a => a.Contains("бюджет", StringComparison.OrdinalIgnoreCase));
    }

    // ---- Ревью #58, R3: вычитаются только плановые расходы, входящие в прогноз той же области ----

    [Fact]
    public void Planned_expense_of_a_wallet_outside_the_scope_does_not_lower_the_budget_estimate()
    {
        var outside = WalletId.New();
        var outsidePlan = new PlanOccurrenceInput(
            PlannedTransactionId.New(), D(12, 20), D(12, 20), Food, PlanDirection.Expense, Usd, outside, false,
            PlanItemStatus.Expected, 300m, 0m, 300m, 0m, 0m, []);
        var walletless = new PlanOccurrenceInput(
            PlannedTransactionId.New(), D(12, 21), D(12, 21), Food, PlanDirection.Expense, Usd, null, false,
            PlanItemStatus.Expected, 50m, 0m, 50m, 0m, 0m, []);

        var result = Calculate([Budget(500m, 100m)], occurrences: [outsidePlan, walletless]);

        var category = Category(result, "2026-12");
        category.RemainingPlannedExpense.Should().Be(50m, "план кошелька вне области в прогноз не входит и оценку не уменьшает");
        category.Estimate.Should().Be(350m, "500 − 100 − 50 (план без кошелька входит в прогноз области IncludedInTotal)");
        result.Totals.Forecast.Expense.Should().Be(50m);
        result.Totals.Forecast.BudgetExpense.Should().Be(350m);
        (result.Totals.Forecast.Expense + result.Totals.Forecast.BudgetExpense)
            .Should().Be(400m, "ожидаемый расход области = лимит − факт, план чужого кошелька его не занижает");
    }
}
