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
    }

    private sealed record Limit(Guid Key, string Name, OperationTypeId Type)
    {
        public Dictionary<DateOnly, decimal> Amount { get; } = [];
    }

    private sealed class Setup
    {
        public DateOnly From { get; init; } = Dec;
        public DateOnly To { get; init; } = new(2026, 12, 31);
        public bool Fund { get; init; }
        public List<Pt> Pts { get; } = [];
        public List<Limit> Limits { get; } = [];
        public List<PlanLedgerOperationInput> Extra { get; } = [];
        public List<PlanReserveOccurrenceInput> Reserves { get; } = [];
        public List<MatrixFundRecord> Records { get; } = [];
        public List<MatrixIntent> Intents { get; } = [];
        public List<FundScheduleView> Schedules { get; } = [];

        public IEnumerable<DateOnly> Months()
        {
            for (var month = From; month <= To; month = month.AddMonths(1))
            {
                yield return month;
            }
        }
    }

    private static IReadOnlyList<ScopeWallet> Wallets() => [new(Main, IncludeInTotal: true, IsArchived: false, [new(Cash, false)])];

    private static PlanLedgerOperationInput Operation(
        DateOnly date, decimal amount, PlanLedgerKind kind, OperationTypeId type, PlannedTransactionId? plan = null) =>
        new(OperationId.New(), kind, date, Usd, amount, type,
            [new PlanPostingInput(Cash, Main, Usd, kind == PlanLedgerKind.Income ? amount : -amount)], plan, plan is null ? null : date);

    private static PlanLedgerOperationInput Spent(DateOnly date, decimal amount, OperationTypeId type) =>
        Operation(date, amount, PlanLedgerKind.Expense, type);

    private static PlanReserveOccurrenceInput Contribution(DateOnly date, decimal amount, DateOnly? original = null) =>
        new(Schedule, Goal, Cash, Main, Usd, date, amount, DateTimeOffset.UnixEpoch)
        {
            IsStrategy = true,
            Strategy = "Fixed",
            OriginalDate = original ?? date,
        };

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
                entries.Add(new FinancialPlanEntryView(FinancialPlanEntryKind.Everyday, limit.Key, limit.Name, limit.Amount[month], [limit.Type.Value]));
            }

            if (s.Fund)
            {
                entries.Add(new FinancialPlanEntryView(FinancialPlanEntryKind.Fund, Goal.Value, "Отпуск", null, []));
            }

            months.Add(new FinancialPlanMonthView(month, entries));
        }

        return new FinancialPlanDefinitionView(PlanId, "План", s.From, s.To, Usd, FinancialPlanScopeKind.SpendableIncluded, "Open", 1, months);
    }

    private static FinancialPlanResult Project(Setup s, FinancialPlanDefinitionView plan)
    {
        var occurrences = new List<PlanOccurrenceInput>();
        var ledger = new List<PlanLedgerOperationInput>(s.Extra);
        foreach (var pt in s.Pts)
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
                    pt.Id, date, date, pt.Type, pt.Direction, Usd, Main, false, status,
                    amount, executed, Math.Max(0m, amount - executed), 0m, Math.Max(0m, executed - amount), executions));
            }
        }

        var funds = s.Fund
            ? new List<PlanFundInput> { new(Goal, "Отпуск", Usd, 100000m, 100000m, null, DateTimeOffset.UnixEpoch) }
            : [];
        const decimal balance = 10000m;
        var closings = FinancialPlanCalculator.RequiredClosingDates(s.From, s.To, AsOf).ToDictionary(d => new PlanAccountDate(Cash, d), _ => balance);
        var input = new FinancialPlanInput(
            AsOf, s.From, s.To, ReportingScopePolicy.Resolve(PlanScopeKind.SpendableIncluded, Wallets()),
            [new PlanAccountInput(Cash, Main, Usd, balance, 0m, new DateOnly(2020, 1, 1))], closings,
            occurrences, [], ledger, [], Funds: funds, ReserveOccurrences: s.Reserves)
        {
            AssignmentPlans = [GetFinancialPlanQueryHandler.ToAssignmentPlan(plan)],
        };
        return FinancialPlanCalculator.Calculate(input, new PlanRateTable.Builder(Usd, AsOf).Build());
    }

    private static FinancialPlanMatrix Matrix(Setup s)
    {
        var plan = Definition(s);
        return FinancialPlanMatrixBuilder.Build(plan, Project(s, plan), new MatrixInputs(s.Intents, s.Records, s.Schedules, [], null));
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

    // ---- Фиксированный взнос $100 ----

    [Fact]
    public void Fixed_contribution_100_is_planned_before_the_execution_and_a_partial_40_deviates_by_minus_60()
    {
        var before = new Setup { Fund = true, Reserves = { Contribution(new DateOnly(2026, 12, 20), 100m) } };
        var planned = Item(Month(Matrix(before), Dec), Goal.Value);
        planned.Group.Should().Be(MatrixGroup.Goals);
        planned.Amounts.Planned.Should().Be(100m);
        planned.Amounts.Actual.Should().Be(0m);
        planned.Amounts.Forecast.Should().Be(100m);

        var partial = new Setup
        {
            Fund = true,
            Reserves = { Contribution(AsOf, 60m, new DateOnly(2026, 12, 15)) },
            Records = { Record(new DateOnly(2026, 12, 15), 100m, 40m) },
        };
        var amounts = Item(Month(Matrix(partial), Dec), Goal.Value).Amounts;
        amounts.Planned.Should().Be(100m);
        amounts.Actual.Should().Be(40m);
        amounts.Deviation.Should().Be(-60m);
        amounts.Forecast.Should().Be(100m);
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
            Schedules = { new FundScheduleView(Goal, "Surplus", false, []) },
            Records = { new MatrixFundRecord(Goal.Value, Schedule, FundKey(new DateOnly(2026, 12, 10)), new DateOnly(2026, 12, 10), Usd, null, 30m, null, 30m, false) },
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
            Reserves = { Contribution(new DateOnly(2026, 12, 20), 100m), Contribution(new DateOnly(2027, 1, 20), 100m) },
        };
        var plan = Definition(setup);

        var capture = FinancialPlanExpansionService.Capture(plan, Project(setup, plan), [], []);

        capture.AsOf.Should().Be(AsOf);
        capture.Sources.Should().NotContain(c => c.Month == Nov, "a closed month is never captured again");
        var december = capture.Sources.Single(c => c.Month == Dec && c.Kind == FinancialPlanEntryKind.PlannedTransaction);
        december.Occurrences.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new FinancialPlanCapturedOccurrence("2026-12-05", new DateOnly(2026, 12, 5), 1000m, Usd), "the nominal, not the fact 1 100");
        var fund = capture.Sources.Single(c => c.Month == Jan && c.Kind == FinancialPlanEntryKind.Fund);
        fund.NotApplicable.Should().BeFalse();
        fund.Occurrences.Should().ContainSingle(o => o.Key == $"{Schedule}:0:2027-01-20" || o.Key.EndsWith(":2027-01-20"))
            .Which.Amount.Should().Be(100m);
    }

    [Fact]
    public void Capture_marks_a_surplus_fund_not_applicable_and_a_passed_date_without_a_record_unknown()
    {
        var setup = new Setup { Fund = true };
        var plan = Definition(setup);
        var surplus = FinancialPlanExpansionService.Capture(plan, Project(setup, plan), [], [new FundScheduleView(Goal, "Surplus", false, [])]);
        surplus.Sources.Single(c => c.Kind == FinancialPlanEntryKind.Fund).NotApplicable.Should().BeTrue();

        var passed = FinancialPlanExpansionService.Capture(
            plan, Project(setup, plan), [], [new FundScheduleView(Goal, "Fixed", true, [new FundScheduleDate(Schedule, 1, new DateOnly(2026, 12, 10))])]);
        passed.Sources.Single(c => c.Kind == FinancialPlanEntryKind.Fund).Occurrences
            .Should().ContainSingle(o => o.Key == FundKey(new DateOnly(2026, 12, 10)) && o.Amount == null);

        var executed = FinancialPlanExpansionService.Capture(
            plan, Project(setup, plan),
            [Record(new DateOnly(2026, 12, 10), 100m, 40m) with { RemainderCancelled = true }],
            [new FundScheduleView(Goal, "Fixed", true, [new FundScheduleDate(Schedule, 1, new DateOnly(2026, 12, 10))])]);
        executed.Sources.Single(c => c.Kind == FinancialPlanEntryKind.Fund).Occurrences
            .Should().ContainSingle().Which.Should().Match<FinancialPlanCapturedOccurrence>(o => o.Amount == 40m && o.Executed);
    }
}
