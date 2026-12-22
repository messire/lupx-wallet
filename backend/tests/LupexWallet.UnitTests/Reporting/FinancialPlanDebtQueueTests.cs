using FluentAssertions;
using LupexWallet.Reporting.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Reporting;

/// <summary>
/// #126/#127 (ADR-0027): the budget items «Погашение долгов» and «Накопление на цель» in the projection — the shared debt budget
/// distributed sequentially over the debt queue (priority DESC, fund id), the excess to the next debt, the unallocated rest free;
/// the coverage forecast and the risk of being late; a missing rate is unknown, never 0; the month's own schedules of the funds are
/// suppressed; the parts lower free, never cash. Pure <see cref="FinancialPlanCalculator"/>, asOf 2026-12-12, USD.
/// </summary>
public sealed class FinancialPlanDebtQueueTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Gbp = new(Guid.NewGuid());
    private static readonly WalletId Main = WalletId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly DateOnly AsOf = new(2026, 12, 12);
    private static readonly Guid PlanId = Guid.NewGuid();
    private static readonly Guid DebtEntry = Guid.NewGuid();

    private static DateOnly M(int year, int month) => new(year, month, 1);

    private static PlanFundInput Debt(
        string name, decimal remaining, int priority = 0, Guid? id = null, CurrencyId? currency = null, DateOnly? targetDate = null,
        DateOnly? journalFrom = null) =>
        new(id is { } g ? new FundId(g) : FundId.New(), name, currency ?? Usd, remaining, remaining, null,
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
        {
            Kind = "Debt", InDebtQueue = true, Priority = priority, TargetDate = targetDate, ReserveJournalFrom = journalFrom,
        };

    private static PlanFundInput Goal(string name, decimal remaining, DateOnly? journalFrom = null) =>
        new(FundId.New(), name, Usd, remaining, remaining, null, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
        {
            Kind = "Goal", ReserveJournalFrom = journalFrom,
        };

    private static PlanFundBudgetInput DebtBudget(DateOnly month, decimal amount, CurrencyId? currency = null) =>
        new(PlanId, month, PlanFundBudgetKind.DebtRepayment, DebtEntry, null, amount, currency ?? Usd);

    private static IEnumerable<PlanFundBudgetInput> Monthly(decimal amount, DateOnly from, int months) =>
        Enumerable.Range(0, months).Select(i => DebtBudget(from.AddMonths(i), amount));

    private static FinancialPlanResult Calculate(
        IEnumerable<PlanFundInput> funds,
        IEnumerable<PlanFundBudgetInput> budgets,
        decimal balance = 10_000m,
        IEnumerable<PlanFundAllocationInput>? allocations = null,
        IEnumerable<PlanFundContributionInput>? contributions = null,
        DateOnly? to = null,
        IEnumerable<PlanAccountInput>? extraAccounts = null,
        Func<PlanRateTable.Builder, PlanRateTable.Builder>? rates = null,
        DateOnly? from = null)
    {
        var start = from ?? M(2026, 12);
        var end = to ?? new DateOnly(2027, 6, 30);
        var accounts = new List<PlanAccountInput> { new(Cash, Main, Usd, balance, 0m, new DateOnly(2020, 1, 1), false) };
        accounts.AddRange(extraAccounts ?? []);
        var closings = FinancialPlanCalculator.RequiredClosingDates(start, end, AsOf)
            .SelectMany(d => accounts.Select(a => (Key: new PlanAccountDate(a.AccountId, d), a.CurrentBalance)))
            .ToDictionary(x => x.Key, x => x.CurrentBalance);
        var input = new FinancialPlanInput(
            AsOf, start, end,
            new PlanScopeInput(PlanScopeKind.IncludedInTotal, new HashSet<WalletId> { Main }, new HashSet<WalletId>()),
            accounts, closings, [], [], [],
            (allocations ?? []).ToList(),
            Funds: funds.ToList())
        {
            FundBudgets = budgets.ToList(),
            FundContributions = (contributions ?? []).ToList(),
        };
        var builder = new PlanRateTable.Builder(Usd, AsOf).WithLatest(Eur, 1.10m, AsOf);
        return FinancialPlanCalculator.Calculate(input, (rates?.Invoke(builder) ?? builder).Build());
    }

    private static PlanFundBudgetResult Budget(FinancialPlanResult result, DateOnly month) =>
        result.FundBudgets.Single(b => b.Month == month && b.Kind == PlanFundBudgetKind.DebtRepayment);

    private static PlanFundBudgetAllocation Part(PlanFundBudgetResult budget, PlanFundInput fund) =>
        budget.Allocations.Single(a => a.FundId == fund.FundId);

    private static PlanDebtForecast Forecast(FinancialPlanResult result, PlanFundInput fund) =>
        result.DebtQueue.Single(d => d.FundId == fund.FundId);

    [Fact]
    public void Debt_500_with_100_a_month_is_covered_in_the_fifth_month()
    {
        var debt = Debt("Иван", 500m);

        var result = Calculate([debt], Monthly(100m, M(2026, 12), 7));

        foreach (var month in Enumerable.Range(0, 5).Select(i => M(2026, 12).AddMonths(i)))
        {
            Part(Budget(result, month), debt).Amount.Should().Be(100m, $"{month}");
        }

        Part(Budget(result, M(2027, 4)), debt).Status.Should().Be(PlanFundBudgetAllocationStatus.Covered);
        Part(Budget(result, M(2027, 5)), debt).Status.Should().Be(PlanFundBudgetAllocationStatus.AlreadyCovered);
        Budget(result, M(2027, 5)).Unallocated.Should().Be(100m, "nothing left to provide — the budget stays free");
        Forecast(result, debt).CoveredMonth.Should().Be(M(2027, 4));
        Forecast(result, debt).Status.Should().Be("Forecast");
    }

    [Fact]
    public void Budget_130_over_debts_100_and_100_gives_100_to_the_priority_one_and_30_to_the_next()
    {
        var first = Debt("Первый", 100m, priority: 10);
        var second = Debt("Второй", 100m, priority: 5);

        var result = Calculate([second, first], [DebtBudget(M(2026, 12), 130m)]);

        var december = Budget(result, M(2026, 12));
        december.Allocations.Select(a => a.FundId).Should().Equal(first.FundId, second.FundId);
        (Part(december, first).Amount, Part(december, first).Status).Should().Be(((decimal?)100m, PlanFundBudgetAllocationStatus.Covered));
        (Part(december, second).Amount, Part(december, second).LeftToProvide).Should().Be(((decimal?)30m, (decimal?)70m));
        december.Unallocated.Should().Be(0m);
    }

    [Fact]
    public void Reserve_80_of_the_first_debt_leaves_20_to_provide_then_100_to_the_next_and_10_unallocated()
    {
        var first = Debt("Первый", 100m, priority: 10);
        var second = Debt("Второй", 100m, priority: 5);

        var result = Calculate(
            [first, second], [DebtBudget(M(2026, 12), 130m)], allocations: [new PlanFundAllocationInput(first.FundId, Cash, 80m, null)]);

        var december = Budget(result, M(2026, 12));
        Part(december, first).Amount.Should().Be(20m);
        Part(december, second).Amount.Should().Be(100m);
        december.Unallocated.Should().Be(10m);
    }

    [Fact]
    public void Parts_lower_free_not_cash()
    {
        var debt = Debt("Иван", 100m);

        var without = Calculate([debt], [], to: new DateOnly(2026, 12, 31));
        var with = Calculate([debt], [DebtBudget(M(2026, 12), 500m)], to: new DateOnly(2026, 12, 31));

        with.Totals.Balances.CashEnd.Should().Be(without.Totals.Balances.CashEnd, "a planned contribution never moves cash");
        with.Totals.Balances.ReservedEnd.Should().Be(without.Totals.Balances.ReservedEnd + 100m);
        with.Totals.Balances.FreeEnd.Should().Be(without.Totals.Balances.FreeEnd - 100m, "the excess 400 stays free");
        Budget(with, M(2026, 12)).Unallocated.Should().Be(400m);
        with.Reserves.PlannedReserves.Single().Should().Match<PlanPlannedReserve>(p =>
            p.Status == PlanPlannedReserveStatus.Estimated && p.AccountId == null && p.Strategy == "PlanBudget" && p.Date == AsOf);
    }

    [Fact]
    public void Zero_amount_skips_the_month_and_no_planned_reserve_appears_for_the_debt()
    {
        var debt = Debt("Иван", 500m);

        var result = Calculate([debt], [DebtBudget(M(2026, 12), 0m)]);

        Budget(result, M(2026, 12)).Status.Should().Be("Skipped");
        result.Reserves.PlannedReserves.Where(p => p.FundId == debt.FundId).Should().BeEmpty(
            "issue #139: a fund has no own schedule any more — only plan items create planned reserves");
    }

    [Fact]
    public void Equal_priority_is_ordered_by_the_fund_id()
    {
        var a = Debt("A", 100m, id: Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var b = Debt("B", 100m, id: Guid.Parse("00000000-0000-0000-0000-000000000002"));

        var result = Calculate([b, a], [DebtBudget(M(2026, 12), 150m)]);

        var december = Budget(result, M(2026, 12));
        (Part(december, a).Amount, Part(december, b).Amount).Should().Be(((decimal?)100m, (decimal?)50m));
    }

    [Fact]
    public void A_priority_change_reorders_the_queue()
    {
        var id = Guid.NewGuid();
        var other = Debt("Другой", 100m, priority: 5);

        var before = Budget(Calculate([Debt("Иван", 100m, priority: 1, id: id), other], [DebtBudget(M(2026, 12), 100m)]), M(2026, 12));
        var after = Budget(Calculate([Debt("Иван", 100m, priority: 9, id: id), other], [DebtBudget(M(2026, 12), 100m)]), M(2026, 12));

        before.Allocations[0].FundId.Should().Be(other.FundId);
        after.Allocations[0].FundId.Value.Should().Be(id);
    }

    [Fact]
    public void A_debt_in_another_currency_is_converted_by_the_latest_rate()
    {
        // EUR 100 at 1.10 = 110 USD to provide; the budget 150 USD covers it and gives 40 to the next.
        var eurDebt = Debt("Евро", 100m, priority: 10, currency: Eur);
        var usdDebt = Debt("Доллар", 100m, priority: 1);

        var december = Budget(Calculate([eurDebt, usdDebt], [DebtBudget(M(2026, 12), 150m)]), M(2026, 12));

        (Part(december, eurDebt).Amount, Part(december, eurDebt).AmountInFundCurrency).Should().Be(((decimal?)110m, (decimal?)100m));
        Part(december, usdDebt).Amount.Should().Be(40m);
    }

    [Fact]
    public void A_missing_rate_stops_the_distribution_the_rest_is_unknown_not_zero()
    {
        var noRate = Debt("Фунты", 100m, priority: 10, currency: Gbp);
        var next = Debt("Следующий", 100m, priority: 1);

        var result = Calculate([noRate, next], [DebtBudget(M(2026, 12), 150m)]);

        var december = Budget(result, M(2026, 12));
        december.Status.Should().Be("RateMissing");
        december.Unallocated.Should().BeNull();
        Part(december, noRate).Amount.Should().BeNull();
        Part(december, next).Status.Should().Be(PlanFundBudgetAllocationStatus.RateMissing, "the budget is never silently passed on");
        Forecast(result, noRate).Status.Should().Be("RateMissing");
        result.TrajectoryCoverage.Single(c => c.Metric == PlanMetric.FreeBalance).Status.Should().NotBe(PlanCoverageStatus.Complete);
    }

    [Fact]
    public void Coverage_after_the_return_date_is_a_risk_a_passed_date_is_overdue()
    {
        var late = Debt("Поздний", 500m, priority: 10, targetDate: new DateOnly(2027, 1, 31));
        var overdue = Debt("Просроченный", 100m, priority: 1, targetDate: new DateOnly(2026, 12, 1));

        var result = Calculate([late, overdue], Monthly(100m, M(2026, 12), 7));

        Forecast(result, late).Should().Match<PlanDebtForecast>(d => d.CoveredMonth == M(2027, 4) && d.OverdueRisk && !d.Overdue);
        Forecast(result, overdue).Should().Match<PlanDebtForecast>(d => d.Overdue && !d.OverdueRisk);
    }

    [Fact]
    public void Not_covered_within_the_horizon_is_beyond_the_horizon()
    {
        var debt = Debt("Большой", 10_000m, targetDate: new DateOnly(2027, 3, 31));

        var forecast = Forecast(Calculate([debt], Monthly(100m, M(2026, 12), 7)), debt);

        (forecast.CoveredMonth, forecast.BeyondHorizon, forecast.OverdueRisk, forecast.Status).Should().Be(((DateOnly?)null, true, true, "BeyondHorizon"));
    }

    [Fact]
    public void Goal_saving_reserves_only_its_goal_and_the_debt_budget_only_the_debts()
    {
        var goal = Goal("Отпуск", 1000m);
        var debt = Debt("Иван", 1000m);
        var goalBudget = new PlanFundBudgetInput(PlanId, M(2026, 12), PlanFundBudgetKind.GoalSaving, goal.FundId.Value, goal.FundId, 200m, Usd);

        var result = Calculate([goal, debt], [goalBudget, DebtBudget(M(2026, 12), 100m)], to: new DateOnly(2026, 12, 31));

        result.Reserves.PlannedReserves.Where(p => p.FundId == goal.FundId).Sum(p => p.Amount.Amount).Should().Be(200m);
        result.Reserves.PlannedReserves.Where(p => p.FundId == debt.FundId).Sum(p => p.Amount.Amount).Should().Be(100m);
        Budget(result, M(2026, 12)).Allocations.Should().ContainSingle(a => a.FundId == debt.FundId, "a goal is never in the debt queue");
    }

    [Fact]
    public void Without_queued_debts_the_budget_has_no_targets_and_stays_free()
    {
        var result = Calculate([Goal("Отпуск", 100m)], [DebtBudget(M(2026, 12), 100m)], to: new DateOnly(2026, 12, 31));

        var december = Budget(result, M(2026, 12));
        (december.Status, december.Unallocated).Should().Be(("NoTargets", (decimal?)100m));
        december.Warnings.Should().ContainSingle();
        result.Reserves.PlannedReserves.Should().BeEmpty();
    }

    [Fact]
    public void Current_month_distributes_the_planned_minus_the_contributions_already_made()
    {
        // Critic N11: the contribution of 3 December is a reserve too — it lowers what is left to provide (1000 − 60 = 940) and the
        // actual (60) lowers what is still distributed in the month (100 − 60 = 40).
        var debt = Debt("Иван", 1000m);
        var contribution = new PlanFundContributionInput(debt.FundId, Usd, new DateOnly(2026, 12, 3), 60m, IsDebt: true);

        var december = Budget(
            Calculate([debt], [DebtBudget(M(2026, 12), 100m)], contributions: [contribution],
                allocations: [new PlanFundAllocationInput(debt.FundId, Cash, 60m, null)]),
            M(2026, 12));

        (december.Actual, december.Distributed, Part(december, debt).Amount).Should().Be(((decimal?)60m, (decimal?)40m, (decimal?)40m));
        Part(december, debt).LeftToProvide.Should().Be(900m, "1000 − reserve 60 − part 40");
        december.ActualIncomplete.Should().BeFalse();
    }

    /// <summary>
    /// Critic R2-N1: the incompleteness follows the attribution rule of the actual (the fund kind at the time of the line). The lines
    /// missing before the journal start predate the fund kinds — their kind is <c>Unclassified</c>: they belong to the goal saving
    /// of the fund (its actual is incomplete) and never to the debt repayment (its actual is complete, even for a fund that is a
    /// queued debt today).
    /// </summary>
    [Fact]
    public void A_month_before_the_reserve_journal_is_complete_has_an_incomplete_goal_actual_and_a_complete_debt_actual()
    {
        var journalFrom = new DateOnly(2026, 12, 10);
        var debt = Debt("Иван", 1000m, journalFrom: journalFrom);
        var goal = Goal("Отпуск", 1000m, journalFrom: journalFrom);
        var goalBudget = new PlanFundBudgetInput(PlanId, M(2026, 12), PlanFundBudgetKind.GoalSaving, goal.FundId.Value, goal.FundId, 100m, Usd);

        var result = Calculate([debt, goal], [DebtBudget(M(2026, 12), 100m), goalBudget]);

        result.FundBudgets.Single(b => b.Kind == PlanFundBudgetKind.GoalSaving).ActualIncomplete
            .Should().BeTrue("the contributions before the journal start are not reconstructed and would count for the goal");
        Budget(result, M(2026, 12)).ActualIncomplete
            .Should().BeFalse("a line before the journal start was never recorded while the fund was a Debt");
    }

    /// <summary>
    /// Critic R2-M1: one contribution is attributed once — both items in December, fund F was a Debt when 60 was contributed on
    /// 3 December, then F became a Goal: the 60 is the actual of the debt repayment (the kind at the time), not of the goal saving.
    /// </summary>
    [Fact]
    public void A_contribution_made_while_the_fund_was_a_debt_is_never_the_actual_of_its_goal_saving_after_a_type_change()
    {
        var fund = Goal("Бывший долг", 1000m);
        var contribution = new PlanFundContributionInput(fund.FundId, Usd, new DateOnly(2026, 12, 3), 60m, IsDebt: true);
        var goalBudget = new PlanFundBudgetInput(PlanId, M(2026, 12), PlanFundBudgetKind.GoalSaving, fund.FundId.Value, fund.FundId, 100m, Usd);

        var result = Calculate([fund], [DebtBudget(M(2026, 12), 100m), goalBudget], contributions: [contribution],
            allocations: [new PlanFundAllocationInput(fund.FundId, Cash, 60m, null)], to: new DateOnly(2026, 12, 31));

        var debtItem = Budget(result, M(2026, 12));
        var goalItem = result.FundBudgets.Single(b => b.Kind == PlanFundBudgetKind.GoalSaving);
        debtItem.Actual.Should().Be(60m);
        goalItem.Actual.Should().Be(0m, "the 60 was recorded while the fund was a Debt and is already the debt repayment's actual");
        goalItem.Distributed.Should().Be(100m);
    }

    /// <summary>
    /// Critic C1: an undo/withdrawal in the month of the item never enlarges its budget — budget 100, the month's contribution lines
    /// net −50 (a November reserve taken back on 5 December): the distribution is at most the planned 100, never 150.
    /// </summary>
    [Fact]
    public void A_negative_actual_of_the_month_never_distributes_more_than_the_planned_amount()
    {
        var debt = Debt("Иван", 1000m);
        var undo = new PlanFundContributionInput(debt.FundId, Usd, new DateOnly(2026, 12, 5), -50m, IsDebt: true);

        var result = Calculate([debt], [DebtBudget(M(2026, 12), 100m)], contributions: [undo], to: new DateOnly(2026, 12, 31));

        var december = Budget(result, M(2026, 12));
        december.Distributed.Should().Be(100m);
        Part(december, debt).Amount.Should().Be(100m);
        result.Reserves.PlannedReserves.Where(p => p.FundId == debt.FundId).Sum(p => p.Amount.Amount).Should().Be(100m);
    }

    /// <summary>
    /// Critic M1: a reserve on an account without a rate is unknown, never 0 — debts A (priority 10) and B 100 USD each, budget 130,
    /// A has a reserve of 80 on a GBP account without a GBP rate: A's capacity is unknown, the distribution stops (RateMissing), B is
    /// not given the money silently, nothing is reserved twice.
    /// </summary>
    [Fact]
    public void A_reserve_without_a_rate_makes_the_capacity_unknown_and_stops_the_distribution()
    {
        var gbpAccount = AccountId.New();
        var a = Debt("A", 100m, priority: 10);
        var b = Debt("B", 100m, priority: 1);

        var result = Calculate(
            [a, b], [DebtBudget(M(2026, 12), 130m)],
            allocations: [new PlanFundAllocationInput(a.FundId, gbpAccount, 80m, null)],
            extraAccounts: [new PlanAccountInput(gbpAccount, Main, Gbp, 500m, 0m, new DateOnly(2020, 1, 1), false)],
            to: new DateOnly(2026, 12, 31));

        var december = Budget(result, M(2026, 12));
        december.Status.Should().Be("RateMissing");
        december.Unallocated.Should().BeNull();
        Part(december, a).Status.Should().Be(PlanFundBudgetAllocationStatus.RateMissing);
        Part(december, a).Amount.Should().BeNull();
        Part(december, b).Status.Should().Be(PlanFundBudgetAllocationStatus.RateMissing);
        Forecast(result, a).Should().Match<PlanDebtForecast>(d => d.Status == "RateMissing" && d.RateMissing && d.LeftToProvide == null);
        result.Reserves.PlannedReserves.Where(p => p.FundId == a.FundId || p.FundId == b.FundId).Should().BeEmpty();
    }

    /// <summary>
    /// Codex review of #133: a budget already exhausted by an earlier debt — a later debt whose reserve has no rate gets nothing
    /// anyway (NotReached), so the completed distribution stays known: budget 100, A (priority 10) takes 100, B has a reserve of 80
    /// on a GBP account without a rate.
    /// </summary>
    [Fact]
    public void An_exhausted_budget_is_not_made_unknown_by_a_later_debt_without_a_rate()
    {
        var gbpAccount = AccountId.New();
        var a = Debt("A", 100m, priority: 10);
        var b = Debt("B", 100m, priority: 1);

        var result = Calculate(
            [a, b], [DebtBudget(M(2026, 12), 100m)],
            allocations: [new PlanFundAllocationInput(b.FundId, gbpAccount, 80m, null)],
            extraAccounts: [new PlanAccountInput(gbpAccount, Main, Gbp, 500m, 0m, new DateOnly(2020, 1, 1), false)],
            to: new DateOnly(2026, 12, 31));

        var december = Budget(result, M(2026, 12));
        december.Status.Should().NotBe("RateMissing");
        december.Distributed.Should().Be(100m);
        december.Unallocated.Should().Be(0m);
        Part(december, a).Amount.Should().Be(100m);
        Part(december, b).Status.Should().Be(PlanFundBudgetAllocationStatus.NotReached);
        Part(december, b).Amount.Should().Be(0m);
    }

    /// <summary>
    /// Codex review of #133: closing a goal never changes the completeness of its historical actuals — the goal is no longer in the
    /// active fund list, its journal start (after the month start) comes with the item.
    /// </summary>
    [Fact]
    public void A_closed_goal_keeps_an_incomplete_actual_before_its_journal_start()
    {
        var closedGoal = FundId.New();
        var goalBudget = new PlanFundBudgetInput(PlanId, M(2026, 12), PlanFundBudgetKind.GoalSaving, closedGoal.Value, closedGoal, 100m, Usd)
        {
            GoalJournalFrom = new DateOnly(2026, 12, 10),
        };

        var result = Calculate([], [goalBudget], to: new DateOnly(2026, 12, 31));

        result.FundBudgets.Single(b => b.Kind == PlanFundBudgetKind.GoalSaving).ActualIncomplete.Should().BeTrue();
    }

    /// <summary>
    /// Critic M2: covered in the month of the return date but before the date is no risk — debt 200, due 2027-01-15, 100 a month
    /// from December: covered 2027-01-01.
    /// </summary>
    [Fact]
    public void Covered_in_the_month_of_the_return_date_before_the_date_is_no_risk()
    {
        var debt = Debt("Иван", 200m, targetDate: new DateOnly(2027, 1, 15));

        var forecast = Forecast(Calculate([debt], Monthly(100m, M(2026, 12), 3)), debt);

        (forecast.CoveredMonth, forecast.OverdueRisk).Should().Be(((DateOnly?)M(2027, 1), false));
        var bigger = Debt("Пётр", 300m, targetDate: new DateOnly(2027, 1, 15));
        Forecast(Calculate([bigger], Monthly(100m, M(2026, 12), 3)), bigger).OverdueRisk.Should().BeTrue("covered 2027-02-01, after the date");
    }

    /// <summary>
    /// Critic M3: a closed month is valued by the historical rates, as every other fact of the calculator — the item «Погашение долгов»
    /// 100 EUR of November (plan in USD): planned at the rate of the month end (1 EUR = 1.20 USD → 120), the contribution of 80 EUR made on
    /// 10 November at the rate of its date (1.25 → 100); today's rate (1.10) never rewrites the closed month.
    /// </summary>
    [Fact]
    public void A_closed_month_is_valued_by_the_historical_rates_not_by_today()
    {
        var debt = Debt("Иван", 1000m);
        var november = DebtBudget(M(2026, 11), 100m, Eur);
        var contribution = new PlanFundContributionInput(debt.FundId, Eur, new DateOnly(2026, 11, 10), 80m, IsDebt: true);

        var result = Calculate(
            [debt], [november], contributions: [contribution], from: M(2026, 11), to: new DateOnly(2026, 12, 31),
            rates: b => b.WithHistorical(Eur, new DateOnly(2026, 11, 10), 1.25m).WithHistorical(Eur, new DateOnly(2026, 11, 30), 1.20m));

        var closed = result.FundBudgets.Single(b => b.Month == M(2026, 11));
        closed.Status.Should().Be("Closed");
        (closed.Planned, closed.Actual).Should().Be((100m, (decimal?)80m), "the item currency keeps the entered amounts");
        closed.PlannedConverted.Should().Be(120m, "the month-end rate of November, not today's 1.10");
        closed.ActualConverted.Should().Be(100m, "the contribution at the rate of its own date");
    }

    [Fact]
    public void Without_a_debt_repayment_item_there_is_no_queue_and_nothing_changes()
    {
        var debt = Debt("Иван", 500m);

        var result = Calculate([debt], []);

        result.DebtQueue.Should().BeEmpty();
        result.FundBudgets.Should().BeEmpty();
        result.Reserves.PlannedReserves.Should().BeEmpty();
    }

    // ---- #139: the actual of a fund item is its reserve movements of the month, netted, never below 0 ----

    private static PlanFundContributionInput Line(PlanFundInput fund, int day, decimal amount, bool debt = false) =>
        new(fund.FundId, Usd, new DateOnly(2026, 12, day), amount, debt);

    private static PlanFundBudgetResult GoalBudget(FinancialPlanResult result) =>
        result.FundBudgets.Single(b => b.Kind == PlanFundBudgetKind.GoalSaving && b.Month == M(2026, 12));

    private static FinancialPlanResult GoalPlan(PlanFundInput goal, params PlanFundContributionInput[] lines) =>
        Calculate(
            [goal], [new PlanFundBudgetInput(PlanId, M(2026, 12), PlanFundBudgetKind.GoalSaving, goal.FundId.Value, goal.FundId, 100m, Usd)],
            contributions: lines, to: new DateOnly(2026, 12, 31));

    [Fact]
    public void Goal_saving_100_with_a_manual_reserve_of_40_has_the_actual_40_and_distributes_the_remaining_60()
    {
        var goal = Goal("Велосипед", 1000m);

        var budget = GoalBudget(GoalPlan(goal, Line(goal, 3, 40m)));

        (budget.Actual, budget.ActualConverted, budget.Distributed).Should().Be(((decimal?)40m, (decimal?)40m, (decimal?)60m));
    }

    [Fact]
    public void A_reserve_moved_between_accounts_in_the_month_is_not_a_new_contribution()
    {
        // 40 reserved on the 3rd; on the 5th released from Cash by the user and reserved on another account: still 40, never 80.
        var goal = Goal("Велосипед", 1000m);

        var moved = GoalBudget(GoalPlan(goal, Line(goal, 3, 40m), Line(goal, 5, -40m), Line(goal, 5, 40m)));
        var reloaded = GoalBudget(GoalPlan(goal, Line(goal, 3, 40m), Line(goal, 5, -40m), Line(goal, 5, 40m)));

        (moved.Actual, moved.Distributed).Should().Be(((decimal?)40m, (decimal?)60m));
        reloaded.Should().BeEquivalentTo(moved, "a repeated reading counts nothing twice");
    }

    [Fact]
    public void A_correction_lowers_the_actual_and_a_withdrawal_never_makes_it_negative()
    {
        var goal = Goal("Велосипед", 1000m);

        GoalBudget(GoalPlan(goal, Line(goal, 3, 40m), Line(goal, 4, -10m))).Actual.Should().Be(30m);
        var withdrawn = GoalBudget(GoalPlan(goal, Line(goal, 5, -50m)));
        (withdrawn.Actual, withdrawn.ActualConverted).Should().Be(((decimal?)0m, (decimal?)0m), "a release of an older reserve is not a negative contribution");
    }

    [Fact]
    public void Netting_is_per_fund_a_release_of_one_fund_never_lowers_the_actual_of_another()
    {
        var goal = Goal("Велосипед", 1000m);
        var other = Goal("Отпуск", 1000m);

        GoalBudget(GoalPlan(goal, Line(goal, 3, 40m), Line(other, 4, -40m))).Actual.Should().Be(40m);
    }
}
