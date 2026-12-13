using FluentAssertions;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// R3 (#79, ADR-0020 §2, §4): стратегии фонда, расписание взносов и исполнение наступлений — числовые оракулы issue на
/// чистом правиле <see cref="FundContributionSchedule"/> и агрегате <see cref="Fund"/>, asOf фиксирован (2026-12-12).
/// «Осталось обеспечить» (target − paid − reserved) передаётся вызывающим (Application считает его по курсам).
/// </summary>
public sealed class FundContributionScheduleTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly WalletId Wallet = WalletId.New();
    private static readonly AccountId Account = AccountId.New();
    private static readonly DateOnly AsOf = new(2026, 12, 12);

    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    private static FundPlanningValues Strategy(
        FundStrategy strategy, int day, DateOnly? targetDate = null, decimal? amount = null, int priority = 0, DateOnly? start = null) =>
        new(targetDate, priority, strategy, Wallet, Usd, day, amount, start);

    private static Fund CreateFund(FundPlanningValues? planning = null, decimal target = 1200m, DateOnly? today = null) =>
        Fund.Create(FundId.New(), "Цель", target, Usd, null, null, null, planning, today ?? AsOf);

    private static FundScheduleResult Build(Fund fund, decimal? left, DateOnly? to = null, DateOnly? asOf = null) =>
        FundContributionSchedule.Build(fund, asOf ?? AsOf, to ?? D(2027, 12, 31), new FundStrategyContext(left, Account));

    private static IEnumerable<(DateOnly Date, decimal? Amount)> Amounts(FundScheduleResult result) =>
        result.Contributions.Select(c => (c.ProjectionDate, c.OutstandingAmount));

    // ---- Deadline ----

    [Fact]
    public void Deadline_goal_1200_paid_200_reserved_400_two_dates_gives_300_per_date()
    {
        // Цель 1200, погашено 200, зарезервировано 400 → осталось обеспечить 600; взносы 12.12 и 12.01, срок 15.01.
        var fund = CreateFund(Strategy(FundStrategy.Deadline, 12, targetDate: D(2027, 1, 15)));

        var result = Build(fund, 600m);

        Amounts(result).Should().Equal((D(2026, 12, 12), 300m), (D(2027, 1, 12), 300m));
        result.DeadlineDeficit.Should().Be(0m);
    }

    [Fact]
    public void Deadline_without_dates_before_the_deadline_is_a_deficit_and_plans_nothing()
    {
        // День взноса 20, срок 15.12 — после сегодняшнего 12.12 допустимых дат нет.
        var fund = CreateFund(Strategy(FundStrategy.Deadline, 20, targetDate: D(2026, 12, 15)));

        var result = Build(fund, 600m);

        result.Contributions.Should().BeEmpty();
        result.DeadlineDeficit.Should().Be(600m);
    }

    [Fact]
    public void Deadline_passed_is_a_deficit_of_everything_left()
    {
        var fund = CreateFund(Strategy(FundStrategy.Deadline, 12, targetDate: D(2026, 12, 20)));

        var result = Build(fund, 600m, asOf: D(2026, 12, 21));

        result.Contributions.Should().BeEmpty();
        result.DeadlineDeficit.Should().Be(600m);
    }

    [Fact]
    public void Deadline_on_the_31st_uses_the_last_day_of_a_short_month_and_29_February_of_a_leap_year()
    {
        var fund = CreateFund(Strategy(FundStrategy.Deadline, 31, targetDate: D(2028, 3, 31)), today: D(2027, 12, 1));

        var result = Build(fund, 1000m, to: D(2028, 12, 31), asOf: D(2027, 12, 1));

        // 31.12, 31.01, 29.02 (2028 — високосный), 31.03: 1000 / 4 = 250.
        Amounts(result).Should().Equal(
            (D(2027, 12, 31), 250m), (D(2028, 1, 31), 250m), (D(2028, 2, 29), 250m), (D(2028, 3, 31), 250m));
    }

    [Fact]
    public void Deadline_on_the_31st_in_February_of_a_common_year_is_the_28th()
    {
        var fund = CreateFund(Strategy(FundStrategy.Deadline, 31, targetDate: D(2027, 2, 28)));

        Amounts(Build(fund, 300m)).Should().Equal((D(2026, 12, 31), 100m), (D(2027, 1, 31), 100m), (D(2027, 2, 28), 100m));
    }

    [Fact]
    public void Deadline_rounds_down_to_cents_and_the_last_contribution_takes_the_rest()
    {
        var fund = CreateFund(Strategy(FundStrategy.Deadline, 12, targetDate: D(2027, 2, 12)));

        Amounts(Build(fund, 1000m)).Should().Equal((D(2026, 12, 12), 333.33m), (D(2027, 1, 12), 333.33m), (D(2027, 2, 12), 333.34m));
    }

    [Fact]
    public void Deadline_requires_a_target_date()
    {
        var act = () => CreateFund(Strategy(FundStrategy.Deadline, 12, targetDate: null));

        act.Should().Throw<FundDeadlineRequiresTargetDateException>();
    }

    [Fact]
    public void Deadline_date_change_recomputes_the_amounts_without_a_new_revision()
    {
        var fund = CreateFund(Strategy(FundStrategy.Deadline, 12, targetDate: D(2027, 1, 15)));
        Amounts(Build(fund, 600m)).Should().Equal((D(2026, 12, 12), 300m), (D(2027, 1, 12), 300m));

        fund.Update("Цель", 1200m, Usd, null, null, null, Strategy(FundStrategy.Deadline, 12, targetDate: D(2027, 2, 15)), AsOf);

        fund.ScheduleRevision.Should().Be(1, "the target date is not a schedule date");
        Amounts(Build(fund, 600m)).Should().Equal((D(2026, 12, 12), 200m), (D(2027, 1, 12), 200m), (D(2027, 2, 12), 200m));
    }

    [Fact]
    public void Deadline_with_the_target_provided_plans_nothing()
    {
        var fund = CreateFund(Strategy(FundStrategy.Deadline, 12, targetDate: D(2027, 1, 15)));

        var result = Build(fund, 0m);

        result.Contributions.Should().BeEmpty();
        result.DeadlineDeficit.Should().Be(0m);
    }

    [Fact]
    public void Deadline_without_a_rate_gives_dates_with_unknown_amounts()
    {
        var fund = CreateFund(Strategy(FundStrategy.Deadline, 12, targetDate: D(2027, 1, 15)));

        Amounts(Build(fund, null)).Should().Equal((D(2026, 12, 12), (decimal?)null), (D(2027, 1, 12), (decimal?)null));
    }

    // ---- Fixed / Surplus ----

    [Fact]
    public void Fixed_150_with_400_left_gives_150_150_100_and_nothing_more()
    {
        // Цель 1000, погашено 200, зарезервировано 400 → осталось обеспечить 400.
        var fund = CreateFund(Strategy(FundStrategy.Fixed, 12, amount: 150m), target: 1000m);

        Amounts(Build(fund, 400m)).Should().Equal((D(2026, 12, 12), 150m), (D(2027, 1, 12), 150m), (D(2027, 2, 12), 100m));
    }

    [Fact]
    public void Fixed_requires_a_positive_amount_and_automatic_strategies_an_account_and_a_day()
    {
        ((Action)(() => CreateFund(Strategy(FundStrategy.Fixed, 12, amount: 0m)))).Should().Throw<FundContributionAmountRequiredException>();
        ((Action)(() => CreateFund(Strategy(FundStrategy.Surplus, 32)))).Should().Throw<FundContributionDayInvalidException>();
        ((Action)(() => CreateFund(new FundPlanningValues(null, 0, FundStrategy.Fixed, null, Usd, 1, 10m, null))))
            .Should().Throw<FundContributionAccountRequiredException>();
        ((Action)(() => CreateFund(FundPlanningValues.Default with { Priority = 101 }))).Should().Throw<FundPriorityOutOfRangeException>();
    }

    [Fact]
    public void Surplus_gives_the_dates_only_the_amount_is_computed_by_the_projection()
    {
        var fund = CreateFund(Strategy(FundStrategy.Surplus, 25, priority: 5));

        var result = Build(fund, 400m, to: D(2027, 1, 31));

        result.Contributions.Should().OnlyContain(c => c.IsSurplus && c.OutstandingAmount == null);
        result.Contributions.Select(c => c.ProjectionDate).Should().Equal(D(2026, 12, 25), D(2027, 1, 25));
    }

    [Fact]
    public void Automatic_schedule_never_starts_before_the_business_date_of_the_change()
    {
        // Начало 01.12 в прошлом — ретроактивных взносов нет: первое наступление 12.12 не раньше сегодняшнего.
        var fund = CreateFund(Strategy(FundStrategy.Fixed, 5, amount: 100m, start: D(2026, 12, 1)));

        fund.ScheduleEffectiveFrom.Should().Be(AsOf);
        Build(fund, 1000m, to: D(2027, 1, 31)).Contributions.Select(c => c.ProjectionDate).Should().Equal(D(2027, 1, 5));
    }

    [Fact]
    public void Manual_plans_are_suspended_by_an_automatic_strategy_not_summed()
    {
        var fund = CreateFund();
        fund.AddReservePlan(FundReservePlanId.New(), PlanValues(300m, D(2026, 12, 12)), AsOf);
        fund.Update("Цель", 1200m, Usd, null, null, null, Strategy(FundStrategy.Fixed, 12, amount: 150m), AsOf);

        Amounts(Build(fund, 600m, to: D(2026, 12, 31))).Should().Equal((D(2026, 12, 12), 150m));
    }

    [Fact]
    public void A_change_of_the_day_is_a_new_revision_from_today_and_keeps_the_executed_key()
    {
        var fund = CreateFund(Strategy(FundStrategy.Fixed, 12, amount: 100m));
        var key = new FundContributionKey(fund.Id.Value, 1, AsOf);
        Execute(fund, key, FundContributionScheduleKind.Strategy, 100m, 100m);

        fund.Update("Цель", 1200m, Usd, null, null, null, Strategy(FundStrategy.Fixed, 20, amount: 100m), AsOf);

        fund.ScheduleRevision.Should().Be(2);
        fund.ScheduleEffectiveFrom.Should().Be(AsOf);
        fund.FindContributionExecution(key)!.Key.Should().Be(key);
        Build(fund, 1000m, to: D(2027, 1, 31)).Contributions.Select(c => (c.Key.Revision, c.ProjectionDate))
            .Should().Equal((2, D(2026, 12, 20)), (2, D(2027, 1, 20)));
    }

    // ---- Execution of an occurrence ----

    private static FundReservePlanValues PlanValues(decimal amount, DateOnly start, FundReservePlanFrequency frequency = FundReservePlanFrequency.Monthly) =>
        new(Account, Usd, amount, frequency, start, null);

    private static void Execute(Fund fund, FundContributionKey key, FundContributionScheduleKind kind, decimal? planned, decimal total)
    {
        var record = fund.StartContributionExecution(key, kind, Account, Usd, planned, false);
        var delta = fund.ContributionDelta(record, total);
        if (delta > 0m)
        {
            fund.Reserve(Wallet, Account, Usd, delta, FundReserveReason.Contribution, record.Id);
        }
        else if (delta < 0m)
        {
            fund.ReleaseContribution(record, -delta);
        }

        fund.RecordContributionExecuted(record, total);
    }

    [Fact]
    public void Partial_reserve_100_of_300_today_leaves_200_and_the_undo_brings_300_back()
    {
        var fund = CreateFund();
        var plan = fund.AddReservePlan(FundReservePlanId.New(), PlanValues(300m, AsOf), AsOf);
        var key = new FundContributionKey(plan.Id.Value, 1, AsOf);

        Execute(fund, key, FundContributionScheduleKind.ReservePlan, 300m, 100m);

        fund.AllocatedOn(Account).Should().Be(100m);
        var open = Build(fund, null, to: AsOf).Contributions.Single();
        (open.Key, open.OutstandingAmount, open.Status).Should().Be((key, (decimal?)200m, FundContributionStatus.PartiallyExecuted));

        Execute(fund, key, FundContributionScheduleKind.ReservePlan, 300m, 0m);

        fund.AllocatedOn(Account).Should().Be(0m);
        Build(fund, null, to: AsOf).Contributions.Single().OutstandingAmount.Should().Be(300m);
        fund.ContributionExecutions.Should().ContainSingle("the record and its id stay — history is kept");
    }

    [Fact]
    public void The_same_total_again_changes_nothing_and_raises_no_event()
    {
        var fund = CreateFund();
        var plan = fund.AddReservePlan(FundReservePlanId.New(), PlanValues(300m, AsOf), AsOf);
        var key = new FundContributionKey(plan.Id.Value, 1, AsOf);
        Execute(fund, key, FundContributionScheduleKind.ReservePlan, 300m, 300m);
        fund.ClearDomainEvents();

        Execute(fund, key, FundContributionScheduleKind.ReservePlan, 300m, 300m);

        fund.AllocatedOn(Account).Should().Be(300m, "a retried request does not double the reserve");
        fund.DomainEvents.Should().BeEmpty();
        Build(fund, null, to: AsOf).Contributions.Should().BeEmpty();
    }

    [Fact]
    public void Executed_total_above_the_planned_amount_is_rejected()
    {
        var fund = CreateFund();
        var plan = fund.AddReservePlan(FundReservePlanId.New(), PlanValues(300m, AsOf), AsOf);
        var record = fund.StartContributionExecution(new(plan.Id.Value, 1, AsOf), FundContributionScheduleKind.ReservePlan, Account, Usd, 300m, false);

        var act = () => fund.ContributionDelta(record, 301m);

        act.Should().Throw<FundContributionExceedsPlannedException>();
    }

    [Fact]
    public void Cancel_of_the_remainder_closes_the_occurrence_restore_brings_it_back()
    {
        var fund = CreateFund();
        var plan = fund.AddReservePlan(FundReservePlanId.New(), PlanValues(300m, AsOf), AsOf);
        var key = new FundContributionKey(plan.Id.Value, 1, AsOf);
        Execute(fund, key, FundContributionScheduleKind.ReservePlan, 300m, 100m);

        fund.CancelContributionRemainder(key);
        Build(fund, null, to: AsOf).Contributions.Should().BeEmpty();
        fund.FindContributionExecution(key)!.Status.Should().Be(FundContributionStatus.RemainderCancelled);
        ((Action)(() => fund.ContributionDelta(fund.FindContributionExecution(key)!, 300m)))
            .Should().Throw<FundContributionRemainderCancelledException>();

        fund.RestoreContributionRemainder(key);
        Build(fund, null, to: AsOf).Contributions.Single().OutstandingAmount.Should().Be(200m);
    }

    [Fact]
    public void A_partial_remainder_of_an_earlier_day_is_carried_to_today_once()
    {
        var fund = CreateFund(today: D(2026, 12, 1));
        var plan = fund.AddReservePlan(FundReservePlanId.New(), PlanValues(300m, D(2026, 12, 5)), D(2026, 12, 1));
        Execute(fund, new FundContributionKey(plan.Id.Value, 1, D(2026, 12, 5)), FundContributionScheduleKind.ReservePlan, 300m, 100m);

        var result = Build(fund, null, to: D(2027, 1, 31));

        // Остаток 200 от 05.12 — на сегодня (12.12) один раз; следующее наступление 05.01 — своей суммой; пропущенных нет.
        Amounts(result).Should().Equal((AsOf, 200m), (D(2027, 1, 5), 300m));
    }

    [Fact]
    public void Deadline_after_a_partial_execution_today_moves_only_the_rest_to_the_next_date()
    {
        // 1200, погашено 200, резерв 400 → 300/300; сегодня исполнено 100 из 300 → резерв 500, остаток сегодня 200, следующий 300.
        var fund = CreateFund(Strategy(FundStrategy.Deadline, 12, targetDate: D(2027, 1, 15)));
        Execute(fund, new FundContributionKey(fund.Id.Value, 1, AsOf), FundContributionScheduleKind.Strategy, 300m, 100m);

        Amounts(Build(fund, 1200m - 200m - 500m)).Should().Equal((AsOf, 200m), (D(2027, 1, 12), 300m));
    }

    // ---- Tracking start and the reconciliation of a legacy plan ----

    private static FundReservePlan Legacy(FundReservePlan plan, DateOnly trackingStart)
    {
        typeof(FundReservePlan).GetProperty(nameof(FundReservePlan.TrackingStart))!.SetValue(plan, trackingStart);
        typeof(FundReservePlan).GetProperty(nameof(FundReservePlan.EffectiveFrom))!.SetValue(plan, trackingStart);
        typeof(FundReservePlan).GetProperty(nameof(FundReservePlan.ReconcileOnTrackingStart))!.SetValue(plan, true);
        return plan;
    }

    [Fact]
    public void Legacy_plan_occurrence_on_the_release_date_needs_reconciliation_earlier_ones_are_not_tracked()
    {
        var fund = CreateFund(today: D(2026, 1, 1));
        var plan = Legacy(fund.AddReservePlan(FundReservePlanId.New(), PlanValues(300m, D(2026, 1, 12)), D(2026, 1, 1)), AsOf);

        var result = Build(fund, null, to: D(2027, 1, 31));

        result.Contributions.Select(c => (c.ProjectionDate, c.Status)).Should().Equal(
            (AsOf, FundContributionStatus.NeedsReconciliation), (D(2027, 1, 12), FundContributionStatus.Planned));
        plan.TrackingStart.Should().Be(AsOf);
    }

    [Fact]
    public void Reconciliation_binds_the_existing_reserve_without_a_new_allocation_and_the_rest_stays_expected()
    {
        var fund = CreateFund();
        fund.Reserve(Wallet, Account, Usd, 100m);
        // The migration remembers the reserve on the cutoff as the initial fact (#97).
        typeof(FundAllocation).GetProperty(nameof(FundAllocation.InitialAmount))!.SetValue(fund.Allocations.Single(), 100m);
        var plan = Legacy(fund.AddReservePlan(FundReservePlanId.New(), PlanValues(300m, D(2026, 11, 12)), AsOf), AsOf);
        var key = new FundContributionKey(plan.Id.Value, 1, AsOf);
        var record = fund.StartContributionExecution(key, FundContributionScheduleKind.ReservePlan, Account, Usd, 300m, true);

        ((Action)(() => fund.ReconcileContribution(record, 150m))).Should().Throw<FundContributionExceedsReserveException>();
        fund.ReconcileContribution(record, 100m);

        fund.AllocatedOn(Account).Should().Be(100m, "a reconciliation creates no allocation");
        var open = Build(fund, null, to: AsOf).Contributions.Single();
        (open.OutstandingAmount, open.Status).Should().Be(((decimal?)200m, FundContributionStatus.PartiallyExecuted));
    }

    [Fact]
    public void New_plan_is_tracked_from_its_creation_date_without_retroactive_occurrences()
    {
        var fund = CreateFund();
        var plan = fund.AddReservePlan(FundReservePlanId.New(), PlanValues(50m, D(2026, 10, 1)), AsOf);

        plan.TrackingStart.Should().Be(AsOf);
        plan.ReconcileOnTrackingStart.Should().BeFalse();
        Build(fund, null, to: D(2027, 1, 31)).Contributions.Select(c => c.ProjectionDate).Should().Equal(D(2027, 1, 1));
    }

    [Fact]
    public void Changing_the_start_of_a_plan_is_a_new_revision_and_does_not_repeat_an_executed_date()
    {
        var fund = CreateFund();
        var plan = fund.AddReservePlan(FundReservePlanId.New(), PlanValues(100m, AsOf), AsOf);
        Execute(fund, new FundContributionKey(plan.Id.Value, 1, AsOf), FundContributionScheduleKind.ReservePlan, 100m, 100m);

        // Начало переносится на 12-е того же числа (то же расписание с новой датой начала): новая ревизия с сегодняшнего дня.
        fund.UpdateReservePlan(plan.Id, PlanValues(100m, D(2026, 11, 12)), AsOf);

        plan.Revision.Should().Be(2);
        Build(fund, null, to: D(2027, 1, 31)).Contributions.Select(c => (c.Key.Revision, c.ProjectionDate))
            .Should().Equal((2, D(2027, 1, 12)));
    }
}
