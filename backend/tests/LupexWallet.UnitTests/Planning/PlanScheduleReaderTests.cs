using FluentAssertions;
using LupexWallet.Operations.Application;
using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using NSubstitute;
using Xunit;
using static LupexWallet.UnitTests.Planning.PlanningTestData;

namespace LupexWallet.UnitTests.Planning;

/// <summary>
/// Issue #58, P1.1 (ADR-0017 §2, §5, §8): полное расписание планов для финансового плана — повторы и границы месяцев,
/// перенос, исполнение, пропуск, завершение, переплата и просрочка относительно переданного asOf. Каждая позиция
/// удовлетворяет тождеству assigned + overpaid = executed + remaining + cancelled.
/// </summary>
public sealed class PlanScheduleReaderTests
{
    private static readonly DateOnly AsOf = D(2026, 12, 6);

    private readonly IOperationFactsLookup _facts = Substitute.For<IOperationFactsLookup>();
    private readonly HashSet<OperationId> _deleted = [];
    private readonly Dictionary<OperationId, OperationKind> _kinds = [];

    public PlanScheduleReaderTests()
    {
        // Execution operations are live facts of the plan's kind and currency, with the amount recorded by Execute.
        _facts.GetByIdsAsync(Arg.Any<IReadOnlyCollection<OperationId>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<IReadOnlyCollection<OperationId>>()
                .Where(RecordedFacts.ContainsKey)
                .Select(id => new OperationFact(
                    id, _kinds.GetValueOrDefault(id, OperationKind.Expense), new OperationTypeId(Guid.NewGuid()),
                    RecordedFacts[id].Amount, Currency, AsOf, _deleted.Contains(id), []))
                .ToList());
    }

    private PlanScheduleReader Reader => new(new PlannedOccurrenceReader(_facts, TestBusinessDate.Utc));

    private Task<IReadOnlyList<PlanScheduleItem>> ScheduleAsync(
        DateOnly from, DateOnly to, DateOnly? asOf = null, params PlannedTransaction[] plans) =>
        Reader.ListScheduleAsync(plans, from, to, asOf ?? AsOf, CancellationToken.None);

    private static PlannedTransaction Plan(DateOnly start, RecurrenceRule? rule, decimal amount = 100m,
        PlannedDirection direction = PlannedDirection.Expense) =>
        PlannedTransaction.Create(
            PlannedTransactionId.New(), new OperationTypeId(Guid.NewGuid()), direction, amount, Currency, null, null, start, rule);

    private static void IdentityHolds(IEnumerable<PlanScheduleItem> items)
    {
        foreach (var item in items)
        {
            (item.PlannedAmount + item.OverpaidAmount).Should().Be(
                item.ExecutedAmount + item.ExpectedAmount + item.CancelledAmount,
                $"тождество позиции {item.PlannedTransactionId}/{item.OccurrenceDate} (ADR-0017 §5)");
        }
    }

    [Fact]
    public async Task MonthlyRepeats_AllExpected_PastOnesOverdueRelativeToAsOf()
    {
        var plan = Monthly(D(2026, 10, 15), amount: 100m);

        var items = await ScheduleAsync(D(2026, 10, 1), D(2027, 1, 31), plans: plan);

        items.Select(i => i.EffectiveDate).Should().Equal(D(2026, 10, 15), D(2026, 11, 15), D(2026, 12, 15), D(2027, 1, 15));
        items.Should().OnlyContain(i => i.OccurrenceStatus == PlanScheduleOccurrenceStatus.Expected
            && i.PlanStatus == PlanScheduleStatus.Active && i.Direction == PlanScheduleDirection.Expense
            && i.PlannedAmount == 100m && i.ExpectedAmount == 100m && i.CancelledAmount == 0m && i.OverpaidAmount == 0m);
        items.Select(i => i.IsOverdue).Should().Equal(true, true, false, false);
        IdentityHolds(items);
    }

    [Fact]
    public async Task Overdue_DependsOnPassedAsOf_NotOnTheClock()
    {
        var plan = Monthly(D(2030, 1, 10), amount: 100m);

        var before = await ScheduleAsync(D(2030, 1, 1), D(2030, 1, 31), asOf: D(2030, 1, 10), plans: plan);
        var after = await ScheduleAsync(D(2030, 1, 1), D(2030, 1, 31), asOf: D(2030, 1, 11), plans: plan);

        before.Single().IsOverdue.Should().BeFalse("наступление в день asOf ещё не просрочено");
        after.Single().IsOverdue.Should().BeTrue();
    }

    [Fact]
    public async Task DayOfMonth31_FallsOnLastDayOfShortMonths_AndFebruaryOfLeapYear()
    {
        var plan = Plan(D(2027, 1, 31), RecurrenceRule.Create(RecurrenceFrequency.Monthly, 1, null, null, dayOfMonth: 31));

        var common = await ScheduleAsync(D(2027, 1, 1), D(2027, 4, 30), plans: plan);
        var leap = await ScheduleAsync(D(2028, 2, 1), D(2028, 2, 29), plans: plan);

        common.Select(i => i.OccurrenceDate).Should().Equal(D(2027, 1, 31), D(2027, 2, 28), D(2027, 3, 31), D(2027, 4, 30));
        leap.Single().OccurrenceDate.Should().Be(D(2028, 2, 29));
        IdentityHolds(common.Concat(leap));
    }

