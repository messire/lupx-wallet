using FluentAssertions;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// Release blocker #97 (ADR-0020 §2, §4; ADR-0023 §2–§3): сверка legacy-планов привязывает только ещё не атрибутированный
/// начальный резерв счёта (резерв на дату перехода минус уже сверенное другими планами того же фонда на этом счёте), не
/// создаёт аллокацию, повторяема; исходный ключ сверки (cutoff) не исчезает при смене начала/частоты плана или стратегии —
/// такая смена отклоняется до сверки (вариант по умолчанию, ADR-0023 §6).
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

    // ---- The cutoff key survives (default: the change is rejected until the reconciliation) ----

    [Fact]
    public void Cutoff_not_reconciled_a_change_of_the_start_or_frequency_is_rejected_with_the_date()
    {
        var fund = LegacyFund(100m);
        var plan = LegacyPlan(fund, 100m);

        ((Action)(() => fund.UpdateReservePlan(plan.Id, PlanValues(100m, D(2026, 11, 16)), D(2026, 12, 16))))
            .Should().Throw<FundConflictException>().WithMessage("Сначала сверьте взнос от 15.12.2026*");
        ((Action)(() => fund.UpdateReservePlan(plan.Id, PlanValues(100m, D(2026, 11, 15), FundReservePlanFrequency.Once), D(2026, 12, 16))))
            .Should().Throw<FundConflictException>();
        ((Action)(() => fund.UpdateReservePlan(plan.Id, PlanValues(100m, D(2026, 11, 15), end: D(2026, 12, 1)), D(2026, 12, 16))))
            .Should().Throw<FundConflictException>("the end date would drop the cutoff occurrence");

        plan.Revision.Should().Be(1);
        fund.UpdateReservePlan(plan.Id, PlanValues(120m, D(2026, 11, 15)), D(2026, 12, 16)); // the amount is not a new revision
        FundContributionSchedule.Build(fund, D(2026, 12, 16), D(2026, 12, 31)).Contributions
            .Should().ContainSingle(c => c.Key == new FundContributionKey(plan.Id.Value, 1, Cutoff)
                                         && c.Status == FundContributionStatus.NeedsReconciliation);
    }

    [Fact]
    public void Cutoff_not_reconciled_switching_the_fund_to_an_automatic_strategy_is_rejected()
    {
        var fund = LegacyFund(100m);
        LegacyPlan(fund, 100m);

        ((Action)(() => fund.Update(
                "Цель", 1000m, Usd, null, null, null,
                new FundPlanningValues(null, 0, FundStrategy.Fixed, Wallet, Usd, 16, 50m, null), D(2026, 12, 16))))
            .Should().Throw<FundConflictException>().WithMessage("Сначала сверьте взнос от 15.12.2026*");
        fund.Strategy.Should().Be(FundStrategy.Manual);
    }

    [Fact]
    public void Partially_reconciled_cutoff_blocks_until_the_remainder_is_cancelled_then_the_old_key_is_kept()
    {
        var fund = LegacyFund(100m);
        var plan = LegacyPlan(fund, 100m);
        var record = Reconcile(fund, plan, 60m);

        ((Action)(() => fund.UpdateReservePlan(plan.Id, PlanValues(100m, D(2026, 11, 16)), D(2026, 12, 16))))
            .Should().Throw<FundConflictException>().WithMessage("*15.12.2026*");

        fund.CancelContributionRemainder(record.Key);
        fund.UpdateReservePlan(plan.Id, PlanValues(100m, D(2026, 11, 16)), D(2026, 12, 16));

        plan.Revision.Should().Be(2);
        fund.FindContributionExecution(new FundContributionKey(plan.Id.Value, 1, Cutoff)).Should().BeSameAs(record);
        (record.ExecutedAmount, record.Status).Should().Be((60m, FundContributionStatus.RemainderCancelled));

        // A restored remainder of the old revision is expected again under its original key.
        fund.RestoreContributionRemainder(record.Key);
        FundContributionSchedule.Build(fund, D(2026, 12, 16), D(2026, 12, 31)).Contributions
            .Should().ContainSingle(c => c.Key == record.Key && c.OutstandingAmount == 40m);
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
