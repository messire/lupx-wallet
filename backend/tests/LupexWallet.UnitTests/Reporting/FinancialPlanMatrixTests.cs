using FluentAssertions;
using LupexWallet.Planning.Application;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// R5 (issue #81, ADR-0020 §5–6): numeric oracles of the plan/fact matrix of a saved plan. Plan December 2026 – March 2027 in USD,
/// SpendableIncluded, asOf 2026-12-12 (unless stated), one account with 10 000. Template of a month: salary 6 000 on the 5th
/// (income), rent 1 500 on the 10th, everyday «Еда» 2 000, goal saving 1 100 for «Отпуск» (#139: a plan item, a fund has no schedule
/// of its own) → assigned 4 600, unallocated 1 400.
/// </summary>
public sealed class FinancialPlanMatrixTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly WalletId Main = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly OperationTypeId Salary = OperationTypeId.New();
    private static readonly OperationTypeId Rent = OperationTypeId.New();
    private static readonly OperationTypeId Food = OperationTypeId.New();
    private static readonly OperationTypeId Clothes = OperationTypeId.New();
    private static readonly PlannedTransactionId SalaryPlan = PlannedTransactionId.New();
    private static readonly PlannedTransactionId RentPlan = PlannedTransactionId.New();
    private static readonly PlannedTransactionId CoatPlan = PlannedTransactionId.New();
    private static readonly PlannedTransactionId GoalPayment = PlannedTransactionId.New();
    private static readonly PlannedTransactionId BigPlan = PlannedTransactionId.New();
    private static readonly PlannedTransactionId GiftPlan = PlannedTransactionId.New();
    private static readonly FundId Vacation = FundId.New();
    private static readonly Guid FoodKey = Guid.NewGuid();
    private static readonly Guid PlanId = Guid.NewGuid();
    private static readonly DateOnly DefaultAsOf = new(2026, 12, 12);

    private static DateOnly D(int month, int day) => new(month == 12 ? 2026 : 2027, month, day);

    private static readonly DateOnly[] Months = [D(12, 1), D(1, 1), D(2, 1), D(3, 1)];

    private static IReadOnlyList<ScopeWallet> Wallets() => [new(Main, IncludeInTotal: true, IsArchived: false, [new(Cash, false)])];

    private static PlanOccurrenceInput Occurrence(
        PlannedTransactionId plan, DateOnly date, decimal amount, PlanDirection direction, OperationTypeId type, DateOnly asOf,
        CurrencyId? currency = null, FundId? fund = null)
    {
        var executed = date < asOf;
        return new PlanOccurrenceInput(
            plan, date, date, type, direction, currency ?? Usd, Main, false,
            executed ? PlanItemStatus.Executed : PlanItemStatus.Expected,
            amount, executed ? amount : 0m, executed ? 0m : amount, 0m, 0m, [])
        {
            FundId = fund,
        };
    }

    private static PlanLedgerOperationInput Fact(PlannedTransactionId plan, DateOnly date, decimal amount, PlanLedgerKind kind, OperationTypeId type) =>
        new(OperationId.New(), kind, date, Usd, amount, type,
            [new PlanPostingInput(Cash, Main, Usd, kind == PlanLedgerKind.Income ? amount : -amount)], plan, date);

    private static PlanLedgerOperationInput Spent(DateOnly date, decimal amount, OperationTypeId type) =>
        new(OperationId.New(), PlanLedgerKind.Expense, date, Usd, amount, type, [new PlanPostingInput(Cash, Main, Usd, -amount)]);

    private sealed class Scenario
    {
        public DateOnly AsOf { get; init; } = DefaultAsOf;
        public decimal RentAmount { get; init; } = 1500m;
        public CurrencyId SalaryCurrency { get; init; } = Usd;
        public bool Coat { get; init; }
        public bool Goal { get; init; }
        public decimal? Big { get; init; }
        public bool FoodOnlyInJanuary { get; init; }
        public decimal FundAllocation { get; init; }
        public bool OffPlanGiftInEur { get; init; }
        public List<PlanLedgerOperationInput> Extra { get; } = [];
        public List<PlanFundContributionInput> Contributions { get; } = [];
    }

    private static FinancialPlanDefinitionView Definition(Scenario s, string status = "Open", FinancialPlanScopeKind scope = FinancialPlanScopeKind.SpendableIncluded)
    {
        var months = new List<FinancialPlanMonthView>();
        foreach (var month in Months)
        {
            var entries = new List<FinancialPlanEntryView>
            {
                new(FinancialPlanEntryKind.PlannedTransaction, SalaryPlan.Value, "Зарплата", null, []),
                new(FinancialPlanEntryKind.PlannedTransaction, RentPlan.Value, "Аренда", null, []),
                new(FinancialPlanEntryKind.GoalSaving, Vacation.Value, "Отпуск", 1100m, []),
            };
            if (!s.FoodOnlyInJanuary || month == D(1, 1))
            {
                entries.Add(new FinancialPlanEntryView(FinancialPlanEntryKind.Everyday, FoodKey, "Еда", 2000m, [Food.Value]));
            }

            if (s.Coat && month == D(2, 1))
            {
                entries.Add(new FinancialPlanEntryView(FinancialPlanEntryKind.PlannedTransaction, CoatPlan.Value, "Пальто", null, []));
            }

            if (s.Goal && month == D(3, 1))
            {
                entries.Add(new FinancialPlanEntryView(FinancialPlanEntryKind.PlannedTransaction, GoalPayment.Value, "Оплата отпуска", null, []));
            }

            if (s.Big is not null && month == D(2, 1))
            {
                entries.Add(new FinancialPlanEntryView(FinancialPlanEntryKind.PlannedTransaction, BigPlan.Value, "Ремонт", null, []));
            }

            months.Add(new FinancialPlanMonthView(month, entries));
        }

        return new FinancialPlanDefinitionView(PlanId, "Годовой", D(12, 1), D(3, 31), Usd, scope, status, 1, months);
    }

    /// <summary>
    /// The projection with <paramref name="plan"/>: as the matrix applies it (all its months) or, with <paramref name="general"/>,
    /// as the general projection of the main page applies the open plans month by month (#114).
    /// </summary>
    private static FinancialPlanResult Project(Scenario s, DateOnly from, DateOnly to, FinancialPlanDefinitionView? plan, bool general = false)
    {
        var asOf = s.AsOf;
        var occurrences = new List<PlanOccurrenceInput>();
        var ledger = new List<PlanLedgerOperationInput>(s.Extra);
        foreach (var month in Months)
        {
            occurrences.Add(Occurrence(SalaryPlan, month.AddDays(4), 6000m, PlanDirection.Income, Salary, asOf, s.SalaryCurrency));
            occurrences.Add(Occurrence(RentPlan, month.AddDays(9), s.RentAmount, PlanDirection.Expense, Rent, asOf));
            if (month.AddDays(4) < asOf)
            {
                ledger.Add(Fact(SalaryPlan, month.AddDays(4), 6000m, PlanLedgerKind.Income, Salary));
            }

            if (month.AddDays(9) < asOf)
            {
                ledger.Add(Fact(RentPlan, month.AddDays(9), s.RentAmount, PlanLedgerKind.Expense, Rent));
            }
        }

        if (s.Coat)
        {
            occurrences.Add(Occurrence(CoatPlan, D(2, 20), 800m, PlanDirection.Expense, Clothes, asOf));
        }

        if (s.Goal)
        {
            occurrences.Add(Occurrence(GoalPayment, D(3, 1), 500m, PlanDirection.Expense, Clothes, asOf, fund: Vacation));
        }

        if (s.Big is { } big)
        {
            occurrences.Add(Occurrence(BigPlan, D(2, 25), big, PlanDirection.Expense, Clothes, asOf));
        }

        if (s.OffPlanGiftInEur)
        {
            // A planned transaction of the scope that is in no month of the plan — «Вне плана».
            occurrences.Add(Occurrence(GiftPlan, D(1, 20), 300m, PlanDirection.Expense, Clothes, asOf, Eur));
        }

        var funds = new List<PlanFundInput> { new(Vacation, "Отпуск", Usd, 100000m, 100000m - s.FundAllocation, null, DateTimeOffset.UnixEpoch) { Kind = "Goal" } };
        var allocations = s.FundAllocation > 0m ? new List<PlanFundAllocationInput> { new(Vacation, Cash, s.FundAllocation, null) } : [];

        const decimal balance = 10000m;
        var closings = FinancialPlanCalculator.RequiredClosingDates(from, to, asOf).ToDictionary(d => new PlanAccountDate(Cash, d), _ => balance);
        var application = plan is null
            ? new PlanApplication([], [], [])
            : general
                ? GetFinancialPlanQueryHandler.ApplyOpenPlans(plan.Status == "Archived" ? [] : [plan], PlanScopeKind.SpendableIncluded, from, to, asOf)
                : GetFinancialPlanQueryHandler.ApplySavedPlan(plan, from, to);
        var input = new FinancialPlanInput(
            asOf, from, to, ReportingScopePolicy.Resolve(PlanScopeKind.SpendableIncluded, Wallets()),
            [new PlanAccountInput(Cash, Main, Usd, balance, 0m, new DateOnly(2020, 1, 1))], closings,
            occurrences.Where(o => o.EffectiveDate <= to || o.Remaining > 0m).ToList(), [], ledger, allocations,
            Funds: funds)
        {
            FundBudgets = plan is null ? [] : Months.Where(m => m >= from && m <= to)
                .Select(m => new PlanFundBudgetInput(PlanId, m, PlanFundBudgetKind.GoalSaving, Vacation.Value, Vacation, 1100m, Usd)).ToList(),
            FundContributions = s.Contributions,
            AssignmentPlans = application.AssignmentPlans,
            PlanConflicts = application.Conflicts,
        };
        var rates = new PlanRateTable.Builder(Usd, asOf).WithCode(Eur, "EUR").Build();
        return FinancialPlanCalculator.Calculate(input, rates) with { PlanApplicability = application.Applicability };
    }

    private static FinancialPlanMatrix Matrix(Scenario s, MatrixDailyInput? daily = null,
        IReadOnlyList<MatrixFundRecord>? records = null, string status = "Open", IReadOnlyList<MatrixIntent>? intents = null)
    {
        var plan = Definition(s, status);
        return FinancialPlanMatrixBuilder.Build(plan, Project(s, D(12, 1), D(3, 31), plan), new MatrixInputs(intents ?? [], records ?? [], [], [], daily));
    }

    private static MatrixFundRecord Record(DateOnly date, decimal? executed, decimal planned = 1100m) => new(
        Vacation.Value, Guid.Parse("00000000-0000-0000-0000-0000000000f1"), $"00000000-0000-0000-0000-0000000000f1:1:{date:yyyy-MM-dd}", date, Usd,
        planned, executed ?? 1100m, executed is null ? null : planned, executed, false);

    private static MatrixIntent Captured(DateOnly month, PlannedTransactionId plan, decimal amount, DateOnly date) =>
        new(month, FinancialPlanEntryKind.PlannedTransaction, plan.Value, $"{date:yyyy-MM-dd}", date, amount, "Known", month);

    private static MatrixIntent Marker(DateOnly month, PlannedTransactionId plan) =>
        new(month, FinancialPlanEntryKind.PlannedTransaction, plan.Value, "*", null, null, "Captured", month);

    private static MatrixMonth Month(FinancialPlanMatrix matrix, int month) => matrix.Months.Single(m => m.Month == D(month, 1));

    [Fact]
    public void Four_full_months_with_6000_income_and_4600_assigned_leave_1400_unallocated_which_is_not_cash()
    {
        var matrix = Matrix(new Scenario());

        matrix.Months.Select(m => m.Month).Should().Equal(Months);
        var january = Month(matrix, 1);
        january.Income.Planned.Should().Be(6000m);
        // #115: the effective assignment (rent 1 500 + food 2 000 + contribution 1 100) — the planned expenses are 3 500.
        january.EffectiveAssigned.Should().Be(4600m);
        january.Expense.Planned.Should().Be(3500m);
        january.Reserve.Planned.Should().Be(1100m);
        january.Unallocated.Should().Be(1400m);
        // Cash moves by 6000 − 1500 − 2000 = 2500 (the 1 100 contribution only reserves), free by 1 400: unallocated is neither.
        (january.Closing.Cash - january.Opening.Cash).Should().Be(2500m);
        (january.Closing.Reserved - january.Opening.Reserved).Should().Be(1100m);
        (january.Closing.Free - january.Opening.Free).Should().Be(1400m);
        january.Closing.Cash.Should().NotBe(january.Unallocated);
        matrix.Totals.Unallocated.Should().Be(4 * 1400m);
        january.Items.Select(i => (i.Kind, i.SourceId)).Should().Contain((FinancialPlanEntryKind.GoalSaving, Vacation.Value));
    }

    [Fact]
    public void Closing_of_a_month_is_the_opening_of_the_next_with_reserved_kept_apart()
    {
        var matrix = Matrix(new Scenario());

        for (var i = 0; i + 1 < matrix.Months.Count; i++)
        {
            matrix.Months[i + 1].Opening.Should().Be(matrix.Months[i].Closing);
        }

        // December from asOf: 10 000 − 2 000 food estimate, 1 100 reserved on the 15th.
        Month(matrix, 12).Closing.Should().Be(new MatrixBalance(8000m, 1100m, 6900m));
        Month(matrix, 1).Closing.Should().Be(new MatrixBalance(10500m, 2200m, 8300m));
        Month(matrix, 3).Closing.Should().Be(new MatrixBalance(15500m, 4400m, 11100m));
        matrix.Totals.Opening.Should().Be(Month(matrix, 12).Opening);
        matrix.Totals.Closing.Should().Be(Month(matrix, 3).Closing);
    }

    [Fact]
    public void Unused_everyday_limit_is_not_carried_to_the_next_month()
    {
        var matrix = Matrix(new Scenario { FoodOnlyInJanuary = true });

        var january = Month(matrix, 1);
        var february = Month(matrix, 2);
        (january.Closing.Free - january.Opening.Free).Should().Be(6000m - 1500m - 2000m - 1100m);
        // Nothing of January's 2 000 was spent, and February has no limit: its free moves only by 6000 − 1500 − 1100.
        (february.Closing.Free - february.Opening.Free).Should().Be(3400m);
        february.EffectiveAssigned.Should().Be(2600m);
        february.Unallocated.Should().Be(3400m);
    }

    [Fact]
    public void One_off_expense_and_goal_payment_change_only_their_months()
    {
        var baseline = Matrix(new Scenario { FundAllocation = 1000m });
        var changed = Matrix(new Scenario { FundAllocation = 1000m, Coat = true, Goal = true });

        foreach (var month in new[] { 12, 1 })
        {
            Month(changed, month).EffectiveAssigned.Should().Be(Month(baseline, month).EffectiveAssigned);
            Month(changed, month).Closing.Should().Be(Month(baseline, month).Closing);
        }

        Month(changed, 2).EffectiveAssigned.Should().Be(Month(baseline, 2).EffectiveAssigned + 800m);
        Month(changed, 2).Unallocated.Should().Be(1400m - 800m);
        Month(changed, 3).EffectiveAssigned.Should().Be(Month(baseline, 3).EffectiveAssigned + 500m);
        Month(changed, 3).Unallocated.Should().Be(1400m - 500m);
        // The goal payment releases its reserve on the known account: cash and reserved −500, free unchanged by it.
        var marchDelta = Month(changed, 3).Closing.Free - Month(changed, 3).Opening.Free;
        var marchBase = Month(baseline, 3).Closing.Free - Month(baseline, 3).Opening.Free;
        marchDelta.Should().Be(marchBase);
        (Month(changed, 3).Closing.Reserved - Month(changed, 3).Opening.Reserved).Should().Be(1100m - 500m);
    }

    [Fact]
    public void Plan_fact_and_forecast_follow_the_current_version_without_any_baseline()
    {
        // #115: the rent source is 1 700 now — the plan of an open month is the current one, no approval or revision is needed.
        var matrix = Matrix(new Scenario { RentAmount = 1700m });

        var rent = Month(matrix, 1).Items.Single(i => i.SourceId == RentPlan.Value).Amounts;
        rent.Planned.Should().Be(1700m);
        rent.Actual.Should().BeNull("January is a future month");
        rent.Unavailable.Actual.Should().Be(MatrixReason.FutureMonth);
        rent.Deviation.Should().BeNull();
        rent.Forecast.Should().Be(1700m);
        rent.ForecastDeviation.Should().Be(0m);
        Month(matrix, 1).EffectiveAssigned.Should().Be(4800m);
        Month(matrix, 1).Unallocated.Should().Be(1200m);

        // December (current): salary and rent were executed before asOf — fact 6 000 / 1 700, nothing more expected.
        var december = Month(matrix, 12);
        december.Timeframe.Should().Be(PlanTimeframe.Current);
        december.ActualAsOf.Should().Be(DefaultAsOf);
        var salary = december.Items.Single(i => i.SourceId == SalaryPlan.Value);
        salary.Amounts.Actual.Should().Be(6000m);
        salary.Amounts.Forecast.Should().Be(6000m);
        salary.Amounts.Deviation.Should().Be(0m);
        salary.Details.Should().Contain(d => d.Type == "Execution" && d.Amount == 6000m && d.OperationId != null);
        december.Items.Single(i => i.SourceId == RentPlan.Value).Amounts.Actual.Should().Be(1700m);
        december.FactIncome.Should().Be(6000m);
        december.Reconciliation.Status.Should().Be(PlanCoverageStatus.Complete);
        december.Reconciliation.ActualIncome.Should().Be(6000m);
    }

    [Fact]
    public void Everyday_fact_reduces_the_remaining_and_the_forecast_keeps_the_limit()
    {
        var scenario = new Scenario();
        scenario.Extra.Add(Spent(D(12, 3), 300m, Food));
        var matrix = Matrix(scenario);

        var food = Month(matrix, 12).Items.Single(i => i.SourceId == FoodKey).Amounts;
        food.Planned.Should().Be(2000m);
        food.Actual.Should().Be(300m);
        food.Remaining.Should().Be(1700m);
        food.Forecast.Should().Be(2000m);
    }

    [Fact]
    public void Closed_month_shows_the_fact_as_the_forecast_and_fund_fact_from_executions()
    {
        var scenario = new Scenario { AsOf = D(1, 12) };
        scenario.Extra.Add(Spent(D(12, 3), 300m, Food));
        scenario.Contributions.Add(new PlanFundContributionInput(Vacation, Usd, D(12, 15), 1100m, false));
        var matrix = Matrix(scenario,
            intents: [Marker(D(12, 1), SalaryPlan), Captured(D(12, 1), SalaryPlan, 6000m, D(12, 5))]);

        var december = Month(matrix, 12);
        december.Closed.Should().BeTrue();
        december.Timeframe.Should().Be(PlanTimeframe.Past);
        december.Deficit.Should().BeNull();
        var food = december.Items.Single(i => i.SourceId == FoodKey).Amounts;
        food.Actual.Should().Be(300m);
        food.Forecast.Should().Be(300m);
        var fund = december.Items.Single(i => i.SourceId == Vacation.Value);
        // #139: the goal saving item keeps its planned amount; its actual is the reserve movement of the fund in the month.
        fund.Status.Should().Be("Ok");
        fund.Amounts.Planned.Should().Be(1100m);
        fund.Amounts.Actual.Should().Be(1100m);
        fund.Amounts.Forecast.Should().Be(1100m);
        fund.EffectiveAssigned.Should().Be(1100m);
        // The salary was captured (6 000), the rent was not: IntentUnknown with the reason, never 0 or the fact.
        december.Items.Single(i => i.SourceId == SalaryPlan.Value).Amounts.Planned.Should().Be(6000m);
        var rent = december.Items.Single(i => i.SourceId == RentPlan.Value).Amounts;
        rent.Planned.Should().BeNull();
        rent.Unavailable.Planned.Should().Be(MatrixReason.IntentUnknown);
        rent.Actual.Should().Be(1500m);
        december.Expense.Planned.Should().BeNull();
        december.CoverageReasons.Should().Contain(r => r.Contains("плановое намерение не зафиксировано"));
        matrix.Totals.ClosedMonths.Status.Should().Be("Partial");
        december.Opening.Reserved.Should().BeNull("a historical point has no reserve history");
        Month(matrix, 1).Closed.Should().BeFalse();
    }

    [Fact]
    public void Closed_month_with_an_unconvertible_fund_fact_has_unknown_assigned_actual_and_forecast()
    {
        // Ревью PR #91: взнос декабря без курса (сумма неизвестна) у закрытого месяца; «Назначено: факт / прогноз» декабря и
        // периода — неизвестно, а не сумма остальных позиций. Release blocker #98: назначение фонда = исполнено + ожидается, без
        // курса — RateMissing (раньше NotForecast), и план месяца тоже неизвестен.
        var scenario = new Scenario { AsOf = D(1, 12) };
        scenario.Contributions.Add(new PlanFundContributionInput(Vacation, Eur, D(12, 15), 1100m, false));
        var matrix = Matrix(scenario);

        var december = Month(matrix, 12);
        var fund = december.Items.Single(i => i.SourceId == Vacation.Value).Amounts;
        fund.Actual.Should().BeNull();
        fund.Unavailable.Actual.Should().Be(MatrixReason.RateMissing);
        december.EffectiveAssigned.Should().BeNull();
        (december.Reserve.Actual, december.Reserve.Forecast).Should().Be(((decimal?)null, (decimal?)null));
        (matrix.Totals.Reserve.Actual, matrix.Totals.Reserve.Forecast).Should().Be(((decimal?)null, (decimal?)null));
        december.Income.Actual.Should().Be(6000m, "known amounts of other groups stay known");
    }

    [Fact]
    public void Cash_gap_shows_the_first_negative_day_and_the_deficit_of_its_month()
    {
        var matrix = Matrix(new Scenario { Big = 30000m });

        var february = Month(matrix, 2);
        february.FirstNegativeCashDate.Should().Be(D(2, 25));
        february.MinFree.Amount.Should().BeNegative();
        february.Deficit.Should().Be(-february.MinFree.Amount!.Value);
        Month(matrix, 1).Deficit.Should().Be(0m);
        matrix.Totals.FirstNegativeCashDate.Should().Be(D(2, 25));
        matrix.Totals.Deficit.Should().BeGreaterThanOrEqualTo(february.Deficit!.Value);
    }

    [Fact]
    public void Income_without_a_rate_is_unknown_never_zero_and_the_month_is_partial()
    {
        var matrix = Matrix(new Scenario { SalaryCurrency = Eur });

        var january = Month(matrix, 1);
        january.Items.Single(i => i.SourceId == SalaryPlan.Value).Status.Should().Be("RateMissing");
        january.Income.Planned.Should().BeNull();
        january.Unallocated.Should().BeNull();
        january.CoverageStatus.Should().Be(PlanCoverageStatus.Partial);
        matrix.CoverageStatus.Should().Be(PlanCoverageStatus.Partial);
        matrix.Totals.Unallocated.Should().BeNull();
    }

    [Fact]
    public void Future_payment_without_a_rate_has_an_unknown_forecast_not_zero()
    {
        // Review of PR #106: the January salary in EUR without a rate is not in the forecast movements; its forecast and the
        // month's income forecast are unknown, not 0.
        var matrix = Matrix(new Scenario { SalaryCurrency = Eur });

        var january = Month(matrix, 1);
        january.Items.Single(i => i.SourceId == SalaryPlan.Value).Amounts.Forecast.Should().BeNull();
        january.Income.Forecast.Should().BeNull();
    }

    [Fact]
    public void Off_plan_payment_without_a_rate_makes_the_off_plan_forecast_unknown_not_zero()
    {
        // Codex review of PR #119: a planned transaction of the scope outside the rows of the month, without a rate, is left out
        // of the forecast movements; «Вне плана» and the month's expense forecast are unknown (RateMissing), never a known 0.
        var matrix = Matrix(new Scenario { OffPlanGiftInEur = true });

        var january = Month(matrix, 1);
        january.OffPlan.Expense.Amounts.Forecast.Should().BeNull();
        january.OffPlan.Expense.Amounts.Unavailable.Forecast.Should().Be(MatrixReason.RateMissing);
        january.Expense.Forecast.Should().BeNull();
        Month(matrix, 2).OffPlan.Expense.Amounts.Forecast.Should().Be(0m, "other months are not affected");
    }

    [Fact]
    public void FreeEnd_of_the_current_month_equals_the_main_page_for_the_applicable_plan_of_the_same_scope_and_currency()
    {
        var scenario = new Scenario();
        var plan = Definition(scenario);
        var monthProjection = Project(scenario, D(12, 1), D(12, 31), plan, general: true);
        var projection = FinancialProjectionService.Project(
            new FinancialPlanView(monthProjection, ReportingScopePolicy.Resolve(PlanScopeKind.SpendableIncluded, Wallets()), true));
        var assigned = GetDailyFinanceQueryHandler.AssignedBudget(projection);
        var daily = DailyFinanceCalculator.Calculate(
            new DailyFinanceInput(projection, monthProjection.Actual, new DailyFinanceTotalBalance(10000m, []))
            {
                AssignedDailyBudget = assigned.Status == DailyAssignedBudgetStatus.Applied && !assigned.Blocking ? assigned.Amount : null,
                AssignedBudget = assigned,
            });

        var matrix = Matrix(scenario, daily: new MatrixDailyInput(daily, false));

        matrix.MainPage.Status.Should().Be(MatrixMainPageStatus.Comparable);
        matrix.MainPage.Month.Should().Be(D(12, 1));
        matrix.MainPage.MatrixFreeEnd.Should().Be(6900m);
        matrix.MainPage.FreeEnd.Should().Be(6900m);
        matrix.MainPage.Matches.Should().BeTrue();
        // The rest for life is a separate metric: the mandatory trajectory without the everyday estimate, capped by B = 2 000.
        matrix.MainPage.AvailableToMonthEnd.Should().Be(2000m);

        // #114: an archived plan is not applied by the main page; the plan is never compared by a manual status.
        Matrix(scenario, daily: new MatrixDailyInput(daily, false), status: "Archived").MainPage.Status.Should().Be(MatrixMainPageStatus.Archived);
        Matrix(scenario, daily: new MatrixDailyInput(null, true)).MainPage.Status.Should().Be(MatrixMainPageStatus.NoPrimaryWallet);
        Matrix(scenario).MainPage.Status.Should().Be(MatrixMainPageStatus.MonthNotCovered);
    }

    [Fact]
    public void Main_page_with_a_legacy_overlap_of_the_current_month_is_a_conflict_not_comparable()
    {
        // #114: two open plans of SpendableIncluded cover December (legacy data) — the main page applies none of them.
        var scenario = new Scenario();
        var plan = Definition(scenario);
        var other = plan with { Id = Guid.NewGuid(), Name = "Старый" };
        var asOf = scenario.AsOf;
        var application = GetFinancialPlanQueryHandler.ApplyOpenPlans([plan, other], PlanScopeKind.SpendableIncluded, D(12, 1), D(12, 31), asOf);
        application.Applicability.Should().ContainSingle().Which.Status.Should().Be(PlanApplicabilityStatus.Conflict);
        application.AssignmentPlans.Should().BeEmpty();

        var monthProjection = Project(scenario, D(12, 1), D(12, 31), plan, general: true) with { PlanApplicability = application.Applicability };
        var projection = FinancialProjectionService.Project(
            new FinancialPlanView(monthProjection, ReportingScopePolicy.Resolve(PlanScopeKind.SpendableIncluded, Wallets()), true));
        var assigned = GetDailyFinanceQueryHandler.AssignedBudget(projection);
        assigned.Status.Should().Be(DailyAssignedBudgetStatus.Conflict);
        var daily = DailyFinanceCalculator.Calculate(
            new DailyFinanceInput(projection, monthProjection.Actual, new DailyFinanceTotalBalance(10000m, []))
            {
                AssignedBudget = assigned,
            });

        var matrix = Matrix(scenario, daily: new MatrixDailyInput(daily, false));

        matrix.MainPage.Status.Should().Be(MatrixMainPageStatus.Conflict);
        matrix.MainPage.Matches.Should().BeNull();
        matrix.MainPage.Reason.Should().Contain("«Старый»");
    }
}