    [Fact]
    public async Task YearlyOnLeapDay_FallsOn28FebruaryInCommonYears()
    {
        var plan = Plan(D(2028, 2, 29), RecurrenceRule.Create(RecurrenceFrequency.Yearly, 1, null, null));

        var items = await ScheduleAsync(D(2028, 1, 1), D(2032, 12, 31), plans: plan);

        items.Select(i => i.OccurrenceDate).Should().Equal(
            D(2028, 2, 29), D(2029, 2, 28), D(2030, 2, 28), D(2031, 2, 28), D(2032, 2, 29));
    }

    [Fact]
    public async Task RecurrenceCount_LimitsOccurrences()
    {
        var plan = Plan(D(2026, 11, 1), RecurrenceRule.Create(RecurrenceFrequency.Monthly, 1, null, 3));

        var items = await ScheduleAsync(D(2026, 1, 1), D(2027, 12, 31), plans: plan);

        items.Select(i => i.OccurrenceDate).Should().Equal(D(2026, 11, 1), D(2026, 12, 1), D(2027, 1, 1));
    }

    [Fact]
    public async Task MovedAcrossMonths_BelongsToMonthOfEffectiveDate_KeyUnchanged()
    {
        var plan = Monthly(D(2026, 12, 31), amount: 100m);
        plan.MoveOccurrence(Current(plan, D(2026, 12, 31)), D(2027, 1, 2));

        var december = await ScheduleAsync(D(2026, 12, 1), D(2026, 12, 31), plans: plan);
        var january = await ScheduleAsync(D(2027, 1, 1), D(2027, 1, 31), plans: plan);

        december.Should().BeEmpty();
        january.Select(i => (i.OccurrenceDate, i.EffectiveDate)).Should().Equal(
            (D(2026, 12, 31), D(2027, 1, 2)), (D(2027, 1, 31), D(2027, 1, 31)));
        january[0].PlannedTransactionId.Should().Be(plan.Id);
        january[0].IsMoved.Should().BeTrue();
        january[1].IsMoved.Should().BeFalse();
        IdentityHolds(january);
    }

    [Fact]
    public async Task PartialExecution_100_40_60()
    {
        var plan = Monthly(D(2026, 12, 10), amount: 100m);
        var operationId = Execute(plan, D(2026, 12, 10), 40m);

        var item = (await ScheduleAsync(D(2026, 12, 1), D(2026, 12, 31), plans: plan)).Single();

        item.OccurrenceStatus.Should().Be(PlanScheduleOccurrenceStatus.PartiallyExecuted);
        (item.PlannedAmount, item.ExecutedAmount, item.ExpectedAmount, item.CancelledAmount, item.OverpaidAmount)
            .Should().Be((100m, 40m, 60m, 0m, 0m));
        item.Executions.Should().Equal(new PlanScheduleExecution(operationId, 40m, IsCounted: true));
        IdentityHolds([item]);
    }

    [Fact]
    public async Task Skipped_CancelsAssigned_ExpectsNothing()
    {
        var plan = Monthly(D(2026, 12, 10), amount: 100m);
        plan.SkipOccurrence(Current(plan, D(2026, 12, 10)));

        var item = (await ScheduleAsync(D(2026, 12, 1), D(2026, 12, 31), plans: plan)).Single();

        item.OccurrenceStatus.Should().Be(PlanScheduleOccurrenceStatus.Skipped);
        (item.PlannedAmount, item.ExecutedAmount, item.ExpectedAmount, item.CancelledAmount).Should().Be((100m, 0m, 0m, 100m));
        item.IsOverdue.Should().BeFalse();
        IdentityHolds([item]);
    }

    [Fact]
    public async Task SkippedAfterPartialExecution_CancelsTheRest()
    {
        var plan = Monthly(D(2026, 12, 10), amount: 100m);
        Execute(plan, D(2026, 12, 10), 40m);
        plan.SkipOccurrence(Current(plan, D(2026, 12, 10)));

        var item = (await ScheduleAsync(D(2026, 12, 1), D(2026, 12, 31), plans: plan)).Single();

        (item.PlannedAmount, item.ExecutedAmount, item.ExpectedAmount, item.CancelledAmount).Should().Be((100m, 40m, 0m, 60m));
        IdentityHolds([item]);
    }

