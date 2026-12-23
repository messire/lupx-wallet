using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.Planning.Application;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// Oracles of the numeric examples of #115 (ADR-0025 §1, §2, §6): plan/fact/forecast of the matrix against the current version of
/// the plan, without a baseline. One USD account with 10 000, SpendableIncluded; asOf 2026-12-16 — November is closed, December
/// is the current month, January is a future month.
/// </summary>
public sealed class FinancialPlanMatrixOracleTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly WalletId Main = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly AccountId EurCash = AccountId.New();
    private static readonly OperationTypeId SalaryType = OperationTypeId.New();
    private static readonly OperationTypeId FoodType = OperationTypeId.New();
    private static readonly OperationTypeId TransportType = OperationTypeId.New();
    private static readonly OperationTypeId RentType = OperationTypeId.New();
    private static readonly OperationTypeId TravelType = OperationTypeId.New();
    private static readonly OperationTypeId OtherType = OperationTypeId.New();
    private static readonly FundId Goal = FundId.New();
    private static readonly Guid Schedule = Guid.NewGuid();
    private static readonly Guid PlanId = Guid.NewGuid();

    private static readonly DateOnly Nov = new(2026, 11, 1);
    private static readonly DateOnly Dec = new(2026, 12, 1);
    private static readonly DateOnly Jan = new(2027, 1, 1);
    private static readonly DateOnly AsOf = new(2026, 12, 16);

    private sealed record Pt(PlannedTransactionId Id, string Name, PlanDirection Direction, OperationTypeId Type, int Day)
    {
        public Dictionary<DateOnly, decimal> Amount { get; } = [];
        public Dictionary<DateOnly, decimal> Executed { get; } = [];
        public CurrencyId Currency { get; init; } = Usd;
    }

    private sealed record Limit(Guid Key, string Name, OperationTypeId Type)
    {
        public Dictionary<DateOnly, decimal> Amount { get; } = [];

        /// <summary>The months whose amount is a month override (not the template).</summary>
        public HashSet<DateOnly> Overrides { get; } = [];
    }

    private sealed class Setup
    {
        public DateOnly From { get; init; } = Dec;
        public DateOnly To { get; init; } = new(2026, 12, 31);
        public bool Fund { get; init; }
        public LoanId? FundLoan { get; init; }
        public List<Pt> Pts { get; } = [];
        public List<Limit> Limits { get; } = [];
        public List<PlanLedgerOperationInput> Extra { get; } = [];
        public List<MatrixFundRecord> Records { get; } = [];
        public List<MatrixIntent> Intents { get; } = [];
        public List<MatrixFundMonthFact> Facts { get; } = [];
        public DateOnly AsOf { get; init; } = FinancialPlanMatrixOracleTests.AsOf;

        /// <summary>Planned transactions of the projection that are not in the plan.</summary>
        public List<Pt> Unplanned { get; } = [];

        /// <summary>More entries of the plan by month (null key — every month).</summary>
        public List<(DateOnly? Month, FinancialPlanEntryView Entry)> Entries { get; } = [];

        public List<(DateOnly Month, FinancialPlanEntryView Entry)> Excluded { get; } = [];
        public List<PlanBudgetInput> Budgets { get; } = [];
        public List<PlanBudgetSelectionInput> Selections { get; } = [];

        /// <summary>#143: the expense categories with their coverage (the composition of a category limit of the plan).</summary>
        public List<LupexWallet.Budgeting.Application.ExpenseCategoryMembership> Categories { get; } = [];

        /// <summary>A second (EUR) account of the scope without a rate to USD.</summary>
        public bool EurAccount { get; init; }

        public IEnumerable<DateOnly> Months()
        {
            for (var month = From; month <= To; month = month.AddMonths(1))
            {
                yield return month;
            }
        }
    }

    private static IReadOnlyList<ScopeWallet> Wallets(bool eur = false) =>
        [new(Main, IncludeInTotal: true, IsArchived: false, eur ? [new(Cash, false), new(EurCash, false)] : [new(Cash, false)])];

    private static PlanLedgerOperationInput Operation(
        DateOnly date, decimal amount, PlanLedgerKind kind, OperationTypeId type, PlannedTransactionId? plan = null) =>
        new(OperationId.New(), kind, date, Usd, amount, type,
            [new PlanPostingInput(Cash, Main, Usd, kind == PlanLedgerKind.Income ? amount : -amount)], plan, plan is null ? null : date);

    private static PlanLedgerOperationInput Spent(DateOnly date, decimal amount, OperationTypeId type) =>
        Operation(date, amount, PlanLedgerKind.Expense, type);

    /// <summary>#139: a reserve movement of a fund (plan currency) — the actual of its legacy «Fund» link.</summary>
    private static MatrixFundMonthFact Fact(DateOnly date, decimal amount, Guid? fund = null) =>
        new(fund ?? Goal.Value, new DateOnly(date.Year, date.Month, 1), false, amount, [new MatrixFundFact(fund ?? Goal.Value, date, amount)]);

    private static MatrixFundRecord Record(DateOnly original, decimal planned, decimal executed) => new(
        Goal.Value, Schedule, FundKey(original), original, Usd, planned, executed, planned, executed, false);

    private static string FundKey(DateOnly date) => $"{Schedule}:1:{date:yyyy-MM-dd}";

    private static MatrixIntent Known(DateOnly month, Pt pt, decimal amount) =>
        new(month, FinancialPlanEntryKind.PlannedTransaction, pt.Id.Value, $"{month.AddDays(pt.Day - 1):yyyy-MM-dd}", month.AddDays(pt.Day - 1), amount, "Known", month);

    private static MatrixIntent Marker(DateOnly month, FinancialPlanEntryKind kind, Guid sourceId, DateOnly? capturedAsOf = null) =>
        new(month, kind, sourceId, "*", null, null, "Captured", capturedAsOf ?? month);

    private static Pt Salary(decimal amount, params DateOnly[] months)
    {
        var pt = new Pt(PlannedTransactionId.New(), "Зарплата", PlanDirection.Income, SalaryType, 5);
        foreach (var month in months)
        {
            pt.Amount[month] = amount;
        }

        return pt;
    }

    private static Pt Expense(string name, OperationTypeId type, int day, decimal amount, params DateOnly[] months)
    {
        var pt = new Pt(PlannedTransactionId.New(), name, PlanDirection.Expense, type, day);
        foreach (var month in months)
        {
            pt.Amount[month] = amount;
        }

        return pt;
    }

    private static Limit Cap(string name, OperationTypeId type, params (DateOnly Month, decimal Amount)[] amounts)
    {
        var limit = new Limit(Guid.NewGuid(), name, type);
        foreach (var (month, amount) in amounts)
        {
            limit.Amount[month] = amount;
        }

        return limit;
    }

    private static FinancialPlanDefinitionView Definition(Setup s)
    {
        var months = new List<FinancialPlanMonthView>();
        foreach (var month in s.Months())
        {
            var entries = new List<FinancialPlanEntryView>();
            foreach (var pt in s.Pts.Where(p => p.Amount.ContainsKey(month)))
            {
                entries.Add(new FinancialPlanEntryView(FinancialPlanEntryKind.PlannedTransaction, pt.Id.Value, pt.Name, null, [])
                {
                    Direction = pt.Direction == PlanDirection.Income ? "Income" : "Expense",
                });
            }

            foreach (var limit in s.Limits.Where(l => l.Amount.ContainsKey(month)))
            {
                entries.Add(new FinancialPlanEntryView(FinancialPlanEntryKind.Everyday, limit.Key, limit.Name, limit.Amount[month], [limit.Type.Value])
                {
                    HasOverride = limit.Overrides.Contains(month),
                });
            }

            if (s.Fund)
            {
                entries.Add(new FinancialPlanEntryView(FinancialPlanEntryKind.Fund, Goal.Value, "Отпуск", null, []));
            }

            entries.AddRange(s.Entries.Where(e => e.Month is null || e.Month == month).Select(e => e.Entry));
            months.Add(new FinancialPlanMonthView(month, entries)
            {
                Excluded = s.Excluded.Where(e => e.Month == month).Select(e => e.Entry).ToList(),
            });
        }

        return new FinancialPlanDefinitionView(PlanId, "План", s.From, s.To, Usd, FinancialPlanScopeKind.SpendableIncluded, "Open", 1, months);
    }

    private static FinancialPlanResult Project(Setup s, FinancialPlanDefinitionView plan)
    {
        var occurrences = new List<PlanOccurrenceInput>();
        var ledger = new List<PlanLedgerOperationInput>(s.Extra);
        foreach (var pt in s.Pts.Concat(s.Unplanned))
        {
            foreach (var (month, amount) in pt.Amount)
            {
                var date = month.AddDays(pt.Day - 1);
                var executed = pt.Executed.GetValueOrDefault(month);
                var executions = new List<PlanExecutionInput>();
                if (executed > 0m)
                {
                    var operation = Operation(
                        date, executed, pt.Direction == PlanDirection.Income ? PlanLedgerKind.Income : PlanLedgerKind.Expense, pt.Type, pt.Id);
                    ledger.Add(operation);
                    executions.Add(new PlanExecutionInput(operation.OperationId, date, executed, true));
                }

                var status = executed == 0m ? PlanItemStatus.Expected : executed < amount ? PlanItemStatus.PartiallyExecuted : PlanItemStatus.Executed;
                occurrences.Add(new PlanOccurrenceInput(
                    pt.Id, date, date, pt.Type, pt.Direction, pt.Currency, Main, false, status,
                    amount, executed, Math.Max(0m, amount - executed), 0m, Math.Max(0m, executed - amount), executions));
            }
        }

        var funds = s.Fund
            ? new List<PlanFundInput> { new(Goal, "Отпуск", Usd, 100000m, 100000m, s.FundLoan, DateTimeOffset.UnixEpoch) }
            : [];
        const decimal balance = 10000m;
        var closings = FinancialPlanCalculator.RequiredClosingDates(s.From, s.To, s.AsOf).ToDictionary(d => new PlanAccountDate(Cash, d), _ => balance);
        var accounts = new List<PlanAccountInput> { new(Cash, Main, Usd, balance, 0m, new DateOnly(2020, 1, 1)) };
        if (s.EurAccount)
        {
            accounts.Add(new PlanAccountInput(EurCash, Main, Eur, 0m, 0m, new DateOnly(2020, 1, 1)));
            foreach (var date in FinancialPlanCalculator.RequiredClosingDates(s.From, s.To, s.AsOf))
            {
                closings[new PlanAccountDate(EurCash, date)] = 0m;
            }
        }

        var input = new FinancialPlanInput(
            s.AsOf, s.From, s.To, ReportingScopePolicy.Resolve(PlanScopeKind.SpendableIncluded, Wallets(s.EurAccount)),
            accounts, closings,
            occurrences, [], ledger, [], Budgets: s.Budgets, Funds: funds, BudgetSelections: s.Selections)
        {
            AssignmentPlans = [GetFinancialPlanQueryHandler.WithCategoryCoverage(GetFinancialPlanQueryHandler.ToAssignmentPlan(plan), s.Categories)],
        };
        return FinancialPlanCalculator.Calculate(input, new PlanRateTable.Builder(Usd, s.AsOf).Build());
    }

    private static FinancialPlanMatrix Matrix(Setup s)
    {
        var plan = Definition(s);
        return FinancialPlanMatrixBuilder.Build(plan, Project(s, plan), new MatrixInputs(s.Intents, s.Records, s.Facts, [], null));
    }

    private static MatrixMonth Month(FinancialPlanMatrix matrix, DateOnly month) => matrix.Months.Single(m => m.Month == month);

    private static MatrixItem Item(MatrixMonth month, Guid sourceId) => month.Items.Single(i => i.SourceId == sourceId);

    // ---- План $1 000, факт $1 100 → +$100; план текущего месяца $1 200 → −$100 / осталось $100, без baseline ----

    [Fact]
    public void Expense_1000_with_fact_1100_is_an_overrun_of_100_and_a_plan_of_1200_turns_it_into_minus_100()
    {
        var food = Cap("Еда", FoodType, (Dec, 1000m));
        var setup = new Setup { Limits = { food }, Extra = { Spent(new DateOnly(2026, 12, 10), 1100m, FoodType) } };
        var amounts = Item(Month(Matrix(setup), Dec), food.Key).Amounts;
        amounts.Planned.Should().Be(1000m);
        amounts.Actual.Should().Be(1100m);
        amounts.Deviation.Should().Be(100m);
        amounts.Remaining.Should().Be(-100m);

        food.Amount[Dec] = 1200m;
        var raised = Item(Month(Matrix(setup), Dec), food.Key).Amounts;
        raised.Planned.Should().Be(1200m, "the current version of the plan, no baseline");
        raised.Deviation.Should().Be(-100m);
        raised.Remaining.Should().Be(100m);
    }

    [Fact]
    public void Income_1000_with_fact_1100_is_above_the_plan_and_below_it_after_a_plan_of_1200()
    {
        var salary = Salary(1000m, Dec);
        salary.Executed[Dec] = 1100m;
        var setup = new Setup { Pts = { salary } };
        var month = Month(Matrix(setup), Dec);
        Item(month, salary.Id.Value).Amounts.Planned.Should().Be(1000m, "the nominal of the schedule, not the fact");
        month.Income.Actual.Should().Be(1100m);
        month.Income.Deviation.Should().Be(100m, "for an income +100 is above the plan");

        salary.Amount[Dec] = 1200m;
        var raised = Month(Matrix(setup), Dec);
        raised.Income.Planned.Should().Be(1200m);
        raised.Income.Deviation.Should().Be(-100m);
        raised.Income.Remaining.Should().Be(100m);
    }

    // ---- План $1 000, факт на сегодня $400, ожидается $700 → remaining 600, deviation −600, forecast 1 100, +100 ----

    [Fact]
    public void Plan_1000_fact_400_and_700_expected_leave_600_remaining_and_a_forecast_of_1100_and_no_fact_in_a_future_month()
    {
        var food = Cap("Еда", FoodType, (Dec, 1000m), (Jan, 1000m));
        var groceries = Expense("Закупка", FoodType, 20, 700m, Dec, Jan);
        var setup = new Setup
        {
            To = new DateOnly(2027, 1, 31),
            Limits = { food },
            Pts = { groceries },
            Extra = { Spent(new DateOnly(2026, 12, 5), 400m, FoodType) },
        };
        var matrix = Matrix(setup);

        var december = Item(Month(matrix, Dec), food.Key).Amounts;
        december.Planned.Should().Be(1000m);
        december.Actual.Should().Be(400m);
        december.Remaining.Should().Be(600m);
        december.Deviation.Should().Be(-600m, "a partial fact of the current month, not a saving");
        december.Forecast.Should().Be(1100m);
        december.ForecastDeviation.Should().Be(100m);

        var january = Month(matrix, Jan);
        january.Timeframe.Should().Be(PlanTimeframe.Future);
        var future = Item(january, food.Key).Amounts;
        future.Actual.Should().BeNull();
        future.Deviation.Should().BeNull();
        future.Unavailable.Actual.Should().Be(MatrixReason.FutureMonth);
        future.Forecast.Should().Be(1000m, "max(limit 1 000, 700 still planned inside it)");
        january.Expense.Actual.Should().BeNull();
        january.Expense.Forecast.Should().NotBeNull();
    }

    // ---- Доход $5 000, назначения $2 850 → $2 150; разовое $800 и рост лимита на $100 → $1 250 ----

    [Fact]
    public void Income_5000_and_assignments_2850_leave_2150_and_a_one_off_800_with_a_limit_raised_by_100_leave_1250()
    {
        var salary = Salary(5000m, Dec, Jan);
        var food = Cap("Еда", FoodType, (Dec, 1000m), (Jan, 1100m));
        var transport = Cap("Транспорт", TransportType, (Dec, 850m), (Jan, 850m));
        var rent = Expense("Аренда", RentType, 10, 1000m, Dec, Jan);
        var trip = Expense("Поездка", TravelType, 15, 800m, Jan);
        var setup = new Setup { To = new DateOnly(2027, 1, 31), Pts = { salary, rent, trip }, Limits = { food, transport } };
        var matrix = Matrix(setup);

        var december = Month(matrix, Dec);
        december.Income.Planned.Should().Be(5000m);
        december.EffectiveAssigned.Should().Be(2850m);
        december.Unallocated.Should().Be(2150m);
        december.Closing.Free.Should().NotBe(2150m, "«Нераспределено» is not the free balance");

        var january = Month(matrix, Jan);
        january.EffectiveAssigned.Should().Be(3750m);
        january.Unallocated.Should().Be(1250m);
        Item(january, rent.Id.Value).Amounts.Planned.Should().Be(1000m, "the rest is unchanged");
        Item(january, transport.Key).Amounts.Planned.Should().Be(850m);
        january.Opening.Cash.Should().Be(december.Closing.Cash, "the carry-over of the shared projection");
    }

    // ---- Лимит $500 и платежи внутри него ----

    [Fact]
    public void Expense_200_inside_a_limit_500_assigns_500_and_its_fact_is_200_once()
    {
        var food = Cap("Еда", FoodType, (Dec, 500m));
        var groceries = Expense("Закупка", FoodType, 10, 200m, Dec);
        groceries.Executed[Dec] = 200m;
        var month = Month(Matrix(new Setup { Limits = { food }, Pts = { groceries } }), Dec);

        month.EffectiveAssigned.Should().Be(500m);
        month.Expense.Planned.Should().Be(500m);
        month.Expense.Actual.Should().Be(200m, "not 400");
        Item(month, food.Key).Amounts.Actual.Should().Be(200m);
    }

    [Fact]
    public void Payment_700_inside_a_limit_500_assigns_700_keeps_the_plan_500_and_deviates_by_200()
    {
        var salary = Salary(1000m, Dec);
        var food = Cap("Еда", FoodType, (Dec, 500m));
        var payment = Expense("Платёж", FoodType, 12, 700m, Dec);
        var setup = new Setup { Pts = { salary, payment }, Limits = { food } };

        var month = Month(Matrix(setup), Dec);
        var limit = Item(month, food.Key);
        limit.Amounts.Planned.Should().Be(500m, "the limit of the user stays planned");
        limit.EffectiveAssigned.Should().Be(700m);
        limit.Amounts.ForecastDeviation.Should().Be(200m);
        Item(month, payment.Id.Value).IncludedIn.Should().Be(new FinancialPlanItemRef(FinancialPlanEntryKind.Everyday, food.Key));
        month.Expense.Planned.Should().Be(500m);
        month.Expense.Forecast.Should().Be(700m);
        month.Expense.ForecastDeviation.Should().Be(200m);
        month.EffectiveAssigned.Should().Be(700m);
        month.Unallocated.Should().Be(300m);

        payment.Executed[Dec] = 700m;
        var executed = Item(Month(Matrix(setup), Dec), food.Key).Amounts;
        executed.Actual.Should().Be(700m);
        executed.Deviation.Should().Be(200m, "not 0");
    }

    // ---- План $500, факт $450, вне плана $100 → $550, +$50 ----

    [Fact]
    public void Plan_500_fact_450_and_100_off_plan_make_550_and_plus_50_reconciled_with_the_projection()
    {
        var food = Cap("Еда", FoodType, (Dec, 500m));
        var setup = new Setup
        {
            Limits = { food },
            Extra =
            {
                Spent(new DateOnly(2026, 12, 3), 450m, FoodType),
                Spent(new DateOnly(2026, 12, 4), 100m, OtherType),
                Operation(new DateOnly(2026, 12, 6), 300m, PlanLedgerKind.Income, OtherType),
            },
        };
        var month = Month(Matrix(setup), Dec);

        Item(month, food.Key).Amounts.Actual.Should().Be(450m);
        month.OffPlan.Expense.Amounts.Planned.Should().Be(0m);
        month.OffPlan.Expense.Amounts.Actual.Should().Be(100m);
        month.OffPlan.Expense.Details.Should().ContainSingle(d => d.OperationId != null && d.Amount == 100m);
        month.Expense.Actual.Should().Be(550m);
        month.Expense.Deviation.Should().Be(50m);
        month.OffPlan.Income.Amounts.Actual.Should().Be(300m, "an income outside the plan is not a planned resource");
        month.Income.Planned.Should().Be(0m);
        month.Unallocated.Should().Be(-500m);
        month.Expense.Actual.Should().Be(month.FactExpense);
        month.Income.Actual.Should().Be(month.FactIncome);
        month.Reconciliation.Status.Should().Be(PlanCoverageStatus.Complete);
    }

    // ---- #139: устаревшая ссылка «Фонд» — без собственного графика ----

    [Fact]
    public void Legacy_fund_link_has_no_planned_amount_of_its_own_and_its_actual_is_the_reserve_movements()
    {
        var empty = Item(Month(Matrix(new Setup { Fund = true }), Dec), Goal.Value);
        empty.Group.Should().Be(MatrixGroup.Goals);
        empty.Amounts.Planned.Should().BeNull("a fund has no contribution schedule any more");
        empty.Amounts.Unavailable.Planned.Should().Be(MatrixReason.NoPlannedAmount);
        empty.Amounts.Actual.Should().Be(0m);
        empty.Amounts.Forecast.Should().Be(0m, "nothing is forecast from an old schedule");

        var reserved = Item(Month(Matrix(new Setup { Fund = true, Facts = { Fact(new DateOnly(2026, 12, 10), 40m) } }), Dec), Goal.Value);
        reserved.Amounts.Actual.Should().Be(40m);
        reserved.Amounts.Forecast.Should().Be(40m);
    }

    [Fact]
    public void Partial_legacy_contribution_keeps_its_planned_100_and_fact_40_and_its_remainder_60_is_not_forecast()
    {
        var partial = new Setup
        {
            Fund = true,
            Records = { Record(new DateOnly(2026, 12, 15), 100m, 40m) },
            Facts = { Fact(new DateOnly(2026, 12, 15), 40m) },
        };
        var amounts = Item(Month(Matrix(partial), Dec), Goal.Value).Amounts;
        amounts.Planned.Should().Be(100m, "the planned amount of the executed record is history");
        amounts.Actual.Should().Be(40m, "the fact is counted once");
        amounts.Deviation.Should().Be(-60m);
        amounts.Forecast.Should().Be(40m, "the unexecuted remainder of a partial contribution is not planned any more");
    }

    [Fact]
    public void Missed_fixed_contribution_of_a_closed_month_is_100_0_minus_100_although_funds_no_longer_forecasts_it()
    {
        var setup = new Setup
        {
            From = Nov,
            Fund = true,
            Intents =
            {
                new MatrixIntent(Nov, FinancialPlanEntryKind.Fund, Goal.Value, FundKey(new DateOnly(2026, 11, 15)), new DateOnly(2026, 11, 15), 100m, "Known", new DateOnly(2026, 11, 1)),
                Marker(Nov, FinancialPlanEntryKind.Fund, Goal.Value),
            },
        };
        var november = Month(Matrix(setup), Nov);
        november.Closed.Should().BeTrue();
        var amounts = Item(november, Goal.Value).Amounts;
        amounts.Planned.Should().Be(100m);
        amounts.Actual.Should().Be(0m);
        amounts.Deviation.Should().Be(-100m);
        november.Reserve.Deviation.Should().Be(-100m);
    }

    [Fact]
    public void Surplus_without_an_amount_has_no_planned_deviation_and_an_unrecoverable_amount_is_unknown_not_zero()
    {
        var surplus = new Setup
        {
            Fund = true,
            Records = { new MatrixFundRecord(Goal.Value, Schedule, FundKey(new DateOnly(2026, 12, 10)), new DateOnly(2026, 12, 10), Usd, null, 30m, null, 30m, false) },
            Facts = { Fact(new DateOnly(2026, 12, 10), 30m) },
        };
        var amounts = Item(Month(Matrix(surplus), Dec), Goal.Value).Amounts;
        amounts.Planned.Should().BeNull();
        amounts.Unavailable.Planned.Should().Be(MatrixReason.NoPlannedAmount);
        amounts.Actual.Should().Be(30m);
        amounts.Deviation.Should().BeNull();
        amounts.ForecastDeviation.Should().BeNull();

        var unknown = new Setup
        {
            From = Nov,
            Fund = true,
            Intents =
            {
                new MatrixIntent(Nov, FinancialPlanEntryKind.Fund, Goal.Value, FundKey(new DateOnly(2026, 11, 15)), new DateOnly(2026, 11, 15), null, "Unknown", AsOf),
                Marker(Nov, FinancialPlanEntryKind.Fund, Goal.Value, AsOf),
            },
        };
        var november = Month(Matrix(unknown), Nov);
        Item(november, Goal.Value).Amounts.Planned.Should().BeNull("the historical amount cannot be restored — not 0 and not the fact");
        november.CoverageStatus.Should().Be(PlanCoverageStatus.Partial);
        november.CoverageReasons.Should().Contain(r => r.Contains("взнос до начала фиксации"));
    }

    // ---- Три месяца: закрытый, текущий, будущий ----

    [Fact]
    public void Closed_current_and_future_months_total_the_full_plan_the_fact_to_as_of_and_the_closed_deviation_only()
    {
        var salary = Salary(1000m, Nov, Dec, Jan);
        salary.Executed[Nov] = 1000m;
        salary.Executed[Dec] = 1000m;
        var food = Cap("Еда", FoodType, (Nov, 500m), (Dec, 600m), (Jan, 700m));
        var setup = new Setup
        {
            From = Nov,
            To = new DateOnly(2027, 1, 31),
            Pts = { salary },
            Limits = { food },
            Extra = { Spent(new DateOnly(2026, 11, 10), 450m, FoodType), Spent(new DateOnly(2026, 12, 10), 200m, FoodType) },
            Intents = { Known(Nov, salary, 1000m), Marker(Nov, FinancialPlanEntryKind.PlannedTransaction, salary.Id.Value) },
        };
        var matrix = Matrix(setup);

        Month(matrix, Nov).Timeframe.Should().Be(PlanTimeframe.Past);
        Month(matrix, Dec).Timeframe.Should().Be(PlanTimeframe.Current);
        Month(matrix, Jan).Timeframe.Should().Be(PlanTimeframe.Future);
        matrix.Totals.Income.Planned.Should().Be(3000m);
        matrix.Totals.Expense.Planned.Should().Be(1800m);
        matrix.Totals.Expense.Actual.Should().Be(650m, "the fact only up to asOf");
        matrix.Totals.Expense.Forecast.Should().Be(1750m, "450 + max(600, 200) + 700");
        matrix.Totals.Expense.ForecastDeviation.Should().Be(-50m);
        matrix.Totals.Expense.Remaining.Should().BeNull();
        matrix.Totals.Expense.Unavailable.Remaining.Should().Be(MatrixReason.Period);
        matrix.Totals.ClosedMonths.Count.Should().Be(1);
        matrix.Totals.ClosedMonths.Status.Should().Be("Complete");
        matrix.Totals.ClosedMonths.Expense.Should().Be(-50m, "only November, not the current or the future month");
        matrix.Totals.ClosedMonths.Income.Should().Be(0m);
        matrix.Totals.CurrentMonth.Should().Be(new MatrixCurrentMonth(Dec, AsOf));
        Month(matrix, Dec).Expense.Deviation.Should().Be(-400m, "a partial deviation of the current month against its full plan");
        Month(matrix, Jan).Income.Actual.Should().BeNull();

        setup.Intents.Clear();
        var incomplete = Matrix(setup);
        incomplete.Totals.ClosedMonths.Status.Should().Be("Partial");
        incomplete.Totals.ClosedMonths.Income.Should().BeNull("no false zero when a closed month is incomplete");
        Item(Month(incomplete, Nov), salary.Id.Value).Amounts.Unavailable.Planned.Should().Be(MatrixReason.IntentUnknown);
    }

    // ---- Фиксация намерения (ADR-0024 §5): чистая часть ----

    [Fact]
    public void Capture_takes_the_nominal_of_the_open_months_only_and_keys_occurrences_by_their_dates()
    {
        var salary = Salary(1000m, Nov, Dec, Jan);
        salary.Executed[Dec] = 1100m;
        var setup = new Setup
        {
            From = Nov,
            To = new DateOnly(2027, 1, 31),
            Pts = { salary },
            Fund = true,
        };
        var plan = Definition(setup);

        var capture = FinancialPlanExpansionService.Capture(plan, Project(setup, plan));

        capture.AsOf.Should().Be(AsOf);
        capture.Sources.Should().NotContain(c => c.Month == Nov, "a closed month is never captured again");
        var december = capture.Sources.Single(c => c.Month == Dec && c.Kind == FinancialPlanEntryKind.PlannedTransaction);
        december.Occurrences.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new FinancialPlanCapturedOccurrence("2026-12-05", new DateOnly(2026, 12, 5), 1000m, Usd), "the nominal, not the fact 1 100");
        var fund = capture.Sources.Single(c => c.Month == Jan && c.Kind == FinancialPlanEntryKind.Fund);
        fund.NotApplicable.Should().BeTrue("#139: a legacy «Fund» link has no planned amount of its own");
        fund.Occurrences.Should().BeEmpty();
    }

    // ==== Ревью S3/S4 (#115): регрессии C1–C3, R1–R4, R6 и оракулы AC (a)–(g) ====

    private static FinancialPlanEntryView FundEntry(Guid id, string name, string? unavailable = null) =>
        new(FinancialPlanEntryKind.Fund, id, name, null, []) { UnavailableReason = unavailable };

    private static MatrixFundRecord SurplusRecord(Guid fund, DateOnly date, decimal executed) =>
        new(fund, Schedule, FundKey(date), date, Usd, null, executed, null, executed, false);

    [Fact]
    public void C1_surplus_only_goals_of_a_closed_month_have_no_planned_deviation_not_a_false_zero()
    {
        var setup = new Setup
        {
            From = Nov,
            Fund = true,
            Records = { SurplusRecord(Goal.Value, new DateOnly(2026, 11, 10), 30m) },
            Facts = { Fact(new DateOnly(2026, 11, 10), 30m) },
            Intents = { new MatrixIntent(Nov, FinancialPlanEntryKind.Fund, Goal.Value, "*", null, null, "NotApplicable", Nov) },
        };
        var matrix = Matrix(setup);
        var november = Month(matrix, Nov);

        november.Reserve.Planned.Should().BeNull();
        november.Reserve.Unavailable.Planned.Should().Be(MatrixReason.NoPlannedAmount);
        november.Reserve.Deviation.Should().BeNull();
        november.Reserve.ForecastDeviation.Should().BeNull();
        november.Reserve.Actual.Should().Be(30m);
        november.Reserve.WithoutPlan!.Actual.Amount.Should().Be(30m);
        matrix.Totals.ClosedMonths.Reserve.Should().BeNull("no plan to deviate from — not 0");
        matrix.Totals.ClosedMonths.Unavailable.Reserve.Should().Be(MatrixReason.NoPlannedAmount);
        matrix.Totals.ClosedMonths.Expense.Should().Be(0m);
    }

    [Fact]
    public void C1_mixed_goals_deviate_over_the_comparable_rows_and_show_the_fact_without_a_plan_apart()
    {
        // Legacy Fixed 100 executed 40 (#139: the rest 60 is not planned any more) + a Surplus fund executed 30.
        var surplus = Guid.NewGuid();
        var setup = new Setup
        {
            Fund = true,
            Records = { Record(new DateOnly(2026, 12, 15), 100m, 40m), SurplusRecord(surplus, new DateOnly(2026, 12, 10), 30m) },
            Facts = { Fact(new DateOnly(2026, 12, 15), 40m), Fact(new DateOnly(2026, 12, 10), 30m, surplus) },
            Entries = { (null, FundEntry(surplus, "Подушка")) },
        };
        var december = Month(Matrix(setup), Dec);
        var goals = december.Groups.Single(g => g.Group == MatrixGroup.Goals).Amounts;

        goals.Planned.Should().Be(100m);
        goals.Actual.Should().Be(70m);
        goals.WithoutPlan!.Actual.Amount.Should().Be(30m);
        goals.Deviation.Should().Be(-60m, "(70 − 30) − 100");
        goals.Forecast.Should().Be(70m, "#139: no remainder of the partial contribution is forecast");
        goals.WithoutPlan.Forecast.Amount.Should().Be(30m);
        goals.ForecastDeviation.Should().Be(-60m, "(70 − 30) − 100");
        december.Reserve.Deviation.Should().Be(-60m);
    }

    [Fact]
    public void C1_cancelled_loan_with_a_payment_makes_the_expense_deviation_partial_and_without_a_fact_adds_nothing()
    {
        var loan = LoanId.New();
        var cancelled = new FinancialPlanEntryView(FinancialPlanEntryKind.Loan, loan.Value, "Кредит", null, []) { UnavailableReason = "Кредит отменён" };
        var setup = new Setup
        {
            To = new DateOnly(2027, 1, 31),
            Entries = { (null, cancelled) },
            Extra =
            {
                new PlanLedgerOperationInput(
                    OperationId.New(), PlanLedgerKind.Expense, new DateOnly(2026, 12, 3), Usd, 1000m, RentType,
                    [new PlanPostingInput(Cash, Main, Usd, -1000m)], LoanId: loan),
            },
        };
        var matrix = Matrix(setup);

        var december = Month(matrix, Dec);
        var item = Item(december, loan.Value).Amounts;
        item.Planned.Should().BeNull();
        item.Unavailable.Planned.Should().Be(MatrixReason.SourceUnavailable);
        item.Actual.Should().Be(1000m);
        december.Expense.Actual.Should().Be(1000m);
        december.Expense.Planned.Should().BeNull();
        december.Expense.Deviation.Should().BeNull("a fact of 1 000 against an unknown plan is not «in the plan of 0»");
        december.Expense.Unavailable.Deviation.Should().Be(MatrixReason.Partial);
        december.Expense.Remaining.Should().BeNull();

        var january = Month(matrix, Jan);
        january.Expense.Planned.Should().Be(0m, "no fact and no forecast of the cancelled loan — nothing to add");
        january.Expense.Unavailable.Planned.Should().BeNull();
        january.Expense.ForecastDeviation.Should().Be(0m);
    }

    [Fact]
    public void C2_unknown_direction_with_a_fact_makes_the_closed_month_partial_and_is_a_group_of_its_own()
    {
        // (g) November closed: «Еда» 500 / 500; a deleted planned transaction of an unknown direction, intent 300, fact 300.
        var deleted = PlannedTransactionId.New();
        var food = Cap("Еда", FoodType, (Nov, 500m), (Dec, 500m));
        var setup = new Setup
        {
            From = Nov,
            Limits = { food },
            Extra = { Operation(new DateOnly(2026, 11, 7), 300m, PlanLedgerKind.Expense, RentType, deleted), Spent(new DateOnly(2026, 11, 8), 500m, FoodType) },
            Entries = { (Nov, new FinancialPlanEntryView(FinancialPlanEntryKind.PlannedTransaction, deleted.Value, "Удалённая", null, []) { UnavailableReason = "Плановая операция удалена" }) },
            Intents =
            {
                new MatrixIntent(Nov, FinancialPlanEntryKind.PlannedTransaction, deleted.Value, "2026-11-07", new DateOnly(2026, 11, 7), 300m, "Known", Nov),
                Marker(Nov, FinancialPlanEntryKind.PlannedTransaction, deleted.Value),
            },
        };
        var matrix = Matrix(setup);
        var november = Month(matrix, Nov);

        november.Expense.Actual.Should().Be(800m, "the fact counts by the kind of the operation");
        november.Expense.Planned.Should().BeNull();
        november.Expense.Deviation.Should().BeNull("not a false overrun of +300");
        november.Expense.Unavailable.Deviation.Should().Be(MatrixReason.Partial);
        november.CoverageReasons.Should().Contain("«Удалённая»: направление неизвестно");
        var unknown = november.Groups.Single(g => g.Group == MatrixGroup.Unknown).Amounts;
        unknown.Planned.Should().Be(300m);
        unknown.Actual.Should().Be(300m);
        matrix.Totals.Groups.Should().Contain(g => g.Group == MatrixGroup.Unknown);
        Month(matrix, Dec).Groups.Should().NotContain(g => g.Group == MatrixGroup.Unknown, "no such row in December");

        matrix.Totals.ClosedMonths.Status.Should().Be("Partial");
        matrix.Totals.ClosedMonths.Expense.Should().BeNull();
        matrix.Totals.ClosedMonths.Reasons.Should().ContainSingle(r => r.Contains("2026-11"));
    }

    [Fact]
    public void C2_closed_month_with_only_the_balance_coverage_reason_stays_complete()
    {
        var food = Cap("Еда", FoodType, (Nov, 500m), (Dec, 500m));
        var setup = new Setup { From = Nov, Limits = { food }, Fund = true, Extra = { Spent(new DateOnly(2026, 11, 8), 450m, FoodType) },
            Intents = { new MatrixIntent(Nov, FinancialPlanEntryKind.Fund, Goal.Value, FundKey(new DateOnly(2026, 11, 15)), new DateOnly(2026, 11, 15), 100m, "Known", Nov), Marker(Nov, FinancialPlanEntryKind.Fund, Goal.Value) } };
        var matrix = Matrix(setup);
        var november = Month(matrix, Nov);

        // #142: «История резервов не хранится» is a regular limit — not a reason of the month, told at the closing free itself.
        november.CoverageStatus.Should().Be(PlanCoverageStatus.Complete);
        november.CoverageReasons.Should().BeEmpty();
        november.ClosingFreeCoverage.Status.Should().Be(PlanCoverageStatus.Unavailable);
        november.ClosingFreeCoverage.Details.Should().ContainSingle().Which.Kind.Should().Be(PlanReasonKind.Limitation);
        matrix.CoverageStatus.Should().Be(PlanCoverageStatus.Complete);
        november.PlanFactIncomplete.Should().BeFalse();
        matrix.Totals.ClosedMonths.Status.Should().Be("Complete");
        matrix.Totals.ClosedMonths.Expense.Should().Be(-50m);
        matrix.Totals.ClosedMonths.Reserve.Should().Be(-100m);
    }

    [Fact]
    public void C3_category_limit_without_an_amount_owns_no_expected_payment_and_the_forecast_matches_the_projection()
    {
        // #143: a link made before it whose template was never set — «без суммы», whatever the budgets of the month hold.
        var category = ExpenseCategoryId.New();
        var budget = new PlanBudgetInput(BudgetId.New(), Dec, Usd, [new PlanBudgetCategoryInput(category, "Авто", 300m, 0m, [TransportType])], 0m, 0);
        var setup = new Setup
        {
            Unplanned = { Expense("Страховка", TransportType, 20, 400m, Dec) },
            Entries = { (null, new FinancialPlanEntryView(FinancialPlanEntryKind.BudgetCategory, category.Value, "Авто", null, [])) },
            Budgets = { budget },
            Categories = { new(category, "Авто", true, [TransportType]) },
        };
        var plan = Definition(setup);
        var result = Project(setup, plan);
        var matrix = FinancialPlanMatrixBuilder.Build(plan, result, new MatrixInputs([], [], [], [], null));
        var december = Month(matrix, Dec);

        var item = Item(december, category.Value);
        item.Status.Should().Be("Ok");
        item.Reason.Should().BeNull();
        item.Amounts.Planned.Should().BeNull();
        item.Amounts.Unavailable.Planned.Should().Be(MatrixReason.NoPlannedAmount);
        december.OffPlan.Expense.Amounts.Forecast.Should().Be(400m);
        december.OffPlan.Expense.Details.Should().ContainSingle(d => d.Type == "Forecast" && d.Amount == 400m);
        december.Expense.Forecast.Should().Be(400m);
        december.Expense.Forecast.Should().Be(result.Months.Single(m => m.From <= Dec && m.To >= Dec).Totals.Forecast.ExpectedExpense);
        matrix.CoverageReasons.Should().NotContain(r => r.Contains("лимит", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void C3_category_limit_with_an_amount_replaces_the_budget_of_its_category_and_the_forecast_matches_the_projection()
    {
        // #143 п. 4: the plan limits «Авто» with 500, a budget of the month with 300; a planned payment of 400 is inside the limit.
        var category = ExpenseCategoryId.New();
        var budget = new PlanBudgetInput(BudgetId.New(), Dec, Usd, [new PlanBudgetCategoryInput(category, "Авто", 300m, 0m, [TransportType])], 0m, 0);
        var setup = new Setup
        {
            Unplanned = { Expense("Страховка", TransportType, 20, 400m, Dec) },
            Entries = { (null, new FinancialPlanEntryView(FinancialPlanEntryKind.BudgetCategory, category.Value, "Авто", 500m, [])) },
            Budgets = { budget },
            Categories = { new(category, "Авто", true, [TransportType]) },
        };
        var plan = Definition(setup);
        var result = Project(setup, plan);
        var december = Month(FinancialPlanMatrixBuilder.Build(plan, result, new MatrixInputs([], [], [], [], null)), Dec);

        var item = Item(december, category.Value);
        item.Amounts.Planned.Should().Be(500m);
        item.Amounts.Forecast.Should().Be(500m, "max(limit, fact + the payment of 400 inside it) — the budget's 300 is not added");
        december.OffPlan.Expense.Amounts.Forecast.Should().Be(0m);
        december.Expense.Forecast.Should().Be(500m);
        december.Expense.Forecast.Should().Be(result.Months.Single(m => m.From <= Dec && m.To >= Dec).Totals.Forecast.ExpectedExpense);
        result.Budgets.Single(b => b.Month == "2026-12").Budgets.Single().Categories.Single().Limit.Should().Be(300m);
    }

    [Fact]
    public void R4_estimate_of_an_unlinked_category_is_off_plan_exactly_and_the_forecast_matches_the_projection()
    {
        var food = Cap("Еда", FoodType, (Dec, 800m));
        var category = ExpenseCategoryId.New();
        var transport = new PlanBudgetInput(BudgetId.New(), Dec, Usd, [new PlanBudgetCategoryInput(category, "Транспорт", 300m, 0m, [TransportType])], 0m, 0);
        var setup = new Setup { Limits = { food }, Budgets = { transport } };
        var plan = Definition(setup);
        var result = Project(setup, plan);
        var december = Month(FinancialPlanMatrixBuilder.Build(plan, result, new MatrixInputs([], [], [], [], null)), Dec);

        Item(december, food.Key).Amounts.Forecast.Should().Be(800m);
        december.OffPlan.Expense.Amounts.Forecast.Should().Be(300m);
        december.Expense.Forecast.Should().Be(1100m);
        december.Expense.Forecast.Should().Be(result.Months.Single(m => m.From <= Dec && m.To >= Dec).Totals.Forecast.ExpectedExpense);
    }

    [Fact]
    public void R4_everyday_limit_in_conflict_has_no_counted_forecast_and_the_unlinked_estimate_is_kept()
    {
        // P6 of the review: «Еда» 800 (Food) overlaps the unlinked category «Продукты» 500 (Food) — the everyday limit is in Conflict.
        var food = Cap("Еда", FoodType, (Dec, 800m));
        var category = ExpenseCategoryId.New();
        var groceries = new PlanBudgetInput(BudgetId.New(), Dec, Usd, [new PlanBudgetCategoryInput(category, "Продукты", 500m, 0m, [FoodType])], 0m, 0);
        var december = Month(Matrix(new Setup { Limits = { food }, Budgets = { groceries } }), Dec);

        var row = Item(december, food.Key);
        row.Status.Should().Be("Conflict");
        row.Amounts.Forecast.Should().BeNull();
        row.Amounts.Unavailable.Forecast.Should().Be(MatrixReason.Conflict);
        row.Amounts.ForecastDeviation.Should().BeNull();
        december.OffPlan.Expense.Amounts.Forecast.Should().Be(500m, "the estimate of «Продукты» is not lost");
        december.Expense.Forecast.Should().BeNull();
        december.Expense.Unavailable.Forecast.Should().Be(MatrixReason.Partial);
    }

    private static IReadOnlyList<MatrixIntent> ToMatrix(IEnumerable<LupexWallet.Planning.Domain.FinancialPlanIntent> rows) => rows.Select(r => new MatrixIntent(
        r.Month, (FinancialPlanEntryKind)(int)r.Kind, r.SourceId, r.OccurrenceKey, r.OccurrenceDate, r.Amount, r.State.ToString(), r.CapturedAsOf)).ToList();

    private static List<LupexWallet.Planning.Domain.FinancialPlanIntent> Capture(
        List<LupexWallet.Planning.Domain.FinancialPlanIntent> rows, IReadOnlyList<LupexWallet.Planning.Domain.FinancialPlanMonth> months,
        DateOnly asOf, bool isExplicit, params FinancialPlanCapturedSource[] sources)
    {
        var changes = LupexWallet.Planning.Application.FinancialPlanIntentRules.Apply(
            new FinancialPlanId(PlanId), months, rows, new FinancialPlanIntentCapture(asOf, sources),
            isExplicit ? new HashSet<Guid> { Goal.Value } : new HashSet<Guid>(), asOf, DateTimeOffset.UnixEpoch);
        return rows.Except(changes.Removed).Concat(changes.Added.Where(a => !rows.Contains(a))).Distinct().ToList();
    }

    private static FinancialPlanCapturedSource FundSource(DateOnly month, params (int Day, decimal? Amount)[] dates) => new(
        month, FinancialPlanEntryKind.Fund, Goal.Value, false,
        dates.Select(d => new FinancialPlanCapturedOccurrence(FundKey(month.AddDays(d.Day - 1)), month.AddDays(d.Day - 1), d.Amount, d.Amount is null ? null : Usd)).ToList());

    private static IReadOnlyList<LupexWallet.Planning.Domain.FinancialPlanMonth> PlanMonths(params DateOnly[] months) => months
        .Select(m => new LupexWallet.Planning.Domain.FinancialPlanMonth(m, [new LupexWallet.Planning.Domain.FinancialPlanEntry(LupexWallet.Planning.Domain.FinancialPlanItemKind.Fund, Goal.Value)]))
        .ToList();

    [Theory]
    [InlineData("Фонд закрыт")]
    [InlineData("Фонд удалён")]
    public void R3_closed_or_deleted_fund_keeps_the_passed_obligation_and_plans_nothing_from_the_closure(string reason)
    {
        // Fixed 100 on the 5th and the 20th; plan December – February; captured 01.12; 05.12 missed; 16.12 the fund is closed.
        var feb = new DateOnly(2027, 2, 1);
        var months = PlanMonths(Dec, Jan, feb);
        var rows = Capture([], months, Dec, false,
            FundSource(Dec, (5, 100m), (20, 100m)), FundSource(Jan, (5, 100m), (20, 100m)), FundSource(feb, (5, 100m), (20, 100m)));
        rows = Capture(rows, months, AsOf, true, FundSource(Dec), FundSource(Jan), FundSource(feb));

        var setup = new Setup { To = new DateOnly(2027, 2, 28), Entries = { (null, FundEntry(Goal.Value, "Отпуск", reason)) } };
        setup.Intents.AddRange(ToMatrix(rows));
        var matrix = Matrix(setup);

        var december = Item(Month(matrix, Dec), Goal.Value);
        december.Status.Should().Be("Unavailable");
        december.Reason.Should().Be(reason);
        (december.Amounts.Planned, december.Amounts.Actual, december.Amounts.Deviation, december.Amounts.Forecast, december.Amounts.ForecastDeviation)
            .Should().Be((100m, 0m, -100m, 0m, -100m));
        foreach (var month in new[] { Jan, feb })
        {
            var cell = Item(Month(matrix, month), Goal.Value);
            cell.Reason.Should().Be(reason);
            (cell.Amounts.Planned, cell.Amounts.Forecast, cell.Amounts.ForecastDeviation).Should().Be((0m, 0m, 0m), "not −100 in every month");
        }

        // January 5: December is closed — 100 / 0 / −100, complete.
        var later = new Setup { From = Dec, To = new DateOnly(2027, 2, 28), AsOf = new DateOnly(2027, 1, 5), Entries = { (null, FundEntry(Goal.Value, "Отпуск", reason)) } };
        later.Intents.AddRange(ToMatrix(rows));
        var closed = Matrix(later);
        var closedDecember = Item(Month(closed, Dec), Goal.Value).Amounts;
        (closedDecember.Planned, closedDecember.Actual, closedDecember.Deviation).Should().Be((100m, 0m, -100m));
        closed.Totals.ClosedMonths.Reserve.Should().Be(-100m);
        closed.Totals.ClosedMonths.Status.Should().Be("Complete");
    }

    [Fact]
    public void R3_unavailable_fund_without_a_capture_of_an_open_month_is_unknown_not_a_zero_of_the_empty_schedule()
    {
        var setup = new Setup { Entries = { (null, FundEntry(Goal.Value, "Отпуск", "Фонд закрыт")) } };
        var amounts = Item(Month(Matrix(setup), Dec), Goal.Value).Amounts;
        amounts.Planned.Should().BeNull();
        amounts.Unavailable.Planned.Should().Be(MatrixReason.SourceUnavailable);
    }

    [Fact]
    public void R2_fund_excluded_and_included_again_keeps_the_missed_contribution_100_and_the_closed_month_is_complete()
    {
        // Fixed 100 on the 5th; captured 01.12; 05.12 missed. 16.12 excluded in December and included again.
        var months = PlanMonths(Dec);
        var captured = Capture([], months, Dec, false, FundSource(Dec, (5, 100m)));
        var excluded = Capture(captured, [new LupexWallet.Planning.Domain.FinancialPlanMonth(Dec, [])], AsOf, false);
        var twoPasses = Capture(excluded, months, AsOf, false, FundSource(Dec, (5, null)));
        var oneBatch = Capture(captured, months, AsOf, false, FundSource(Dec, (5, null)));

        foreach (var rows in new[] { twoPasses, oneBatch })
        {
            var open = new Setup { Fund = true };
            open.Intents.AddRange(ToMatrix(rows));
            var december = Month(Matrix(open), Dec);
            Item(december, Goal.Value).Amounts.Planned.Should().Be(100m);
            december.CoverageReasons.Should().NotContain(r => r.Contains("до начала фиксации"));

            var after = new Setup { Fund = true, AsOf = new DateOnly(2027, 1, 5) };
            after.Intents.AddRange(ToMatrix(rows));
            var matrix = Matrix(after);
            var cell = Item(Month(matrix, Dec), Goal.Value).Amounts;
            (cell.Planned, cell.Actual, cell.Deviation).Should().Be((100m, 0m, -100m));
            matrix.Totals.ClosedMonths.Status.Should().Be("Complete");
            matrix.Totals.ClosedMonths.Reserve.Should().Be(-100m);
        }
    }

    // ---- (a) исключённая плановая операция с фактом ----

    [Fact]
    public void A_excluded_planned_transaction_with_a_fact_of_120_is_off_plan_with_its_label_and_counted_once()
    {
        var subscription = Expense("Подписка", OtherType, 10, 120m, Dec);
        subscription.Executed[Dec] = 120m;
        var setup = new Setup
        {
            Unplanned = { subscription },
            Excluded = { (Dec, new FinancialPlanEntryView(FinancialPlanEntryKind.PlannedTransaction, subscription.Id.Value, "Подписка", null, []) { Direction = "Expense" }) },
        };
        var december = Month(Matrix(setup), Dec);

        var row = Item(december, subscription.Id.Value);
        row.Status.Should().Be("Excluded");
        row.Amounts.Planned.Should().Be(0m);
        december.OffPlan.Expense.Amounts.Actual.Should().Be(120m);
        december.OffPlan.Expense.Details.Should().ContainSingle(d => d.Amount == 120m && d.Label == "Исключено в месяце: «Подписка»");
        december.Expense.Actual.Should().Be(120m, "once");
        december.Expense.Actual.Should().Be(december.FactExpense);
    }

    // ---- (c) «Вне плана» без курса ----

    [Fact]
    public void C_off_plan_operation_without_a_rate_makes_the_off_plan_and_the_expense_fact_unknown_not_zero()
    {
        var setup = new Setup
        {
            EurAccount = true,
            Extra =
            {
                new PlanLedgerOperationInput(
                    OperationId.New(), PlanLedgerKind.Expense, new DateOnly(2026, 12, 4), Eur, 50m, OtherType, [new PlanPostingInput(EurCash, Main, Eur, -50m)]),
            },
        };
        var december = Month(Matrix(setup), Dec);

        december.OffPlan.Expense.Amounts.Actual.Should().BeNull();
        december.OffPlan.Expense.Amounts.Unavailable.Actual.Should().Be(MatrixReason.RateMissing);
        december.Expense.Actual.Should().BeNull();
        december.Expense.Unavailable.Actual.Should().Be(MatrixReason.RateMissing);
    }

    // ---- (d) скорректированный и удалённый факт ----

    [Fact]
    public void D_corrected_fact_changes_the_actual_and_the_deviation_on_reading_and_never_the_plan()
    {
        var food = Cap("Еда", FoodType, (Dec, 500m));
        var operation = Spent(new DateOnly(2026, 12, 3), 450m, FoodType);
        var setup = new Setup { Limits = { food }, Extra = { operation } };
        var before = Item(Month(Matrix(setup), Dec), food.Key).Amounts;
        (before.Planned, before.Actual, before.Deviation).Should().Be((500m, 450m, -50m));

        setup.Extra[0] = operation with { Amount = 300m, Postings = [new PlanPostingInput(Cash, Main, Usd, -300m)] };
        var corrected = Item(Month(Matrix(setup), Dec), food.Key).Amounts;
        (corrected.Planned, corrected.Actual, corrected.Deviation).Should().Be((500m, 300m, -200m));

        setup.Extra.Clear();
        var deleted = Item(Month(Matrix(setup), Dec), food.Key).Amounts;
        (deleted.Planned, deleted.Actual, deleted.Deviation).Should().Be((500m, 0m, -500m));
    }

    // ---- (e) отрицательный прогноз и отрицательное «Нераспределено» ----

    [Fact]
    public void E_negative_forecast_balances_and_unallocated_are_not_clipped_to_zero()
    {
        var salary = Salary(1000m, Dec);
        var rent = Expense("Аренда", RentType, 20, 12000m, Dec);
        var december = Month(Matrix(new Setup { Pts = { salary, rent } }), Dec);

        december.Unallocated.Should().Be(-11000m);
        december.Closing.Cash.Should().Be(-1000m, "10 000 + 1 000 − 12 000");
        december.Closing.Free.Should().Be(-1000m);
        december.MinFree.Amount.Should().Be(-1000m);
        december.Deficit.Should().Be(1000m);
        december.FirstNegativeFreeDate.Should().Be(new DateOnly(2026, 12, 20));
    }

    // ---- (f) пример 5 000 / 2 850: остатки = проекция, перенос, «Нераспределено» ≠ свободно ----

    [Fact]
    public void F_balances_of_every_month_are_those_of_the_projection_with_the_carry_over_and_unallocated_is_not_free()
    {
        var salary = Salary(5000m, Dec, Jan);
        var food = Cap("Еда", FoodType, (Dec, 1000m), (Jan, 1100m));
        var transport = Cap("Транспорт", TransportType, (Dec, 850m), (Jan, 850m));
        var rent = Expense("Аренда", RentType, 10, 1000m, Dec, Jan);
        var setup = new Setup { To = new DateOnly(2027, 1, 31), Pts = { salary, rent }, Limits = { food, transport } };
        var plan = Definition(setup);
        var result = Project(setup, plan);
        var matrix = FinancialPlanMatrixBuilder.Build(plan, result, new MatrixInputs([], [], [], [], null));

        foreach (var month in matrix.Months)
        {
            var balances = result.Months.Single(m => m.From <= month.Month && m.To >= month.Month).Totals.Balances;
            month.Opening.Should().Be(new MatrixBalance(balances.CashStart, balances.ReservedStart, balances.FreeStart));
            month.Closing.Should().Be(new MatrixBalance(balances.CashEnd, balances.ReservedEnd, balances.FreeEnd));
        }

        var december = Month(matrix, Dec);
        var january = Month(matrix, Jan);
        december.Closing.Should().Be(january.Opening, "the carry-over");
        // December: 10 000 + 5 000 − 1 000 (rent) − 1 000 (food) − 850 (transport) = 12 150; January: + 5 000 − 1 000 − 1 100 − 850.
        december.Closing.Cash.Should().Be(12150m);
        january.Closing.Cash.Should().Be(14200m);
        december.Unallocated.Should().Be(2150m);
        december.Unallocated.Should().NotBe(december.Closing.Free);
        matrix.Totals.Opening.Should().Be(december.Opening);
        matrix.Totals.Closing.Should().Be(january.Closing);
    }

    // ---- Ревью S5 (#116): шаблон строки, валюта источника, подпись фонда погашения ----

    private static readonly DateOnly Feb = new(2027, 2, 1);

    [Fact]
    public void S5_C1_template_of_everyday_400_with_a_june_like_override_of_500_stays_400_and_the_month_shows_500_as_its_override()
    {
        var food = Cap("Продукты", FoodType, (Dec, 400m), (Jan, 500m), (Feb, 400m));
        food.Overrides.Add(Jan);
        var s = new Setup { To = new DateOnly(2027, 2, 28) };
        s.Limits.Add(food);

        var matrix = Matrix(s);

        var row = matrix.Rows.Single(r => r.SourceId == food.Key);
        row.Template.Should().Be(new MatrixRowTemplate("Amount", 400m));
        var january = Item(Month(matrix, Jan), food.Key);
        january.Amounts.Planned.Should().Be(500m);
        january.HasOverride.Should().BeTrue();
        Item(Month(matrix, Feb), food.Key).HasOverride.Should().BeFalse();
        Item(Month(matrix, Feb), food.Key).Amounts.Planned.Should().Be(400m);
    }

    [Fact]
    public void S5_C1_planned_transaction_with_different_amounts_of_its_own_schedule_is_by_schedule_regression()
    {
        var rent = Expense("Аренда", RentType, 10, 750m, Dec, Feb);
        rent.Amount[Jan] = 800m;
        var s = new Setup { To = new DateOnly(2027, 2, 28) };
        s.Pts.Add(rent);

        var row = Matrix(s).Rows.Single(r => r.SourceId == rent.Id.Value);

        row.Template.Should().Be(new MatrixRowTemplate("BySchedule", null));
    }

    [Fact]
    public void S5_C3_planned_transaction_in_eur_of_a_usd_plan_opens_the_source_with_the_reason_and_usd_is_edited_in_place()
    {
        var eurRent = Expense("Аренда EUR", RentType, 10, 700m, Dec) with { Currency = Eur };
        var usdRent = Expense("Аренда USD", TravelType, 12, 750m, Dec);
        var s = new Setup();
        s.Pts.Add(eurRent);
        s.Pts.Add(usdRent);

        var matrix = Matrix(s);

        var eur = matrix.Rows.Single(r => r.SourceId == eurRent.Id.Value).EditAction;
        eur.Month.Should().Be(new MatrixEditAction("OpenSource", FinancialPlanMatrixBuilder.ForeignCurrencyReason, Eur));
        eur.Template.Should().Be(new MatrixEditAction("OpenSource", FinancialPlanMatrixBuilder.ForeignCurrencyReason, Eur));
        var usd = matrix.Rows.Single(r => r.SourceId == usdRent.Id.Value).EditAction;
        usd.Month.Should().Be(new MatrixEditAction("EditOccurrenceAmount", null, Usd));
        usd.Template.Should().Be(new MatrixEditAction("EditAmountFrom", null, Usd));
    }

    [Fact]
    public void S5_R5_fund_linked_to_a_loan_is_labelled_a_repayment_and_a_plain_fund_has_no_second_line()
    {
        var loan = LoanId.New();
        var s = new Setup { Fund = true, FundLoan = loan };
        s.Entries.Add((null, new FinancialPlanEntryView(FinancialPlanEntryKind.Loan, loan.Value, "Ипотека", null, [])));

        Matrix(s).Rows.Single(r => r.SourceId == Goal.Value).SecondaryLabel.Should().Be("Погашение кредита «Ипотека»");
        Matrix(new Setup { Fund = true }).Rows.Single(r => r.SourceId == Goal.Value).SecondaryLabel.Should().BeNull();
    }
}
