using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using LupexWallet.Planning.Application;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// Release blocker #98 (ADR-0020 §2, §5; ADR-0025): the yearly matrix and the expansion of a saved plan count every assignment and
/// every operation once. Plan December 2026 – January 2027 in USD, SpendableIncluded, one account with 10 000, asOf 2026-12-25
/// (unless stated). Template of a month: salary 1 000 on the 5th (income), everyday «Еда» 500 (cap), a scheduled grocery
/// expense 200 on the 20th of the same type (inside the cap).
/// </summary>
public sealed class FinancialPlanMatrixAttributionTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly WalletId Main = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly OperationTypeId Salary = OperationTypeId.New();
    private static readonly OperationTypeId Food = OperationTypeId.New();
    private static readonly OperationTypeId Rent = OperationTypeId.New();
    private static readonly PlannedTransactionId SalaryPlan = PlannedTransactionId.New();
    private static readonly PlannedTransactionId GroceryPlan = PlannedTransactionId.New();
    private static readonly PlannedTransactionId RentPlan = PlannedTransactionId.New();
    private static readonly PlannedTransactionId DeletedPlan = PlannedTransactionId.New();
    private static readonly LoanId Loan = LoanId.New();
    private static readonly FundId Goal = FundId.New();
    private static readonly ExpenseCategoryId FoodCategory = ExpenseCategoryId.New();
    private static readonly Guid FoodKey = Guid.NewGuid();
    private static readonly Guid PlanId = Guid.NewGuid();
    private static readonly Guid FixedSchedule = Guid.NewGuid();

    private static DateOnly D(int month, int day) => new(month == 12 ? 2026 : 2027, month, day);

    private static readonly DateOnly[] Months = [D(12, 1), D(1, 1)];

    private enum Execution
    {
        None,
        Full,
        Partial,
    }

    private sealed class Scenario
    {
        public DateOnly AsOf { get; init; } = D(12, 25);
        public bool Grocery { get; init; } = true;
        public decimal GroceryAmount { get; init; } = 200m;
        public CurrencyId GroceryCurrency { get; init; } = Usd;
        public Execution DecemberGrocery { get; init; } = Execution.None;
        public decimal Cap { get; init; } = 500m;
        public decimal? JanuaryCap { get; init; }
        public bool BudgetLink { get; init; }
        public bool LoanInPlan { get; init; }
        public bool Fund { get; init; }
        public bool RentPaidWithFoodType { get; init; }
        public List<PlanLedgerOperationInput> Extra { get; } = [];
        public List<PlanReserveOccurrenceInput> Reserves { get; } = [];
        public List<FinancialPlanEntryView> ExtraEntries { get; } = [];
    }

    private static IReadOnlyList<ScopeWallet> Wallets() => [new(Main, IncludeInTotal: true, IsArchived: false, [new(Cash, false)])];

    private static PlanLedgerOperationInput Linked(PlannedTransactionId plan, DateOnly date, decimal amount, PlanLedgerKind kind, OperationTypeId type) =>
        new(OperationId.New(), kind, date, Usd, amount, type,
            [new PlanPostingInput(Cash, Main, Usd, kind == PlanLedgerKind.Income ? amount : -amount)], plan, date);

    private static PlanLedgerOperationInput Spent(DateOnly date, decimal amount, OperationTypeId type) =>
        new(OperationId.New(), PlanLedgerKind.Expense, date, Usd, amount, type, [new PlanPostingInput(Cash, Main, Usd, -amount)]);

    private static FinancialPlanDefinitionView Definition(Scenario s)
    {
        var months = new List<FinancialPlanMonthView>();
        foreach (var month in Months)
        {
            var entries = new List<FinancialPlanEntryView>
            {
                new(FinancialPlanEntryKind.PlannedTransaction, SalaryPlan.Value, "Зарплата", null, []) { Direction = "Income" },
            };
            if (s.Grocery)
            {
                entries.Add(new FinancialPlanEntryView(FinancialPlanEntryKind.PlannedTransaction, GroceryPlan.Value, "Продукты на неделю", null, [])
                {
                    Direction = "Expense",
                });
            }

            entries.Add(s.BudgetLink
                ? new FinancialPlanEntryView(FinancialPlanEntryKind.BudgetCategory, FoodCategory.Value, "Продукты", null, [])
                : new FinancialPlanEntryView(
                    FinancialPlanEntryKind.Everyday, FoodKey, "Еда", month == D(1, 1) && s.JanuaryCap is { } cap ? cap : s.Cap, [Food.Value]));
            if (s.LoanInPlan)
            {
                entries.Add(new FinancialPlanEntryView(FinancialPlanEntryKind.Loan, Loan.Value, "Рассрочка", null, []));
            }

            if (s.Fund)
            {
                entries.Add(new FinancialPlanEntryView(FinancialPlanEntryKind.Fund, Goal.Value, "Цель", null, []));
            }

            if (s.RentPaidWithFoodType)
            {
                entries.Add(new FinancialPlanEntryView(FinancialPlanEntryKind.PlannedTransaction, RentPlan.Value, "Аренда", null, []) { Direction = "Expense" });
            }

            entries.AddRange(s.ExtraEntries);
            months.Add(new FinancialPlanMonthView(month, entries));
        }

        return new FinancialPlanDefinitionView(PlanId, "Год", D(12, 1), D(1, 31), Usd, FinancialPlanScopeKind.SpendableIncluded, "Open", 1, months);
    }

    private static FinancialPlanResult Project(Scenario s, FinancialPlanDefinitionView plan)
    {
        var asOf = s.AsOf;
        var occurrences = new List<PlanOccurrenceInput>();
        var ledger = new List<PlanLedgerOperationInput>(s.Extra);
        foreach (var month in Months)
        {
            var salaryDate = month.AddDays(4);
            var salaryDone = salaryDate < asOf;
            occurrences.Add(new PlanOccurrenceInput(
                SalaryPlan, salaryDate, salaryDate, Salary, PlanDirection.Income, Usd, Main, false,
                salaryDone ? PlanItemStatus.Executed : PlanItemStatus.Expected, 1000m, salaryDone ? 1000m : 0m, salaryDone ? 0m : 1000m, 0m, 0m, []));
            if (salaryDone)
            {
                ledger.Add(Linked(SalaryPlan, salaryDate, 1000m, PlanLedgerKind.Income, Salary));
            }

            if (s.Grocery)
            {
                var date = month.AddDays(19);
                var executed = month == D(12, 1) ? s.DecemberGrocery switch
                {
                    Execution.Full => s.GroceryAmount,
                    Execution.Partial => 150m,
                    _ => 0m,
                } : 0m;
                var executions = new List<PlanExecutionInput>();
                if (executed > 0m)
                {
                    var op = Linked(GroceryPlan, date, executed, PlanLedgerKind.Expense, Food);
                    ledger.Add(op);
                    executions.Add(new PlanExecutionInput(op.OperationId, date, executed, true));
                }

                var status = executed == 0m ? PlanItemStatus.Expected
                    : executed < s.GroceryAmount ? PlanItemStatus.PartiallyExecuted : PlanItemStatus.Executed;
                occurrences.Add(new PlanOccurrenceInput(
                    GroceryPlan, date, date, Food, PlanDirection.Expense, s.GroceryCurrency, Main, false, status,
                    s.GroceryAmount, executed, s.GroceryAmount - executed, 0m, 0m, executions));
            }
        }

        if (s.RentPaidWithFoodType)
        {
            // The rent occurrence of December is paid by an operation of the «Еда» type (the type was changed at execution).
            var op = Linked(RentPlan, D(12, 10), 300m, PlanLedgerKind.Expense, Food);
            ledger.Add(op);
            occurrences.Add(new PlanOccurrenceInput(
                RentPlan, D(12, 10), D(12, 10), Rent, PlanDirection.Expense, Usd, Main, false, PlanItemStatus.Executed,
                300m, 300m, 0m, 0m, 0m, [new PlanExecutionInput(op.OperationId, D(12, 10), 300m, true)]));
        }

        var loans = new List<LoanScheduleInput>();
        if (s.LoanInPlan)
        {
            loans.Add(new LoanScheduleInput(
                Loan, "Рассрочка", Usd,
                [new LoanScheduleItemInput(1, D(1, 15), 100m, 100m, 0m, 0m, 100m, 0m, PlanItemStatus.Expected, PlanItemStatus.Expected)],
                0m, 0m, 0m, 0m, 0m)
            {
                DefaultWalletId = Main,
                ExpenseOperationTypeId = Food,
            });
        }

        var budgets = s.BudgetLink
            ? Months.Select(m => new PlanBudgetInput(
                BudgetId.New(), m, Usd,
                [new PlanBudgetCategoryInput(FoodCategory, "Продукты", s.Cap, ledger.Where(o => o.OperationTypeId == Food && o.OperationDate >= m && o.OperationDate < m.AddMonths(1)).Sum(o => o.Amount), [Food])],
                0m, 0)).ToList()
            : null;

        var funds = s.Fund
            ? new List<PlanFundInput> { new(Goal, "Цель", Usd, 100000m, 100000m, null, DateTimeOffset.UnixEpoch) }
            : [];

        const decimal balance = 10000m;
        var from = D(12, 1);
        var to = D(1, 31);
        var closings = FinancialPlanCalculator.RequiredClosingDates(from, to, asOf).ToDictionary(d => new PlanAccountDate(Cash, d), _ => balance);
        var input = new FinancialPlanInput(
            asOf, from, to, ReportingScopePolicy.Resolve(PlanScopeKind.SpendableIncluded, Wallets()),
            [new PlanAccountInput(Cash, Main, Usd, balance, 0m, new DateOnly(2020, 1, 1))], closings,
            occurrences, loans, ledger, [], Budgets: budgets, Funds: funds, ReserveOccurrences: s.Reserves)
        {
            AssignmentPlans = [GetFinancialPlanQueryHandler.ToAssignmentPlan(plan)],
        };
        var rates = new PlanRateTable.Builder(Usd, asOf).WithCode(Eur, "EUR").WithLatest(Eur, 1.1m, asOf).Build();
        return FinancialPlanCalculator.Calculate(input, rates);
    }

    private static FinancialPlanMatrix Matrix(Scenario s, FinancialPlanBaselineView? baseline = null, IReadOnlyList<MatrixFundFact>? fundFacts = null)
    {
        var plan = Definition(s);
        return FinancialPlanMatrixBuilder.Build(plan, Project(s, plan), baseline, fundFacts ?? [], null);
    }

    private static FinancialPlanExpansionView Expansion(Scenario s, IReadOnlyList<MatrixFundFact>? fundFacts = null)
    {
        var plan = Definition(s);
        return FinancialPlanExpansionService.Map(plan, Project(s, plan), fundFacts ?? []);
    }

    private static MatrixMonth Month(FinancialPlanMatrix matrix, int month) => matrix.Months.Single(m => m.Month == D(month, 1));

    private static MatrixItem Item(MatrixMonth month, Guid sourceId) => month.Items.Single(i => i.SourceId == sourceId);

    // ---- 1. A scheduled expense inside a limit of the same type is part of the limit, not a second assignment ----

    [Fact]
    public void Scheduled_expense_inside_the_cap_leaves_assigned_500_and_unallocated_500()
    {
        var expansion = Expansion(new Scenario());
        var january = expansion.Months.Single(m => m.Month == D(1, 1));
        january.Income.Should().Be(1000m);
        january.Assigned.Should().Be(500m, "the 200 grocery expense is inside the 500 cap (not 700)");
        january.Unallocated.Should().Be(500m, "not 300");
        january.Items.Single(i => i.SourceId == GroceryPlan.Value).IncludedIn
            .Should().Be(new FinancialPlanItemRef(FinancialPlanEntryKind.Everyday, FoodKey));
        january.Items.Single(i => i.SourceId == FoodKey).Amount.Should().Be(500m);

        var matrix = Matrix(new Scenario());
        var month = Month(matrix, 1);
        month.Assigned.Planned.Should().Be(500m);
        month.Unallocated.Should().Be(500m);
        month.Assigned.Forecast.Should().Be(500m, "the forecast of the cap includes the scheduled 200: 200 + estimate 300");
        Item(month, GroceryPlan.Value).IncludedIn.Should().Be(new FinancialPlanItemRef(FinancialPlanEntryKind.Everyday, FoodKey));
        Item(month, GroceryPlan.Value).Amounts.Planned.Should().Be(200m, "the line keeps its own amount");
        Item(month, FoodKey).Amounts.Forecast.Should().Be(500m);
        matrix.Totals.Assigned.Planned.Should().Be(1000m);
        matrix.Totals.Unallocated.Should().Be(1000m);
    }

    [Fact]
    public void Executed_expense_inside_the_cap_is_an_actual_of_200_once_not_400()
    {
        var matrix = Matrix(new Scenario { DecemberGrocery = Execution.Full });

        var december = Month(matrix, 12);
        december.Assigned.Planned.Should().Be(500m);
        december.Unallocated.Should().Be(500m);
        december.Assigned.Actual.Should().Be(200m, "the operation of the grocery plan is counted once");
        december.Assigned.Remaining.Should().Be(300m);
        december.Assigned.Forecast.Should().Be(500m);
        var food = Item(december, FoodKey).Amounts;
        food.Actual.Should().Be(200m);
        food.Remaining.Should().Be(300m);
        var grocery = Item(december, GroceryPlan.Value);
        grocery.Amounts.Actual.Should().Be(200m);
        grocery.IncludedIn.Should().NotBeNull();
        grocery.Details.Should().ContainSingle(d => d.Type == "Execution" && d.OperationId != null && d.Amount == 200m);
        december.FactExpense.Should().Be(200m);
    }

    [Fact]
    public void Expense_above_the_cap_is_an_overrun_of_the_cap_not_a_second_limit()
    {
        var scenario = new Scenario { DecemberGrocery = Execution.Full };
        scenario.Extra.Add(Spent(D(12, 22), 400m, Food));
        var december = Month(Matrix(scenario), 12);

        december.Assigned.Planned.Should().Be(500m);
        december.Assigned.Actual.Should().Be(600m);
        december.Assigned.Remaining.Should().Be(-100m);
        december.Assigned.Forecast.Should().Be(600m);
        december.Unallocated.Should().Be(500m);
    }

    [Fact]
    public void Partially_executed_expense_inside_the_cap_keeps_the_rest_once()
    {
        var december = Month(Matrix(new Scenario { DecemberGrocery = Execution.Partial }), 12);

        december.Assigned.Planned.Should().Be(500m);
        december.Assigned.Actual.Should().Be(150m);
        // 150 spent + 50 still expected of the plan + max(0, 500 − 150 − 50) = 500.
        december.Assigned.Forecast.Should().Be(500m);
        Item(december, GroceryPlan.Value).Amounts.Forecast.Should().Be(200m);
    }

    [Fact]
    public void Scheduled_expenses_above_the_cap_are_assigned_in_full()
    {
        var expansion = Expansion(new Scenario { GroceryAmount = 700m });

        var january = expansion.Months.Single(m => m.Month == D(1, 1));
        january.Assigned.Should().Be(700m, "max(cap 500, scheduled 700 inside it)");
        january.Unallocated.Should().Be(300m);
    }

    [Fact]
    public void Loan_payment_of_the_category_type_and_a_month_override_stay_inside_the_cap()
    {
        var january = Expansion(new Scenario { LoanInPlan = true }).Months.Single(m => m.Month == D(1, 1));
        january.Items.Single(i => i.SourceId == Loan.Value).IncludedIn.Should().Be(new FinancialPlanItemRef(FinancialPlanEntryKind.Everyday, FoodKey));
        january.Assigned.Should().Be(500m, "grocery 200 + loan 100 inside the cap 500");

        var overridden = Expansion(new Scenario { LoanInPlan = true, JanuaryCap = 250m }).Months.Single(m => m.Month == D(1, 1));
        overridden.Assigned.Should().Be(300m, "the January override 250 is below the 300 scheduled inside it");
        overridden.Items.Single(i => i.SourceId == FoodKey).Amount.Should().Be(300m);
        Expansion(new Scenario { LoanInPlan = true, JanuaryCap = 250m }).Months.Single(m => m.Month == D(12, 1)).Assigned.Should().Be(500m);
    }

    [Fact]
    public void Scheduled_expense_in_another_currency_is_inside_the_cap_by_the_latest_rate()
    {
        var expansion = Expansion(new Scenario { GroceryCurrency = Eur, GroceryAmount = 100m });
        var january = expansion.Months.Single(m => m.Month == D(1, 1));
        january.Items.Single(i => i.SourceId == GroceryPlan.Value).Amount.Should().Be(110m);
        january.Assigned.Should().Be(500m);

        var small = Expansion(new Scenario { GroceryCurrency = Eur, GroceryAmount = 100m, Cap = 100m }).Months.Single(m => m.Month == D(1, 1));
        small.Assigned.Should().Be(110m, "110 USD scheduled inside a 100 cap");
    }

    [Fact]
    public void Budget_category_link_is_a_cap_for_the_scheduled_expense_of_its_types()
    {
        var scenario = new Scenario { BudgetLink = true, DecemberGrocery = Execution.Full };
        var matrix = Matrix(scenario);

        var january = Month(matrix, 1);
        january.Assigned.Planned.Should().Be(500m);
        january.Unallocated.Should().Be(500m);
        Item(january, GroceryPlan.Value).IncludedIn.Should().Be(new FinancialPlanItemRef(FinancialPlanEntryKind.BudgetCategory, FoodCategory.Value));
        var december = Month(matrix, 12);
        december.Assigned.Actual.Should().Be(200m);
        december.Assigned.Planned.Should().Be(500m);
    }

    [Fact]
    public void Operation_of_a_plan_outside_the_cap_with_a_type_of_the_cap_is_counted_once()
    {
        var december = Month(Matrix(new Scenario { Grocery = false, RentPaidWithFoodType = true }), 12);

        Item(december, RentPlan.Value).Amounts.Actual.Should().Be(300m);
        Item(december, RentPlan.Value).IncludedIn.Should().BeNull();
        Item(december, FoodKey).Amounts.Actual.Should().Be(0m, "the rent operation is attributed to the rent line");
        december.Assigned.Actual.Should().Be(300m, "not 600");
    }

    // ---- 2. An executed fund contribution stays assigned ----

    private static PlanReserveOccurrenceInput Contribution(DateOnly date, decimal amount, DateOnly? original = null) =>
        new(FixedSchedule, Goal, Cash, Main, Usd, date, amount, DateTimeOffset.UnixEpoch)
        {
            IsStrategy = true,
            Strategy = "Fixed",
            OriginalDate = original ?? date,
        };

    [Fact]
    public void Executed_fixed_contribution_keeps_assigned_100_actual_100_rest_0_and_unallocated()
    {
        var before = new Scenario { Fund = true, AsOf = D(12, 10) };
        before.Reserves.Add(Contribution(D(12, 15), 100m));
        before.Reserves.Add(Contribution(D(1, 15), 100m));
        var planned = Month(Matrix(before), 12);
        Item(planned, Goal.Value).Amounts.Planned.Should().Be(100m);

        // Executed on the 15th: Funds no longer lists the occurrence, the fact is 100 by the occurrence date.
        var after = new Scenario { Fund = true, AsOf = D(12, 20) };
        after.Reserves.Add(Contribution(D(1, 15), 100m));
        var facts = new[] { new MatrixFundFact(Goal.Value, D(12, 15), 100m) };
        var december = Month(Matrix(after, fundFacts: facts), 12);
        var fund = Item(december, Goal.Value);
        fund.Amounts.Planned.Should().Be(100m);
        fund.Amounts.Actual.Should().Be(100m);
        fund.Amounts.Remaining.Should().Be(0m);
        fund.Amounts.Forecast.Should().Be(100m);
        december.Unallocated.Should().Be(planned.Unallocated, "an execution does not free the assignment");
        Expansion(after, facts).Months.Single(m => m.Month == D(12, 1)).Assigned.Should().Be(600m);
    }

    [Fact]
    public void Partially_executed_and_cancelled_contributions_keep_executed_plus_still_expected()
    {
        // 60 of 100 executed on the 15th, the rest 40 is open (Funds dates it at asOf).
        var partial = new Scenario { Fund = true, AsOf = D(12, 20) };
        partial.Reserves.Add(Contribution(D(12, 20), 40m, D(12, 15)));
        var facts = new[] { new MatrixFundFact(Goal.Value, D(12, 15), 60m) };
        var fund = Item(Month(Matrix(partial, fundFacts: facts), 12), Goal.Value).Amounts;
        fund.Planned.Should().Be(100m);
        fund.Actual.Should().Be(60m);
        fund.Remaining.Should().Be(40m);
        fund.Forecast.Should().Be(100m);

        // The rest 40 cancelled: only what was executed stays assigned.
        var cancelled = Item(Month(Matrix(new Scenario { Fund = true, AsOf = D(12, 20) }, fundFacts: facts), 12), Goal.Value).Amounts;
        cancelled.Planned.Should().Be(60m);
        cancelled.Remaining.Should().Be(0m);
    }

    [Fact]
    public void Closed_month_contribution_is_its_fact_and_an_unknown_fact_makes_the_month_partial_not_zero()
    {
        var scenario = new Scenario { Fund = true, AsOf = D(1, 12) };
        scenario.Reserves.Add(Contribution(D(1, 15), 100m));
        var december = Month(Matrix(scenario, fundFacts: [new MatrixFundFact(Goal.Value, D(12, 15), 100m)]), 12);
        december.Closed.Should().BeTrue();
        Item(december, Goal.Value).Amounts.Planned.Should().Be(100m);
        Item(december, Goal.Value).Amounts.Remaining.Should().Be(0m);

        var unknown = Matrix(scenario, fundFacts: [new MatrixFundFact(Goal.Value, D(12, 15), null)]);
        var month = Month(unknown, 12);
        Item(month, Goal.Value).Status.Should().Be("RateMissing");
        month.Assigned.Planned.Should().BeNull();
        month.Unallocated.Should().BeNull();
        month.CoverageStatus.Should().Be(PlanCoverageStatus.Partial);
        unknown.Totals.Unallocated.Should().BeNull();
        var expansion = Expansion(scenario, [new MatrixFundFact(Goal.Value, D(12, 15), null)]);
        expansion.Months.Single(m => m.Month == D(12, 1)).Assigned.Should().BeNull();
        expansion.CoverageStatus.Should().Be("Partial");
    }

    // ---- 3. Unknown direction and the baseline ----

    [Fact]
    public void Deleted_planned_transaction_has_an_unknown_direction_not_an_expense()
    {
        var scenario = new Scenario();
        scenario.ExtraEntries.Add(new FinancialPlanEntryView(FinancialPlanEntryKind.PlannedTransaction, DeletedPlan.Value, "Плановая операция", null, [])
        {
            UnavailableReason = "Плановая операция удалена",
        });

        var item = Expansion(scenario).Months.Single(m => m.Month == D(1, 1)).Items.Single(i => i.SourceId == DeletedPlan.Value);
        item.Direction.Should().Be("Unknown");
        item.Status.Should().Be("Unavailable");
        item.Amount.Should().BeNull();
        var month = Month(Matrix(scenario), 1);
        Item(month, DeletedPlan.Value).Direction.Should().Be("Unknown");
        month.CoverageStatus.Should().Be(PlanCoverageStatus.Partial);
    }

    [Fact]
    public void Available_income_plan_without_occurrences_in_the_period_keeps_its_direction_from_the_source()
    {
        var scenario = new Scenario();
        var finished = PlannedTransactionId.New();
        scenario.ExtraEntries.Add(new FinancialPlanEntryView(FinancialPlanEntryKind.PlannedTransaction, finished.Value, "Премия", null, []) { Direction = "Income" });

        Expansion(scenario).Months.Single(m => m.Month == D(1, 1)).Items.Single(i => i.SourceId == finished.Value).Direction.Should().Be("Income");
    }

    [Fact]
    public void Baseline_keeps_the_meaning_of_a_source_deleted_after_the_approval()
    {
        var approved = Expansion(new Scenario());
        var salaryRow = approved.Months.Single(m => m.Month == D(1, 1)).Items.Single(i => i.SourceId == SalaryPlan.Value);
        salaryRow.Direction.Should().Be("Income");
        var baseline = new FinancialPlanBaselineView(1, DateTimeOffset.UnixEpoch, D(12, 25), approved);

        // The salary plan is deleted later: the working plan cannot read its direction, the baseline row stays an income.
        var scenario = new Scenario();
        var plan = Definition(scenario);
        var withDeleted = plan with
        {
            Months = plan.Months.Select(m => m with
            {
                Entries = m.Entries.Select(e => e.SourceId == SalaryPlan.Value
                    ? e with { Direction = null, UnavailableReason = "Плановая операция удалена" }
                    : e).ToList(),
            }).ToList(),
        };
        var matrix = FinancialPlanMatrixBuilder.Build(withDeleted, Project(scenario, withDeleted), baseline, [], null);

        var january = Month(matrix, 1);
        var salary = Item(january, SalaryPlan.Value);
        salary.Direction.Should().Be("Income", "the baseline keeps the original meaning");
        salary.Amounts.Baseline.Should().Be(1000m);
        january.Income.Baseline.Should().Be(1000m);
        january.Assigned.Baseline.Should().Be(500m);
    }

    [Fact]
    public void Revision_approved_before_the_fix_is_read_as_stored_and_not_rewritten()
    {
        // A revision stored before #98: the grocery 200 and the cap 500 both assigned (700), no includedIn.
        const string json = """
            {"asOf":"2026-12-12","currencyId":{"value":"00000000-0000-0000-0000-000000000001"},"ratesAsOfDate":"2026-12-12","rateSource":"",
             "coverageStatus":"Complete","coverageReasons":[],
             "months":[{"month":"2027-01-01","closed":false,"income":1000,"assigned":700,"unallocated":300,"items":[
               {"kind":"Everyday","sourceId":"00000000-0000-0000-0000-0000000000aa","name":"Еда","direction":"Limit","amount":500,"status":"Ok","reason":null}]}]}
            """;
        var stored = JsonSerializer.Deserialize<FinancialPlanExpansionView>(
            json, new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } })!;
        stored.Months[0].Items[0].IncludedIn.Should().BeNull();

        var matrix = Matrix(new Scenario(), new FinancialPlanBaselineView(1, DateTimeOffset.UnixEpoch, D(12, 12), stored));
        var january = Month(matrix, 1);
        january.Assigned.Baseline.Should().Be(700m, "the approved revision is never recalculated");
        january.UnallocatedBaseline.Should().Be(300m);
        january.Assigned.Planned.Should().Be(500m);
        january.Unallocated.Should().Be(500m);
    }
}
