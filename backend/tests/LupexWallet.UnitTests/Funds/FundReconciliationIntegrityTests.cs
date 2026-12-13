using FluentAssertions;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// Release blocker #97 (ADR-0020 §2, §4; ADR-0023 §2–§3): сверка legacy-планов привязывает только ещё не атрибутированный
/// начальный резерв счёта (резерв на дату перехода минус уже сверенное другими планами того же фонда на этом счёте), не
/// создаёт аллокацию, повторяема; исходный ключ сверки (cutoff) не исчезает при смене начала/частоты/даты окончания плана
/// или стратегии фонда — смена проходит, а несверенный взнос остаётся «требует сверки» по прежнему ключу (решение
/// владельца 2026-12-13, ADR-0023 §6) до сверки, исполнения остатка или отмены.
/// </summary>
public sealed class FundReconciliationIntegrityTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly WalletId Wallet = WalletId.New();
    private static readonly AccountId Account = AccountId.New();
    private static readonly DateOnly Cutoff = new(2026, 12, 15);

    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    private static FundReservePlanValues PlanValues(
        decimal amount, DateOnly start, FundReservePlanFrequency frequency = FundReservePlanFrequency.Monthly, DateOnly? end = null) =>
        new(Account, Usd, amount, frequency, start, end);

    /// <summary>A fund as the R3 migration left it: <paramref name="initialReserve"/> on the account at the cutoff.</summary>
    private static Fund LegacyFund(decimal initialReserve)
    {
        var fund = Fund.Create(FundId.New(), "Цель", 1000m, Usd, null, null, null, null, D(2026, 1, 1));
        if (initialReserve > 0m)
        {
            fund.Reserve(Wallet, Account, Usd, initialReserve);
            var allocation = fund.Allocations.Single(a => a.AccountId == Account);
            typeof(FundAllocation).GetProperty("InitialAmount")?.SetValue(allocation, initialReserve);
        }

        return fund;
    }

    private static FundReservePlan LegacyPlan(Fund fund, decimal amount, DateOnly? start = null)
    {
        var plan = fund.AddReservePlan(FundReservePlanId.New(), PlanValues(amount, start ?? D(2026, 11, 15)), D(2026, 1, 1));
        typeof(FundReservePlan).GetProperty(nameof(FundReservePlan.TrackingStart))!.SetValue(plan, Cutoff);
        typeof(FundReservePlan).GetProperty(nameof(FundReservePlan.EffectiveFrom))!.SetValue(plan, Cutoff);
        typeof(FundReservePlan).GetProperty(nameof(FundReservePlan.ReconcileOnTrackingStart))!.SetValue(plan, true);
        return plan;
    }

    private static FundContributionExecution Reconcile(Fund fund, FundReservePlan plan, decimal total)
    {
        var key = new FundContributionKey(plan.Id.Value, plan.Revision, Cutoff);
        var record = fund.StartContributionExecution(key, FundContributionScheduleKind.ReservePlan, Account, Usd, plan.Amount, true);
        fund.ReconcileContribution(record, total);
        return record;
    }

    private static void Execute(Fund fund, FundContributionExecution record, decimal total)
    {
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

    // ---- Attribution of the initial reserve ----

    [Fact]
    public void One_initial_reserve_100_and_two_plans_of_100_the_second_cannot_reconcile_the_same_100()
    {
        var fund = LegacyFund(100m);
        var first = LegacyPlan(fund, 100m);
        var second = LegacyPlan(fund, 100m);

        Reconcile(fund, first, 100m);

        ((Action)(() => Reconcile(fund, second, 100m))).Should().Throw<FundContributionExceedsReserveException>()
            .WithMessage("*0*");
        fund.AllocatedOn(Account).Should().Be(100m, "a reconciliation creates no allocation");
    }

    [Fact]
    public void Partial_reconciliations_share_the_initial_reserve_and_a_correction_frees_it()
    {
        var fund = LegacyFund(100m);
        var first = LegacyPlan(fund, 100m);
        var second = LegacyPlan(fund, 100m);

        var firstRecord = Reconcile(fund, first, 60m);
        ((Action)(() => Reconcile(fund, second, 50m))).Should().Throw<FundContributionExceedsReserveException>();
        var secondRecord = Reconcile(fund, second, 40m);

        // The first is corrected down to 30 — the freed 30 can go to the second (40 → 70), not more.
        fund.ReconcileContribution(firstRecord, 30m);
        ((Action)(() => fund.ReconcileContribution(secondRecord, 71m))).Should().Throw<FundContributionExceedsReserveException>();
        fund.ReconcileContribution(secondRecord, 70m);

        (firstRecord.ExecutedAmount, secondRecord.ExecutedAmount).Should().Be((30m, 70m));
        fund.AllocatedOn(Account).Should().Be(100m);
    }

    [Fact]
    public void A_reserve_made_after_the_cutoff_is_not_attributed_to_the_legacy_occurrence()
    {
        var fund = LegacyFund(100m);
        var plan = LegacyPlan(fund, 300m);
        fund.Reserve(Wallet, Account, Usd, 200m); // a new manual reserve after the cutoff — not the initial fact

        ((Action)(() => Reconcile(fund, plan, 300m))).Should().Throw<FundContributionExceedsReserveException>();
        Reconcile(fund, plan, 100m).ExecutedAmount.Should().Be(100m);
    }

    [Fact]
    public void A_release_after_the_cutoff_does_not_rewrite_what_existed_on_the_cutoff()
    {
        var fund = LegacyFund(100m);
        var plan = LegacyPlan(fund, 100m);
        fund.Release(Account, 100m);

        Reconcile(fund, plan, 100m).ExecutedAmount.Should().Be(100m);
        fund.AllocatedOn(Account).Should().Be(0m);
    }

    [Fact]
    public void A_repeated_reconciliation_is_a_no_op_and_0_is_a_cancel()
    {
        var fund = LegacyFund(100m);
        var plan = LegacyPlan(fund, 100m);
        var record = Reconcile(fund, plan, 100m);
        fund.ClearDomainEvents();

        fund.ReconcileContribution(record, 100m);
        fund.DomainEvents.Should().BeEmpty("the same total again changes nothing");

        fund.ReconcileContribution(record, 0m);
        (record.ExecutedAmount, record.Status).Should().Be((0m, FundContributionStatus.Planned));
        fund.DomainEvents.OfType<FundContributionChanged>().Should().ContainSingle();
        fund.AllocatedOn(Account).Should().Be(100m);
    }

    [Fact]
    public void The_rest_of_a_partial_reconciliation_executed_as_a_new_reserve_is_kept_apart_from_the_reconciled_part()
    {
        var fund = LegacyFund(100m);
        var plan = LegacyPlan(fund, 100m);
        var record = Reconcile(fund, plan, 60m);

        Execute(fund, record, 100m); // the remaining 40 — a new reserve
        fund.AllocatedOn(Account).Should().Be(140m);

        // A correction of the reconciled part keeps the executed 40: 50 + 40.
        fund.ReconcileContribution(record, 50m);
        record.ExecutedAmount.Should().Be(90m);
        fund.AllocatedOn(Account).Should().Be(140m, "a reconciliation never changes the allocation");

        // An execution can undo only its own reserve, not the reconciled part.
        ((Action)(() => Execute(fund, record, 30m))).Should().Throw<FundContributionBelowReconciledException>();
        Execute(fund, record, 50m);
        fund.AllocatedOn(Account).Should().Be(100m);
    }

    // ---- The cutoff key survives: the change is allowed, the old obligation is kept (ADR-0023 §6, owner 2026-12-13) ----

    private static FundContributionKey CutoffKey(FundReservePlan plan) => new(plan.Id.Value, 1, Cutoff);

    private static IReadOnlyList<FundScheduledContribution> Schedule(Fund fund, FundStrategyContext? strategy = null) =>
        FundContributionSchedule.Build(fund, D(2026, 12, 16), D(2026, 12, 31), strategy).Contributions;

    [Fact]
    public void Cutoff_not_reconciled_a_change_of_the_start_on_the_16th_keeps_the_15th_under_revision_1_and_it_is_reconciled_by_the_old_key()
    {
        var fund = LegacyFund(100m);
        var plan = LegacyPlan(fund, 100m);

        fund.UpdateReservePlan(plan.Id, PlanValues(100m, D(2026, 11, 16)), D(2026, 12, 16));

        plan.Revision.Should().Be(2);
        var kept = Schedule(fund).Should().ContainSingle(c => c.Key.OriginalDate == Cutoff).Subject;
        (kept.Key, kept.Status, kept.OutstandingAmount, kept.ProjectionDate)
            .Should().Be((CutoffKey(plan), FundContributionStatus.NeedsReconciliation, 100m, D(2026, 12, 16)));
        Schedule(fund).Should().Contain(c => c.Key == new FundContributionKey(plan.Id.Value, 2, D(2026, 12, 16))
                                             && c.Status == FundContributionStatus.Planned);

        var record = fund.FindContributionExecution(CutoffKey(plan))!;
        record.Status.Should().Be(FundContributionStatus.NeedsReconciliation);
        fund.ReconcileContribution(record, 100m);

        (record.Key, record.ExecutedAmount, record.Status).Should().Be((CutoffKey(plan), 100m, FundContributionStatus.Executed));
        Schedule(fund).Should().NotContain(c => c.Key.OriginalDate == Cutoff);
        Schedule(fund).Should().OnlyContain(c => c.Status != FundContributionStatus.NeedsReconciliation);
        fund.AllocatedOn(Account).Should().Be(100m, "a reconciliation creates no allocation");
    }

    [Fact]
    public void Kept_obligation_reconciled_in_part_then_the_remainder_executed_the_mark_is_removed_only_by_the_reconciliation()
    {
        var fund = LegacyFund(100m);
        var plan = LegacyPlan(fund, 100m);
        fund.UpdateReservePlan(plan.Id, PlanValues(100m, D(2026, 11, 16)), D(2026, 12, 16));
        var record = fund.FindContributionExecution(CutoffKey(plan))!;

        ((Action)(() => Execute(fund, record, 100m))).Should().Throw<FundContributionNotExecutableException>()
            .WithMessage("*сверки*");
        fund.AllocatedOn(Account).Should().Be(100m);

        fund.ReconcileContribution(record, 60m);
        (record.Status, record.Outstanding).Should().Be((FundContributionStatus.PartiallyExecuted, 40m));
        Schedule(fund).Should().ContainSingle(c => c.Key == CutoffKey(plan)).Which.Status
            .Should().Be(FundContributionStatus.PartiallyExecuted);

        Execute(fund, record, 100m);
        (record.Status, record.ReconciledAmount).Should().Be((FundContributionStatus.Executed, 60m));
        fund.AllocatedOn(Account).Should().Be(140m, "only the remainder 40 is a new reserve");
    }

    [Fact]
    public void Kept_obligation_reconciled_as_not_executed_becomes_a_planned_remainder()
    {
        var fund = LegacyFund(100m);
        var plan = LegacyPlan(fund, 100m);
        fund.UpdateReservePlan(plan.Id, PlanValues(100m, D(2026, 11, 16)), D(2026, 12, 16));
        var record = fund.FindContributionExecution(CutoffKey(plan))!;
        fund.ClearDomainEvents();

        fund.ReconcileContribution(record, 0m);

        (record.Status, record.Outstanding).Should().Be((FundContributionStatus.Planned, 100m));
        fund.DomainEvents.OfType<FundContributionChanged>().Should().ContainSingle()
            .Which.Change.Should().Be(FundContributionChange.Reconciled);
        fund.ReconcileContribution(record, 0m);
        fund.DomainEvents.OfType<FundContributionChanged>().Should().ContainSingle("the same answer again changes nothing");
    }

    [Fact]
    public void Kept_obligation_cancelled_leaves_the_schedule_and_a_restored_one_needs_the_reconciliation_again()
    {
        var fund = LegacyFund(100m);
        var plan = LegacyPlan(fund, 100m);
        fund.UpdateReservePlan(plan.Id, PlanValues(100m, D(2026, 11, 16)), D(2026, 12, 16));

        fund.CancelContributionRemainder(CutoffKey(plan));
        fund.FindContributionExecution(CutoffKey(plan))!.Status.Should().Be(FundContributionStatus.RemainderCancelled);
        Schedule(fund).Should().NotContain(c => c.Key.OriginalDate == Cutoff);

        fund.RestoreContributionRemainder(CutoffKey(plan));
        Schedule(fund).Should().ContainSingle(c => c.Key == CutoffKey(plan)).Which.Status
            .Should().Be(FundContributionStatus.NeedsReconciliation);
    }

    [Fact]
    public void Frequency_change_and_an_end_date_before_the_cutoff_keep_the_obligation_too_and_a_later_revision_adds_nothing()
    {
        var fund = LegacyFund(100m);
        var once = LegacyPlan(fund, 100m);
        var ended = LegacyPlan(fund, 50m);

        fund.UpdateReservePlan(once.Id, PlanValues(100m, D(2026, 12, 20), FundReservePlanFrequency.Once), D(2026, 12, 16));
        fund.UpdateReservePlan(ended.Id, PlanValues(50m, D(2026, 11, 15), end: D(2026, 12, 1)), D(2026, 12, 16));
        fund.UpdateReservePlan(once.Id, PlanValues(100m, D(2026, 12, 21), FundReservePlanFrequency.Once), D(2026, 12, 17));

        once.Revision.Should().Be(3);
        ended.Revision.Should().Be(1, "an end date is not a new revision");
        fund.ContributionExecutions.Should().HaveCount(2);
        Schedule(fund).Where(c => c.Status == FundContributionStatus.NeedsReconciliation)
            .Select(c => (c.Key, c.OutstandingAmount))
            .Should().BeEquivalentTo(new[] { (CutoffKey(once), (decimal?)100m), (CutoffKey(ended), (decimal?)50m) });
    }

    [Fact]
    public void Amount_change_is_not_a_new_revision_the_cutoff_stays_a_regular_occurrence_without_a_record()
    {
        var fund = LegacyFund(100m);
        var plan = LegacyPlan(fund, 100m);

        fund.UpdateReservePlan(plan.Id, PlanValues(120m, D(2026, 11, 15)), D(2026, 12, 16));

        plan.Revision.Should().Be(1);
        fund.ContributionExecutions.Should().BeEmpty();
        Schedule(fund).Should().ContainSingle(c => c.Key == CutoffKey(plan) && c.Status == FundContributionStatus.NeedsReconciliation
                                                   && c.OutstandingAmount == 120m);
    }

    [Fact]
    public void Switching_to_an_automatic_strategy_keeps_the_unreconciled_cutoff_and_it_is_reconciled_by_its_key()
    {
        var fund = LegacyFund(100m);
        var plan = LegacyPlan(fund, 100m);

        fund.Update(
            "Цель", 1000m, Usd, null, null, null,
            new FundPlanningValues(null, 0, FundStrategy.Fixed, Wallet, Usd, 16, 50m, null), D(2026, 12, 16));

        fund.Strategy.Should().Be(FundStrategy.Fixed);
        Schedule(fund, new FundStrategyContext(900m, Account)).Should().ContainSingle(c => c.Key == CutoffKey(plan))
            .Which.Status.Should().Be(FundContributionStatus.NeedsReconciliation);

        fund.ReconcileContribution(fund.FindContributionExecution(CutoffKey(plan))!, 100m);
        Schedule(fund, new FundStrategyContext(900m, Account)).Should().NotContain(c => c.Key == CutoffKey(plan));
    }

    [Fact]
    public void Partially_reconciled_cutoff_allows_the_change_and_keeps_its_record_and_remainder()
    {
        var fund = LegacyFund(100m);
        var plan = LegacyPlan(fund, 100m);
        var record = Reconcile(fund, plan, 60m);

        fund.UpdateReservePlan(plan.Id, PlanValues(100m, D(2026, 11, 16)), D(2026, 12, 16));

        plan.Revision.Should().Be(2);
        fund.ContributionExecutions.Should().ContainSingle().Which.Should().BeSameAs(record);
        Schedule(fund).Should().ContainSingle(c => c.Key == CutoffKey(plan)).Which
            .Should().Match<FundScheduledContribution>(c => c.Status == FundContributionStatus.PartiallyExecuted && c.OutstandingAmount == 40m);
    }

    [Fact]
    public void Fully_reconciled_cutoff_allows_the_change_and_keeps_the_record()
    {
        var fund = LegacyFund(100m);
        var plan = LegacyPlan(fund, 100m);
        var record = Reconcile(fund, plan, 100m);

        fund.UpdateReservePlan(plan.Id, PlanValues(100m, D(2026, 11, 16)), D(2026, 12, 16));

        plan.Revision.Should().Be(2);
        fund.ContributionExecutions.Should().ContainSingle().Which.Should().BeSameAs(record);
        record.Key.Should().Be(new FundContributionKey(plan.Id.Value, 1, Cutoff));
    }
}
