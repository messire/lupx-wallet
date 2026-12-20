using FluentAssertions;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// Oracles of level U from ADR-0017 §12 on synthetic inputs of the pure <see cref="FinancialPlanCalculator"/>
/// (asOf 2026-12-06, calculation currency USD, scope IncludedInTotal, period December 2026 unless stated).
/// USDT is an ordinary currency with a rate (here the synthetic test rate 1 USDT = 1 USD). The exclusion
/// mechanism (exclusions + Partial) is checked on a currency that has no rate on the date.
/// </summary>
public sealed class FinancialPlanCalculatorTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Rub = new(Guid.NewGuid());
    private static readonly CurrencyId Usdt = new(Guid.NewGuid());
    private static readonly CurrencyId NoRate = new(Guid.NewGuid());
    private static readonly WalletId Main = WalletId.New();
    private static readonly WalletId Other = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly DateOnly AsOf = new(2026, 12, 6);
    private static readonly DateOnly DecFrom = new(2026, 12, 1);
    private static readonly DateOnly DecTo = new(2026, 12, 31);

    private static DateOnly D(int month, int day, int year = 2026) => new(year, month, day);

    // ---- Builders ----

    private static PlanRateTable.Builder RatesBuilder()
    {
        return new PlanRateTable.Builder(Usd, AsOf)
            .WithCode(Usdt, "USDT")
            .WithCode(NoRate, "XTS")
            .WithLatest(Eur, 1.10m, AsOf)
            .WithLatest(Rub, 0.01m, AsOf)
            .WithLatest(Usdt, 1m, AsOf)
            .WithHistorical(Usdt, D(1, 1, 2020), 1m);
    }

    private static PlanOccurrenceInput Occ(
        DateOnly date,
        decimal planned,
        PlanDirection direction = PlanDirection.Expense,
        CurrencyId? currency = null,
        decimal executed = 0m,
        decimal? remaining = null,
        decimal cancelled = 0m,
        decimal overpaid = 0m,
        bool finished = false,
        WalletId? wallet = null,
        bool walletless = false,
        PlanItemStatus status = PlanItemStatus.Expected,
        PlannedTransactionId? planId = null,
        IReadOnlyList<PlanExecutionInput>? executions = null) =>
        new(
            planId ?? PlannedTransactionId.New(),
            date,
            date,
            OperationTypeId.New(),
            direction,
            currency ?? Usd,
            walletless ? null : wallet ?? Main,
            finished,
            status,
            planned,
            executed,
            remaining ?? Math.Max(0m, planned - executed - cancelled),
            cancelled,
            overpaid,
            executions ?? []);

    private static LoanScheduleItemInput LoanItem(
        int position, DateOnly due, decimal original, decimal assigned, decimal executed, decimal remaining,
        PlanItemStatus status = PlanItemStatus.Expected, PlanItemStatus? originalStatus = null) =>
        new(position, due, original, assigned, original - assigned, executed, remaining, 0m, status, originalStatus ?? status);

    private static LoanScheduleInput Loan(
        IReadOnlyList<LoanScheduleItemInput> items,
        decimal unscheduled = 0m, decimal unscheduledPaid = 0m, decimal unscheduledRemaining = 0m, decimal overpaid = 0m,
        LoanId? loanId = null) =>
        new(loanId ?? LoanId.New(), "Кредит", Usd, items, unscheduled, unscheduledPaid, unscheduledRemaining, 0m, overpaid);

    private static PlanAccountInput Account(
        decimal current, AccountId? id = null, WalletId? wallet = null, CurrencyId? currency = null,
        decimal initial = 0m, DateOnly? start = null) =>
        new(id ?? Cash, wallet ?? Main, currency ?? Usd, current, initial, start ?? D(1, 1, 2020));

    private static PlanLedgerOperationInput Op(
        PlanLedgerKind kind, DateOnly date, decimal amount, params PlanPostingInput[] postings) =>
        new(OperationId.New(), kind, date, Usd, amount, kind is PlanLedgerKind.Income or PlanLedgerKind.Expense ? OperationTypeId.New() : null, postings);

    private static PlanPostingInput Posting(decimal amount, AccountId? account = null, WalletId? wallet = null, CurrencyId? currency = null) =>
        new(account ?? Cash, wallet ?? Main, currency ?? Usd, amount);

    private static FinancialPlanInput Input(
        DateOnly? from = null,
        DateOnly? to = null,
        IEnumerable<PlanOccurrenceInput>? occurrences = null,
        IEnumerable<LoanScheduleInput>? loans = null,
        IEnumerable<PlanLedgerOperationInput>? ledger = null,
        IEnumerable<PlanAccountInput>? accounts = null,
        IDictionary<PlanAccountDate, decimal>? closings = null,
        IEnumerable<PlanFundAllocationInput>? funds = null,
        PlanScopeInput? scope = null)
    {
        var accountList = (accounts ?? [Account(0m)]).ToList();
        var f = from ?? DecFrom;
        var t = to ?? DecTo;
        // Closings not given by a test default to the current balance (tests not about history).
        var allClosings = new Dictionary<PlanAccountDate, decimal>(closings ?? new Dictionary<PlanAccountDate, decimal>());
        foreach (var date in FinancialPlanCalculator.RequiredClosingDates(f, t, AsOf))
        {
            foreach (var account in accountList)
            {
                allClosings.TryAdd(new PlanAccountDate(account.AccountId, date), account.CurrentBalance);
            }
        }

        return new FinancialPlanInput(
            AsOf,
            f,
            t,
            scope ?? new PlanScopeInput(PlanScopeKind.IncludedInTotal, new HashSet<WalletId> { Main }, new HashSet<WalletId> { Other }),
            accountList,
            allClosings,
            (occurrences ?? []).ToList(),
            (loans ?? []).ToList(),
            (ledger ?? []).ToList(),
            (funds ?? []).ToList());
    }

    private static FinancialPlanResult Calculate(FinancialPlanInput input, PlanRateTable? rates = null) =>
        FinancialPlanCalculator.Calculate(input, rates ?? RatesBuilder().Build());

    /// <summary>Plans of oracle 1: income 4000 USD 31.12, expense 650 EUR 27.12, expense 800 USDT 02.12, 33000 RUB monthly from 01.01.2027.</summary>
    private static List<PlanOccurrenceInput> DecemberPlans(bool usdtExecuted = false, CurrencyId? expense800Currency = null) =>
    [
        Occ(D(12, 31), 4000m, PlanDirection.Income),
        Occ(D(12, 27), 650m, currency: Eur),
        usdtExecuted
            ? Occ(D(12, 2), 800m, currency: expense800Currency ?? Usdt, executed: 800m, status: PlanItemStatus.Executed,
                executions: [new PlanExecutionInput(OperationId.New(), D(12, 2), 800m, true)])
            : Occ(D(12, 2), 800m, currency: expense800Currency ?? Usdt),
        Occ(D(1, 1, 2027), 33000m, currency: Rub),
        Occ(D(2, 1, 2027), 33000m, currency: Rub),
    ];

    private static LoanScheduleInput DecemberLoan() => Loan([LoanItem(1, D(12, 17), 300m, 300m, 0m, 300m)]);

    private static void IdentityHolds(PlanScheduleTotals t)
    {
        (t.AssignedIncome + t.OverpaidIncome).Should().Be(t.ExecutedIncome + t.RemainingIncome + t.CancelledIncome);
        (t.AssignedExpense + t.OverpaidExpense).Should().Be(t.ExecutedExpense + t.RemainingExpense + t.CancelledExpense);
    }

    // ---- Oracle 1: December 4000 / 1815 / +2185 ----

    [Fact]
    public void Oracle1_december_active_plan_is_4000_income_1815_expense_and_net_2185()
    {
        var result = Calculate(Input(occurrences: DecemberPlans(), loans: [DecemberLoan()]));

        var schedule = result.Totals.Schedule;
        schedule.ActiveIncome.Should().Be(4000m);
        schedule.ActiveExpense.Should().Be(1815m); // 715 + 800 + 300
        schedule.NetPlannedFlow.Should().Be(2185m);
        schedule.AssignedExpense.Should().Be(1815m);
        IdentityHolds(schedule);
        result.Totals.StatusOf(PlanMetric.Schedule).Should().Be(PlanCoverageStatus.Complete);
        result.Exclusions.Should().BeEmpty();
        result.Timeframe.Should().Be(PlanTimeframe.Current);
    }

    [Fact]
    public void Oracle1_ruble_plan_is_only_in_january_330()
    {
        var result = Calculate(Input(to: D(1, 31, 2027), occurrences: DecemberPlans(), loans: [DecemberLoan()]));

        result.Months.Select(m => m.Month).Should().Equal("2026-12", "2027-01");
        result.Months[0].Totals.Schedule.ActiveExpense.Should().Be(1815m);
        result.Months[1].Totals.Schedule.ActiveExpense.Should().Be(330m);
        result.Months[1].Timeframe.Should().Be(PlanTimeframe.Future);
        result.Totals.Schedule.ActiveExpense.Should().Be(2145m);
    }

    [Fact]
    public void Sum_of_items_equals_aggregates()
    {
        var result = Calculate(Input(to: D(1, 31, 2027), occurrences: DecemberPlans(), loans: [DecemberLoan()]));

        var dated = result.Scheduled.Items.Where(i => i.SourceType != PlanScheduleSourceType.LoanUnscheduled && i.ScopeMembership == PlanScopeMembership.InScope).ToList();
        dated.Where(i => i.Direction == PlanDirection.Expense).Sum(i => i.Assigned.ConvertedAmount!.Value)
            .Should().Be(result.Totals.Schedule.AssignedExpense);
        dated.Where(i => i.Direction == PlanDirection.Income).Sum(i => i.Remaining.ConvertedAmount!.Value)
            .Should().Be(result.Totals.Schedule.RemainingIncome);
        result.Months.Sum(m => m.Totals.Schedule.AssignedExpense).Should().Be(result.Totals.Schedule.AssignedExpense);
        result.Months.Sum(m => m.Totals.Forecast.Expense).Should().Be(result.Totals.Forecast.Expense);
        result.Forecast.Movements.Where(m => m.Direction == PlanDirection.Expense).Sum(m => m.Amount.ConvertedAmount!.Value)
            .Should().Be(result.Totals.Forecast.Expense);
    }

    // ---- Oracle 2: 800 executed → remaining 1015, forecast +4000 −1015 ----

    [Fact]
    public void Oracle2_executed_800_leaves_1015_remaining_and_forecast_expense_1015()
    {
        var result = Calculate(Input(occurrences: DecemberPlans(usdtExecuted: true), loans: [DecemberLoan()]));

        var schedule = result.Totals.Schedule;
        schedule.ActiveExpense.Should().Be(1815m);
        schedule.ExecutedExpense.Should().Be(800m);
        schedule.RemainingExpense.Should().Be(1015m);
        result.Totals.Forecast.Income.Should().Be(4000m);
        result.Totals.Forecast.Expense.Should().Be(1015m);
        IdentityHolds(schedule);
    }

    [Fact]
    public void Unexecuted_overdue_item_is_carried_to_asOf_exactly_once()
    {
        var result = Calculate(Input(occurrences: DecemberPlans(), loans: [DecemberLoan()]));

        var usdt = result.Forecast.Movements.Where(m => m.EffectiveDate == D(12, 2)).ToList();
        usdt.Should().ContainSingle();
        usdt[0].ProjectionDate.Should().Be(AsOf);
        usdt[0].IsOverdue.Should().BeTrue();
        result.Totals.Forecast.Expense.Should().Be(1815m);
        result.Totals.Forecast.CarriedOverdueExpense.Should().Be(800m);
        result.Totals.Schedule.OverdueExpense.Should().Be(800m);
    }

    // ---- Currency without a rate → exclusion with the source amount, Partial ----

    [Fact]
    public void Currency_without_rate_is_excluded_with_source_amount_and_schedule_is_partial()
    {
        var plans = DecemberPlans(expense800Currency: NoRate);
        var result = Calculate(Input(occurrences: plans, loans: [DecemberLoan()]));

        result.Totals.Schedule.ActiveExpense.Should().Be(1015m);
        result.Totals.StatusOf(PlanMetric.Schedule).Should().Be(PlanCoverageStatus.Partial);
        result.Totals.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Partial);
        var exclusion = result.Exclusions.Should().ContainSingle().Subject;
        exclusion.Amount.Should().Be(800m);
        exclusion.CurrencyId.Should().Be(NoRate);
        exclusion.Item.SourceType.Should().Be(PlanExclusionSource.PlannedOccurrence);
        exclusion.Item.PlannedTransactionId.Should().Be(plans[2].PlannedTransactionId);
        exclusion.Reason.Should().Be("Курс валюты XTS недоступен.");
        // #142: the exclusion names every metric of the period it leaves incomplete — the forecast and, through it, the balances.
        exclusion.Metrics.Should().Equal(PlanMetric.Schedule, PlanMetric.Forecast, PlanMetric.CashBalance, PlanMetric.FreeBalance);
        result.Scheduled.Items.Single(i => i.CurrencyId == NoRate).Assigned.ConvertedAmount.Should().BeNull();
        result.Totals.Forecast.Expense.Should().Be(1015m);
    }

    // ---- Oracles 4–6: one occurrence ----

    [Fact]
    public void Oracle4_plan_100_executed_40_remaining_60()
    {
        var result = Calculate(Input(occurrences:
        [
            Occ(D(12, 10), 100m, executed: 40m, status: PlanItemStatus.PartiallyExecuted,
                executions: [new PlanExecutionInput(OperationId.New(), D(11, 28), 40m, true)]),
        ]));

        var item = result.Scheduled.Items.Single();
        item.Assigned.ConvertedAmount.Should().Be(100m);
        item.Executed.ConvertedAmount.Should().Be(40m);
        item.Remaining.ConvertedAmount.Should().Be(60m);
        item.Executions.Should().ContainSingle().Which.OperationDate.Should().Be(D(11, 28));
        result.Totals.Schedule.AssignedExpense.Should().Be(100m);
        result.Totals.Schedule.ExecutedExpense.Should().Be(40m);
        result.Totals.Schedule.RemainingExpense.Should().Be(60m);
        result.Totals.Forecast.Expense.Should().Be(60m);
    }

    [Fact]
    public void Oracle5_finished_after_40_cancels_60()
    {
        var result = Calculate(Input(occurrences:
        [
            Occ(D(12, 3), 100m, executed: 40m, cancelled: 60m, finished: true, status: PlanItemStatus.PartiallyExecuted),
        ]));

        var schedule = result.Totals.Schedule;
        schedule.AssignedExpense.Should().Be(100m);
        schedule.ExecutedExpense.Should().Be(40m);
        schedule.CancelledExpense.Should().Be(60m);
        schedule.RemainingExpense.Should().Be(0m);
        schedule.ActiveExpense.Should().Be(40m);
        result.Totals.Forecast.Expense.Should().Be(0m);
        result.Assumptions.Should().Contain(a => a.Contains("завершённых планов"));
    }

    [Fact]
    public void Oracle6_execution_120_on_plan_100_is_overpaid_20()
    {
        var result = Calculate(Input(occurrences:
        [
            Occ(D(12, 3), 100m, executed: 120m, remaining: 0m, overpaid: 20m, status: PlanItemStatus.Executed),
        ]));

        var schedule = result.Totals.Schedule;
        schedule.OverpaidExpense.Should().Be(20m);
        schedule.RemainingExpense.Should().Be(0m);
        (schedule.AssignedExpense + schedule.OverpaidExpense).Should().Be(120m);
        IdentityHolds(schedule);
    }

    [Fact]
    public void Owner_amounts_breaking_the_identity_are_rejected()
    {
        var act = () => Calculate(Input(occurrences: [Occ(D(12, 3), 100m, executed: 40m, remaining: 50m)]));

        act.Should().Throw<ArgumentException>().WithMessage("*assigned + overpaid*");
    }

    // ---- Oracles 7–10: loans ----

    [Fact]
    public void Oracle7_loan_1000_schedule_2x700_paid_1000_keeps_the_identity()
    {
        var result = Calculate(Input(loans:
        [
            Loan([
                LoanItem(1, D(12, 10), 700m, 700m, 700m, 0m, PlanItemStatus.Paid),
                LoanItem(2, D(12, 20), 700m, 300m, 300m, 0m, PlanItemStatus.Paid, PlanItemStatus.Partial),
            ]),
        ]));

        var second = result.Scheduled.Items.Single(i => i.Position == 2);
        second.OriginalAmount.ConvertedAmount.Should().Be(700m);
        second.Assigned.ConvertedAmount.Should().Be(300m);
        second.OverLimit.ConvertedAmount.Should().Be(400m);
        second.Status.Should().Be(PlanItemStatus.Paid);
        second.OriginalStatus.Should().Be(PlanItemStatus.Partial);
        var schedule = result.Totals.Schedule;
        schedule.AssignedExpense.Should().Be(1000m);
        schedule.ExecutedExpense.Should().Be(1000m);
        schedule.ActiveExpense.Should().Be(1000m);
        schedule.LoanOverLimit.Should().Be(400m);
        IdentityHolds(schedule);
    }

    [Fact]
    public void Oracle8_loan_2x700_paid_700_expects_300_with_400_over_limit()
    {
        var result = Calculate(Input(loans:
        [
            Loan([
                LoanItem(1, D(12, 3), 700m, 700m, 700m, 0m, PlanItemStatus.Paid),
                LoanItem(2, D(12, 20), 700m, 300m, 0m, 300m),
            ]),
        ]));

        var second = result.Scheduled.Items.Single(i => i.Position == 2);
        second.Remaining.ConvertedAmount.Should().Be(300m);
        second.OverLimit.ConvertedAmount.Should().Be(400m);
        result.Totals.Schedule.RemainingExpense.Should().Be(300m);
        result.Totals.Forecast.Expense.Should().Be(300m);
    }

    [Fact]
    public void Oracle9_schedule_700_of_loan_1000_leaves_undated_300_and_partial_forecast()
    {
        var result = Calculate(Input(loans:
        [
            Loan([LoanItem(1, D(12, 20), 700m, 700m, 0m, 700m)], unscheduled: 300m, unscheduledRemaining: 300m),
        ]));

        var undated = result.Scheduled.Items.Single(i => i.SourceType == PlanScheduleSourceType.LoanUnscheduled);
        undated.Assigned.ConvertedAmount.Should().Be(300m);
        undated.Remaining.ConvertedAmount.Should().Be(300m);
        undated.EffectiveDate.Should().BeNull();
        undated.ProjectionDate.Should().BeNull();
        result.Scheduled.UndatedLoanObligations.Should().ContainSingle().Which.UnscheduledRemaining.ConvertedAmount.Should().Be(300m);
        result.Totals.Schedule.AssignedExpense.Should().Be(700m);
        result.Totals.Forecast.Expense.Should().Be(700m);
        result.Totals.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Partial);
    }

    [Fact]
    public void Oracle10_schedule_700_paid_850_leaves_150_undated()
    {
        var result = Calculate(Input(loans:
        [
            Loan([LoanItem(1, D(12, 2), 700m, 700m, 700m, 0m, PlanItemStatus.Paid)],
                unscheduled: 300m, unscheduledPaid: 150m, unscheduledRemaining: 150m),
        ]));

        result.Scheduled.Items.Single(i => i.Position == 1).Executed.ConvertedAmount.Should().Be(700m);
        var undated = result.Scheduled.Items.Single(i => i.SourceType == PlanScheduleSourceType.LoanUnscheduled);
        undated.Assigned.ConvertedAmount.Should().Be(300m);
        undated.Executed.ConvertedAmount.Should().Be(150m);
        undated.Remaining.ConvertedAmount.Should().Be(150m);
    }

    // ---- Oracle 12: bridge of balances across asOf ----

    [Fact]
    public void Oracle12_bridge_of_balances_shows_revaluation_between_historical_start_and_latest_now()
    {
        var eurAccount = AccountId.New();
        var expense = new PlanLedgerOperationInput(
            OperationId.New(), PlanLedgerKind.Expense, D(12, 3), Eur, 100m, OperationTypeId.New(),
            [new PlanPostingInput(eurAccount, Main, Eur, -100m)]);
        var rates = new PlanRateTable.Builder(Usd, AsOf)
            .WithLatest(Eur, 1.20m, AsOf)
            .WithHistorical(Eur, D(11, 30), 1.10m)
            .WithHistorical(Eur, AsOf, 1.20m)
            .Build();

        var result = Calculate(
            Input(
                occurrences: [Occ(D(12, 20), 100m, currency: Eur)],
                ledger: [expense],
                accounts: [Account(900m, eurAccount, currency: Eur)],
                closings: new Dictionary<PlanAccountDate, decimal>
                {
                    [new(eurAccount, D(11, 30))] = 1000m,
                    [new(eurAccount, AsOf)] = 900m,
                }),
            rates);

        var balances = result.Totals.Balances;
        balances.CashStart.Should().Be(1100m);
        result.Totals.Actual.ExpenseHistorical.Should().Be(110m);
        result.Reconciliation!.Lines.Should().ContainSingle(l => l.Kind == PlanReconciliationKind.Revaluation)
            .Which.Amount.Should().Be(90m);
        result.Position.Cash.Should().Be(1080m);
        result.Totals.Forecast.Expense.Should().Be(120m);
        balances.CashEnd.Should().Be(960m);
        result.Totals.Actual.Expense.Should().Be(120m);
        result.Totals.Forecast.ExpectedExpense.Should().Be(240m);
        balances.OtherCashChanges.Should().Be(90m);
        (balances.CashStart + result.Totals.Actual.IncomeHistorical - result.Totals.Actual.ExpenseHistorical
            + balances.OtherCashChanges + result.Totals.Forecast.Income - result.Totals.Forecast.Expense)
            .Should().Be(balances.CashEnd);
        balances.StartBasis.Should().Be(PlanBalanceBasis.HistoricalClose);
        balances.EndBasis.Should().Be(PlanBalanceBasis.ProjectedClose);
    }

    // ---- Oracle 17: history 1000 → 1230 ----

    [Fact]
    public void Oracle17_past_month_reconciles_1000_to_1230_with_new_account_and_adjustment()
    {
        var newAccount = AccountId.New();
        var ledger = new[]
        {
            Op(PlanLedgerKind.Income, D(11, 5), 100m, Posting(100m)),
            Op(PlanLedgerKind.Expense, D(11, 12), 50m, Posting(-50m)),
            Op(PlanLedgerKind.DeltaAdjustment, D(11, 15), -20m, Posting(-20m)),
            Op(PlanLedgerKind.Transfer, D(11, 20), 30m, Posting(-30m), Posting(30m, newAccount)),
        };

        var result = Calculate(Input(
            from: D(11, 1),
            to: D(11, 30),
            ledger: ledger,
            accounts: [Account(1000m), Account(230m, newAccount, initial: 200m, start: D(11, 10))],
            closings: new Dictionary<PlanAccountDate, decimal>
            {
                [new(Cash, D(10, 31))] = 1000m,
                [new(Cash, D(11, 30))] = 1000m,
                [new(newAccount, D(11, 30))] = 230m,
            }));

        result.Timeframe.Should().Be(PlanTimeframe.Past);
        var balances = result.Totals.Balances;
        balances.CashStart.Should().Be(1000m);
        balances.CashEnd.Should().Be(1230m);
        balances.OtherCashChanges.Should().Be(180m);
        balances.ReservedEnd.Should().BeNull();
        balances.FreeEnd.Should().BeNull();
        result.Totals.Actual.IncomeHistorical.Should().Be(100m);
        result.Totals.Actual.ExpenseHistorical.Should().Be(50m);
        var lines = result.Reconciliation!.Lines;
        lines.Single(l => l.Kind == PlanReconciliationKind.OpeningBalancesOfNewAccounts).Amount.Should().Be(200m);
        lines.Single(l => l.Kind == PlanReconciliationKind.DeltaAdjustments).Amount.Should().Be(-20m);
        lines.Single(l => l.Kind == PlanReconciliationKind.TransferConversionDifference).Amount.Should().Be(0m);
        lines.Sum(l => l.Amount).Should().Be(180m);
        lines.Should().NotContain(l => l.Kind == PlanReconciliationKind.Unexplained);
        result.Reconciliation.Closing.Should().Be(
            result.Reconciliation.Opening + result.Reconciliation.Income - result.Reconciliation.Expense + lines.Sum(l => l.Amount));
        result.Totals.StatusOf(PlanMetric.ReservedBalance).Should().Be(PlanCoverageStatus.Unavailable);
        result.Totals.StatusOf(PlanMetric.FreeBalance).Should().Be(PlanCoverageStatus.Unavailable);
        result.Forecast.Days.Should().BeEmpty();
        result.Forecast.StartDate.Should().BeNull();
    }

    [Fact]
    public void Transfer_across_scope_is_a_separate_line_not_income()
    {
        var outside = AccountId.New();
        var result = Calculate(Input(
            from: D(11, 1),
            to: D(11, 30),
            ledger: [Op(PlanLedgerKind.Transfer, D(11, 20), 30m, Posting(-30m, outside, Other), Posting(30m))],
            accounts: [Account(130m), Account(0m, outside, Other)],
            closings: new Dictionary<PlanAccountDate, decimal> { [new(Cash, D(10, 31))] = 100m }));

        result.Totals.Actual.IncomeHistorical.Should().Be(0m);
        result.Reconciliation!.Lines.Single(l => l.Kind == PlanReconciliationKind.TransfersAcrossScope).Amount.Should().Be(30m);
        result.Totals.Balances.CashEnd.Should().Be(130m);
    }

    // ---- Issue #120: a transfer fee is part of the transfer, not a category expense ----

    [Fact]
    public void Transfer_with_fee_between_two_included_accounts_lowers_cash_by_the_fee_once()
    {
        var savings = AccountId.New();
        var result = Calculate(Input(
            from: D(11, 1),
            to: D(11, 30),
            ledger: [Op(PlanLedgerKind.Transfer, D(11, 20), 102m, Posting(-102m), Posting(100m, savings))],
            accounts: [Account(898m), Account(100m, savings)],
            closings: new Dictionary<PlanAccountDate, decimal>
            {
                [new(Cash, D(10, 31))] = 1000m,
                [new(savings, D(10, 31))] = 0m,
                [new(Cash, D(11, 30))] = 898m,
                [new(savings, D(11, 30))] = 100m,
            }));

        result.Totals.Balances.CashStart.Should().Be(1000m);
        result.Totals.Balances.CashEnd.Should().Be(998m, "two included accounts: the total falls by F exactly");
        result.Totals.Actual.IncomeHistorical.Should().Be(0m);
        result.Totals.Actual.ExpenseHistorical.Should().Be(0m, "the fee is not a category expense");
        var lines = result.Reconciliation!.Lines;
        lines.Single(l => l.Kind == PlanReconciliationKind.TransferConversionDifference).Amount.Should().Be(-2m);
        lines.Should().NotContain(l => l.Kind == PlanReconciliationKind.Unexplained);
        result.Reconciliation.Closing.Should().Be(
            result.Reconciliation.Opening + result.Reconciliation.Income - result.Reconciliation.Expense + lines.Sum(l => l.Amount));
    }

    [Fact]
    public void Transfer_with_fee_from_the_only_included_account_shows_its_net_movement_without_deducting_the_fee_again()
    {
        var outside = AccountId.New();
        var result = Calculate(Input(
            from: D(11, 1),
            to: D(11, 30),
            ledger: [Op(PlanLedgerKind.Transfer, D(11, 20), 102m, Posting(-102m), Posting(100m, outside, Other))],
            accounts: [Account(898m), Account(100m, outside, Other)],
            closings: new Dictionary<PlanAccountDate, decimal> { [new(Cash, D(10, 31))] = 1000m }));

        result.Totals.Actual.ExpenseHistorical.Should().Be(0m);
        result.Reconciliation!.Lines.Single(l => l.Kind == PlanReconciliationKind.TransfersAcrossScope).Amount.Should().Be(-102m);
        result.Totals.Balances.CashEnd.Should().Be(898m);
    }

    // ---- Oracle 18: expected totals 1815 / cashEnd 4185 ----

    [Fact]
    public void Oracle18_expected_expense_1815_and_cash_end_4185()
    {
        var result = Calculate(Input(
            occurrences: DecemberPlans(usdtExecuted: true),
            loans: [DecemberLoan()],
            ledger: [Op(PlanLedgerKind.Expense, D(12, 2), 800m, Posting(-800m))],
            accounts: [Account(1200m)]));

        result.Totals.Actual.Expense.Should().Be(800m);
        result.Totals.Forecast.Expense.Should().Be(1015m);
        result.Totals.Forecast.Income.Should().Be(4000m);
        result.Position.Cash.Should().Be(1200m);
        result.Totals.Forecast.ExpectedExpense.Should().Be(1815m);
        result.Totals.Forecast.ExpectedIncome.Should().Be(4000m);
        result.Totals.Balances.CashEnd.Should().Be(4185m);
    }

    // ---- Oracle 19: old overdue (no overdue window, decision of 2026-12-06) ----

    [Fact]
    public void Oracle19_old_planned_overdue_and_old_loan_item_are_both_carried_to_asOf_once()
    {
        var result = Calculate(Input(
            occurrences: [Occ(AsOf.AddDays(-400), 50m)],
            loans: [Loan([LoanItem(1, AsOf.AddDays(-500), 70m, 70m, 0m, 70m)])],
            accounts: [Account(1000m)]));

        result.Totals.Forecast.Expense.Should().Be(120m);
        result.Totals.Forecast.ExpectedExpense.Should().Be(120m);
        result.Totals.Forecast.CarriedOverdueExpense.Should().Be(120m);
        result.Totals.Balances.CashEnd.Should().Be(880m);
        result.Forecast.Movements.Should().HaveCount(2).And.OnlyContain(m => m.ProjectionDate == AsOf && m.IsOverdue);
        result.Forecast.Days.Should().ContainSingle().Which.Outflow.Should().Be(120m, "carried exactly once, on asOf");
        result.Totals.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Complete);
        // The old occurrence is not in the schedule of December (its month is not in the period).
        result.Totals.Schedule.AssignedExpense.Should().Be(0m);
    }

    [Fact]
    public void Old_overdue_outside_the_scope_is_not_in_the_forecast()
    {
        var result = Calculate(Input(occurrences: [Occ(AsOf.AddDays(-400), 50m, wallet: Other)], accounts: [Account(1000m)]));

        result.Forecast.Movements.Should().BeEmpty();
        result.Totals.Forecast.Expense.Should().Be(0m);
        result.Totals.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Complete);
    }

    // ---- Trajectory: intermediate minus with a positive end ----

    [Fact]
    public void Intermediate_negative_balance_is_found_even_when_the_end_is_positive()
    {
        var result = Calculate(Input(
            occurrences: [Occ(D(12, 10), 300m), Occ(D(12, 20), 1000m, PlanDirection.Income)],
            accounts: [Account(100m)]));

        var balances = result.Totals.Balances;
        balances.CashEnd.Should().Be(800m);
        balances.MinCash.Should().Be(new PlanDatedAmount(-200m, D(12, 10)));
        balances.FirstNegativeCashDate.Should().Be(D(12, 10));
        result.Forecast.Days.Select(d => d.Date).Should().Equal(AsOf, D(12, 10), D(12, 20));
        result.Forecast.Days.Select(d => d.CashClose).Should().Equal(100m, -200m, 800m);
        result.Forecast.Days[1].IsCashNegative.Should().BeTrue();
    }

    // ---- Adjacent months meet at their borders ----

    [Fact]
    public void Adjacent_months_meet_at_borders_and_future_month_starts_from_projected_close()
    {
        var result = Calculate(Input(
            from: D(11, 1),
            to: D(2, 28, 2027),
            occurrences: [Occ(D(12, 10), 300m), Occ(D(1, 15, 2027), 500m, PlanDirection.Income), Occ(D(2, 3, 2027), 50m)],
            ledger: [Op(PlanLedgerKind.Income, D(11, 20), 100m, Posting(100m))],
            accounts: [Account(1000m)],
            closings: new Dictionary<PlanAccountDate, decimal> { [new(Cash, D(10, 31))] = 900m }));

        result.Months.Select(m => m.Timeframe).Should().Equal(PlanTimeframe.Past, PlanTimeframe.Current, PlanTimeframe.Future, PlanTimeframe.Future);
        for (var i = 1; i < result.Months.Count; i++)
        {
            result.Months[i].Totals.Balances.CashStart.Should().Be(result.Months[i - 1].Totals.Balances.CashEnd);
        }

        result.Months[0].Totals.Balances.CashStart.Should().Be(900m);
        result.Months[2].Totals.Balances.StartBasis.Should().Be(PlanBalanceBasis.ProjectedClose);
        result.Months[2].Totals.Balances.CashStart.Should().Be(700m); // 1000 − 300
        result.Months[3].Totals.Balances.CashEnd.Should().Be(1150m);
        result.Totals.Balances.CashStart.Should().Be(result.Months[0].Totals.Balances.CashStart);
        result.Totals.Balances.CashEnd.Should().Be(result.Months[^1].Totals.Balances.CashEnd);
        result.Months.Sum(m => m.Totals.Actual.Income).Should().Be(result.Totals.Actual.Income);
    }

    // ---- Scope ----

    [Fact]
    public void Wallets_scope_keeps_unassigned_and_outside_plans_out_of_the_trajectory()
    {
        var scope = new PlanScopeInput(PlanScopeKind.Wallets, new HashSet<WalletId> { Main }, new HashSet<WalletId> { Other });
        var result = Calculate(Input(
            occurrences: [Occ(D(12, 10), 100m), Occ(D(12, 11), 40m, walletless: true), Occ(D(12, 12), 25m, wallet: Other)],
            loans: [DecemberLoan()],
            accounts: [Account(1000m)],
            scope: scope));

        result.Totals.Schedule.AssignedExpense.Should().Be(100m);
        result.Scheduled.Unassigned.AssignedExpense.Should().Be(340m);
        result.Scheduled.OutsideScope.AssignedExpense.Should().Be(25m);
        result.Totals.Forecast.Expense.Should().Be(100m);
        result.Totals.StatusOf(PlanMetric.Forecast).Should().Be(PlanCoverageStatus.Partial);
    }

    // ---- Reserves (§7): conservative free in the base mode ----

    [Fact]
    public void Ordinary_expense_does_not_touch_the_reserve()
    {
        var result = Calculate(Input(
            occurrences: [Occ(D(12, 20), 200m)],
            accounts: [Account(1000m)],
            funds: [new PlanFundAllocationInput(FundId.New(), Cash, 400m, null)]));

        result.Position.Should().Be(new PlanPosition(AsOf, 1000m, 400m, 600m));
        var balances = result.Totals.Balances;
        balances.CashEnd.Should().Be(800m);
        balances.ReservedEnd.Should().Be(400m);
        balances.FreeEnd.Should().Be(400m);
        result.Forecast.Movements.Single().ReserveRelease.Should().Be(PlanReserveReleaseStatus.NotLinked);
        result.ReserveNotReleasedAssumption.Should().BeFalse();
    }

    [Fact]
    public void Loan_payment_with_linked_fund_assumes_the_reserve_is_not_released()
    {
        var loan = Loan([LoanItem(1, D(12, 20), 200m, 200m, 0m, 200m)]);
        var result = Calculate(Input(
            loans: [loan],
            accounts: [Account(1000m)],
            funds: [new PlanFundAllocationInput(FundId.New(), Cash, 400m, loan.LoanId)]));

        var balances = result.Totals.Balances;
        balances.CashEnd.Should().Be(800m);
        balances.ReservedEnd.Should().Be(400m);
        balances.FreeEnd.Should().Be(400m);
        result.Forecast.Movements.Single().ReserveRelease.Should().Be(PlanReserveReleaseStatus.UnknownSource);
        result.ReserveNotReleasedAssumption.Should().BeTrue();
        result.Totals.StatusOf(PlanMetric.FreeBalance).Should().Be(PlanCoverageStatus.Partial);
    }

    // ---- Oracles 15–16: sequential release function (only U) ----

    [Fact]
    public void Oracle15_confirmed_expense_200_from_fund_gives_800_200_600()
    {
        var fund = FundId.New();
        var simulation = ReserveReleaseSimulator.Simulate(
            [new ReserveAllocationState(fund, Cash, new DateTime(2026, 1, 1), 400m)],
            [new ReserveReleaseRequest("p1", D(12, 20), Cash, 200m, [fund])]);

        var cash = 1000m - 200m;
        simulation.Outcomes.Single().Released.Should().Be(200m);
        simulation.RemainingReserved.Should().Be(200m);
        cash.Should().Be(800m);
        (cash - simulation.RemainingReserved).Should().Be(600m);
    }

    [Fact]
    public void Oracle16_reserve_400_and_payments_300_and_300_release_300_then_100()
    {
        var fund = FundId.New();
        var simulation = ReserveReleaseSimulator.Simulate(
            [new ReserveAllocationState(fund, Cash, new DateTime(2026, 1, 1), 400m)],
            [
                new ReserveReleaseRequest("second", D(12, 25), Cash, 300m, [fund]),
                new ReserveReleaseRequest("first", D(12, 10), Cash, 300m, [fund]),
            ]);

        simulation.Outcomes.Select(o => (o.Key, o.Released)).Should().Equal(("first", 300m), ("second", 100m));
        simulation.Outcomes.Sum(o => o.Released).Should().Be(400m);
        simulation.RemainingReserved.Should().Be(0m);
    }

    [Fact]
    public void Several_funds_are_released_oldest_first_and_only_on_the_debited_account()
    {
        var older = FundId.New();
        var newer = FundId.New();
        var otherAccount = AccountId.New();
        var simulation = ReserveReleaseSimulator.Simulate(
            [
                new ReserveAllocationState(newer, Cash, new DateTime(2026, 6, 1), 400m),
                new ReserveAllocationState(older, Cash, new DateTime(2026, 1, 1), 100m),
                new ReserveAllocationState(older, otherAccount, new DateTime(2026, 1, 1), 500m),
            ],
            [new ReserveReleaseRequest("p", D(12, 10), Cash, 300m, [newer, older])]);

        simulation.Outcomes.Single().Releases.Should().Equal(
            new ReserveRelease(older, Cash, 100m),
            new ReserveRelease(newer, Cash, 200m));
        simulation.RemainingAllocations.Single(a => a.AccountId == otherAccount).Amount.Should().Be(500m);
    }

    [Fact]
    public void Required_closing_dates_cover_month_borders_up_to_asOf()
    {
        FinancialPlanCalculator.RequiredClosingDates(D(11, 1), D(1, 31, 2027), AsOf)
            .Should().Equal(D(10, 31), D(11, 30), AsOf);
    }

    // ---- Ревью #58, R1: последняя котировка новее истории и отличается от неё ----

    [Fact]
    public void Bridge_converges_with_cash_now_when_the_latest_quote_differs_from_the_history_on_asOf()
    {
        var eurAccount = AccountId.New();
        var expense = new PlanLedgerOperationInput(
            OperationId.New(), PlanLedgerKind.Expense, D(12, 3), Eur, 100m, OperationTypeId.New(),
            [new PlanPostingInput(eurAccount, Main, Eur, -100m)]);
        // История отстаёт (последняя дата — 05.12, 1.20), котировка на asOf — 1.25.
        var rates = new PlanRateTable.Builder(Usd, AsOf)
            .WithLatest(Eur, 1.25m, AsOf)
            .WithHistorical(Eur, D(11, 30), 1.10m)
            .WithHistorical(Eur, D(12, 5), 1.20m)
            .Build();

        var result = Calculate(
            Input(
                ledger: [expense],
                accounts: [Account(900m, eurAccount, currency: Eur)],
                closings: new Dictionary<PlanAccountDate, decimal>
                {
                    [new(eurAccount, D(11, 30))] = 1000m,
                    [new(eurAccount, AsOf)] = 900m,
                }),
            rates);

        var balances = result.Totals.Balances;
        result.Position.Cash.Should().Be(1125m);
        balances.CashStart.Should().Be(1100m);
        result.Totals.Actual.ExpenseHistorical.Should().Be(110m);
        result.Reconciliation!.Closing.Should().Be(result.Position.Cash, "закрытие asOf в сверке — по тому же курсу, что cashNow");
        result.Reconciliation.Lines.Should().ContainSingle(l => l.Kind == PlanReconciliationKind.Revaluation)
            .Which.Amount.Should().Be(135m, "1125 − 1100 + 110: разница баз видна строкой переоценки");
        result.Reconciliation.Lines.Should().NotContain(l => l.Kind == PlanReconciliationKind.Unexplained);
        (balances.CashStart + result.Totals.Actual.IncomeHistorical - result.Totals.Actual.ExpenseHistorical + balances.OtherCashChanges)
            .Should().Be(result.Position.Cash, "мост остатков текущего периода сходится с cashNow");
        balances.CashEnd.Should().Be(result.Position.Cash);
        result.Months.Single().Totals.Balances.OtherCashChanges.Should().Be(135m);
    }

    // ---- Ревью #58, N2: сумма исключения по метрике ----

    [Fact]
    public void Exclusion_of_a_partly_executed_occurrence_carries_the_assigned_amount_for_schedule_and_the_remaining_for_forecast()
    {
        var occurrence = Occ(D(12, 20), 800m, currency: NoRate, executed: 500m);

        var result = Calculate(Input(occurrences: [occurrence]));

        result.Exclusions.Should().HaveCount(2);
        result.Exclusions.Single(e => e.Metrics.Contains(PlanMetric.Schedule))
            .Should().Match<PlanExclusion>(e => e.Amount == 800m && e.Metrics.Count == 1);
        result.Exclusions.Single(e => e.Metrics.Contains(PlanMetric.Forecast))
            .Should().Match<PlanExclusion>(e => e.Amount == 300m && !e.Metrics.Contains(PlanMetric.Schedule));
    }

    // ---- Ревью #58, UX-02: короткие подписи без служебных ссылок ----

    [Fact]
    public void Assumptions_and_coverage_reasons_are_short_labels_without_adr_references()
    {
        var loanId = LoanId.New();
        var result = Calculate(
            Input(
                from: D(11, 1),
                occurrences: [Occ(D(12, 20), 100m, currency: NoRate), Occ(D(12, 21), 50m, walletless: true, finished: true, executed: 50m)],
                loans: [Loan([LoanItem(1, D(12, 20), 100m, 100m, 0m, 100m)], unscheduled: 50m, unscheduledRemaining: 50m, loanId: loanId)],
                accounts: [Account(1000m), Account(10m, AccountId.New(), currency: NoRate)],
                funds: [new PlanFundAllocationInput(FundId.New(), Cash, 100m, loanId)],
                scope: new PlanScopeInput(PlanScopeKind.Wallets, new HashSet<WalletId> { Main }, new HashSet<WalletId> { Other })));

        var texts = result.Assumptions
            .Concat(result.Months.Select(m => m.Totals).Append(result.Totals).SelectMany(t => t.Coverage).SelectMany(c => c.Reasons))
            .Distinct()
            .ToList();
        texts.Should().NotBeEmpty();
        texts.Should().OnlyContain(t => !t.Contains("ADR") && !t.Contains('§') && !t.Contains("exclusions"));
        texts.Should().OnlyContain(t => t.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 8, "подпись — не больше 8 слов");
    }
    // ---- Ревью PR #63 (Codex): coverage остатков учитывает траекторию от asOf до конца сегмента ----

    [Fact]
    public void Movement_without_rate_before_a_future_segment_makes_its_carried_balances_partial()
    {
        // Расход без курса 20.12 (между asOf и началом января) не входит в прогноз января,
        // но сдвигает перенесённые остатки января — coverage остатков января не может быть Complete.
        var result = Calculate(Input(
            from: D(1, 1, 2027),
            to: D(1, 31, 2027),
            occurrences: [Occ(D(12, 20), 100m, currency: NoRate), Occ(D(1, 10, 2027), 50m)],
            accounts: [Account(1000m)]));

        var january = result.Months.Single().Totals;
        january.Coverage.Single(c => c.Metric == PlanMetric.Forecast).Status.Should().Be(PlanCoverageStatus.Complete);
        january.Coverage.Single(c => c.Metric == PlanMetric.CashBalance).Status.Should().Be(PlanCoverageStatus.Partial);
        january.Coverage.Single(c => c.Metric == PlanMetric.FreeBalance).Status.Should().Be(PlanCoverageStatus.Partial);
        result.Totals.Coverage.Single(c => c.Metric == PlanMetric.CashBalance).Status.Should().Be(PlanCoverageStatus.Partial);
    }

    [Fact]
    public void Overdue_occurrence_before_the_period_carries_its_operation_type_on_the_forecast_movement()
    {
        var overdue = Occ(D(10, 1), 50m);

        var result = Calculate(Input(occurrences: [overdue]));

        result.Scheduled.Items.Should().BeEmpty("наступление октября вне периода декабря");
        var movement = result.Forecast.Movements.Should().ContainSingle().Subject;
        (movement.ProjectionDate, movement.IsOverdue).Should().Be((AsOf, true));
        movement.OperationTypeId.Should().Be(overdue.OperationTypeId);
    }

    [Fact]
    public void Future_segment_without_excluded_movements_on_its_trajectory_keeps_complete_balances()
    {
        var result = Calculate(Input(
            from: D(1, 1, 2027),
            to: D(1, 31, 2027),
            occurrences: [Occ(D(12, 20), 100m), Occ(D(2, 10, 2027), 100m, currency: NoRate)],
            accounts: [Account(1000m)]));

        var january = result.Months.Single().Totals;
        january.Coverage.Single(c => c.Metric == PlanMetric.CashBalance).Status.Should().Be(PlanCoverageStatus.Complete);
        january.Coverage.Single(c => c.Metric == PlanMetric.FreeBalance).Status.Should().Be(PlanCoverageStatus.Complete);
    }
}