    [Fact]
    public async Task FinishedAfterPartialExecution_100_40_Cancelled60_Expected0()
    {
        var plan = Monthly(D(2026, 11, 10), amount: 100m);
        plan.SkipOccurrence(Current(plan, D(2026, 11, 10)));
        Execute(plan, D(2026, 12, 10), 40m);
        plan.Finish();

        var items = await ScheduleAsync(D(2026, 10, 1), D(2027, 2, 28), plans: plan);

        // Q3 option A: not executed occurrences of a finished plan are not shown; its stored skip is (ADR-0017 §5).
        items.Select(i => i.OccurrenceDate).Should().Equal(D(2026, 11, 10), D(2026, 12, 10));
        items.Should().OnlyContain(i => i.PlanStatus == PlanScheduleStatus.Finished && !i.IsOverdue);
        var skipped = items[0];
        (skipped.PlannedAmount, skipped.ExecutedAmount, skipped.ExpectedAmount, skipped.CancelledAmount)
            .Should().Be((100m, 0m, 0m, 100m));
        var partial = items[1];
        partial.OccurrenceStatus.Should().Be(PlanScheduleOccurrenceStatus.PartiallyExecuted);
        (partial.PlannedAmount, partial.ExecutedAmount, partial.ExpectedAmount, partial.CancelledAmount, partial.OverpaidAmount)
            .Should().Be((100m, 40m, 0m, 60m, 0m));
        IdentityHolds(items);
    }

    [Fact]
    public async Task FinishedPlan_OldReaderOverload_StillHidesStoredSkips()
    {
        var plan = Monthly(D(2026, 11, 10), amount: 100m);
        plan.SkipOccurrence(Current(plan, D(2026, 11, 10)));
        plan.Finish();

        var occurrences = await new PlannedOccurrenceReader(_facts, TestBusinessDate.Utc)
            .ProjectAsync([plan], D(2026, 11, 1), D(2026, 11, 30), CancellationToken.None);

        occurrences.Should().BeEmpty("прежнее поведение GET /planned-occurrences и ListExpectedAsync не меняется");
    }

    [Fact]
    public async Task Overpaid_120On100_IsSeparate_RemainingZero()
    {
        var plan = Monthly(D(2026, 12, 2), amount: 100m);
        Execute(plan, D(2026, 12, 2), 120m);

        var item = (await ScheduleAsync(D(2026, 12, 1), D(2026, 12, 31), plans: plan)).Single();

        item.OccurrenceStatus.Should().Be(PlanScheduleOccurrenceStatus.Executed);
        (item.PlannedAmount, item.ExecutedAmount, item.ExpectedAmount, item.CancelledAmount, item.OverpaidAmount)
            .Should().Be((100m, 120m, 0m, 0m, 20m));
        IdentityHolds([item]);
    }

    [Fact]
    public async Task DeletedExecution_IsNotCounted_OccurrenceExpectedAgain()
    {
        var plan = Monthly(D(2026, 12, 2), amount: 100m, direction: PlannedDirection.Income);
        var operationId = Execute(plan, D(2026, 12, 2), 100m);
        _kinds[operationId] = OperationKind.Income;
        _deleted.Add(operationId);

        var item = (await ScheduleAsync(D(2026, 12, 1), D(2026, 12, 31), plans: plan)).Single();

        item.Direction.Should().Be(PlanScheduleDirection.Income);
        item.Executions.Should().Equal(new PlanScheduleExecution(operationId, 0m, IsCounted: false));
        (item.ExecutedAmount, item.ExpectedAmount).Should().Be((0m, 100m));
        item.IsOverdue.Should().BeTrue();
        IdentityHolds([item]);
    }

    [Fact]
    public async Task OutstandingBefore_ActivePlansStillExpected_WithoutLowerBound()
    {
        var old = Monthly(D(2024, 1, 15), amount: 50m);
        Execute(old, D(2024, 2, 15), 50m);
        old.SkipOccurrence(Current(old, D(2024, 3, 15)));
        Execute(old, D(2024, 4, 15), 20m);
        // Moved before the plan start: still read (the lower bound is the earliest moved-to date).
        old.MoveOccurrence(Current(old, D(2024, 5, 15)), D(2023, 12, 1));
        var finished = Monthly(D(2024, 1, 10), amount: 70m);
        Execute(finished, D(2024, 1, 10), 10m);
        finished.Finish();

        var before = D(2024, 6, 1);
        var items = await Reader.ListOutstandingBeforeAsync([old, finished], before, AsOf, CancellationToken.None);

        items.Select(i => (i.OccurrenceDate, i.EffectiveDate, i.ExpectedAmount)).Should().Equal(
            (D(2024, 5, 15), D(2023, 12, 1), 50m),
            (D(2024, 1, 15), D(2024, 1, 15), 50m),
            (D(2024, 4, 15), D(2024, 4, 15), 30m));
        items.Should().OnlyContain(i => i.PlannedTransactionId == old.Id && i.IsOverdue && i.EffectiveDate < before);
        IdentityHolds(items);
    }

    [Fact]
    public async Task OutstandingBefore_NoActivePlans_IsEmpty()
    {
        var finished = Monthly(D(2024, 1, 10));
        finished.Finish();

        (await Reader.ListOutstandingBeforeAsync([finished], AsOf, AsOf, CancellationToken.None)).Should().BeEmpty();
        (await Reader.ListOutstandingBeforeAsync([], AsOf, AsOf, CancellationToken.None)).Should().BeEmpty();
    }
}
