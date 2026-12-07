using FluentAssertions;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Planning;

/// <summary>ADR-0019 §2, §8: invariants, period rules and lifecycle of the SpendingPlan aggregate.</summary>
public sealed class SpendingPlanTests
{
    private static readonly CurrencyId Rub = CurrencyId.New();
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);

    private static SpendingPlan Create(DateOnly start, DateOnly end, decimal amount = 1000m, string name = "Декабрь") =>
        SpendingPlan.Create(SpendingPlanId.New(), name, Rub, amount, start, end, [], [], Now);

    [Fact]
    public void ResolvePeriod_NoDates_FromAsOfToEndOfMonth()
    {
        SpendingPlan.ResolvePeriod(null, null, new DateOnly(2026, 12, 12)).Should().Be((new DateOnly(2026, 12, 12), new DateOnly(2026, 12, 31)));
        var (start, end) = SpendingPlan.ResolvePeriod(null, null, new DateOnly(2026, 12, 12));
        (end.DayNumber - start.DayNumber + 1).Should().Be(20);
    }

    [Fact]
    public void ResolvePeriod_LastDayOfMonth_OneDay() =>
        SpendingPlan.ResolvePeriod(null, null, new DateOnly(2026, 12, 31)).Should().Be((new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 31)));

    [Theory]
    [InlineData(2027, 2, 10, 28)]
    [InlineData(2028, 2, 10, 29)]
    public void ResolvePeriod_February_LeapYearAware(int year, int month, int day, int lastDay) =>
        SpendingPlan.ResolvePeriod(null, null, new DateOnly(year, month, day)).End.Should().Be(new DateOnly(year, month, lastDay));

    [Fact]
    public void ResolvePeriod_BothDates_KeptAsIs() =>
        SpendingPlan.ResolvePeriod(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 20), new DateOnly(2026, 11, 1))
            .Should().Be((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 20)));

    [Fact]
    public void ResolvePeriod_OnlyOneDate_Throws()
    {
        var asOf = new DateOnly(2026, 12, 1);
        FluentActions.Invoking(() => SpendingPlan.ResolvePeriod(asOf, null, asOf)).Should().Throw<SpendingPlanDatesTogetherException>();
        FluentActions.Invoking(() => SpendingPlan.ResolvePeriod(null, asOf, asOf)).Should().Throw<SpendingPlanDatesTogetherException>();
    }

    [Fact]
    public void Create_StartAfterEnd_Throws() =>
        FluentActions.Invoking(() => Create(new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 1)))
            .Should().Throw<SpendingPlanStartAfterEndException>();

    [Fact]
    public void Create_PeriodLongerThan366Days_Throws()
    {
        Create(new DateOnly(2028, 1, 1), new DateOnly(2028, 12, 31)).DaysTotal.Should().Be(366);
        FluentActions.Invoking(() => Create(new DateOnly(2027, 1, 1), new DateOnly(2028, 1, 2)))
            .Should().Throw<SpendingPlanPeriodTooLongException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_NonPositiveAmount_Throws(decimal amount) =>
        FluentActions.Invoking(() => Create(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2), amount))
            .Should().Throw<SpendingPlanAmountMustBePositiveException>();

    [Fact]
    public void Create_BlankName_Throws() =>
        FluentActions.Invoking(() => Create(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2), name: "  "))
            .Should().Throw<SpendingPlanNameRequiredException>();

    [Fact]
    public void Create_DedupesScopesInFirstOrder()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var plan = SpendingPlan.Create(SpendingPlanId.New(), " План ", Rub, 10m, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2), [a, b, a], [b, b], Now);

        plan.Name.Should().Be("План");
        plan.WalletIds.Should().Equal(a, b);
        plan.OperationTypeIds.Should().Equal(b);
        plan.DomainEvents.Should().ContainSingle(e => e is SpendingPlanCreated);
        plan.CreatedAt.Should().Be(Now);
        plan.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public void StatusAsOf_FutureActiveCompleted()
    {
        var plan = Create(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 20));
        plan.StatusAsOf(new DateOnly(2026, 12, 9)).Should().Be(SpendingPlanStatus.Future);
        plan.StatusAsOf(new DateOnly(2026, 12, 10)).Should().Be(SpendingPlanStatus.Active);
        plan.StatusAsOf(new DateOnly(2026, 12, 20)).Should().Be(SpendingPlanStatus.Active);
        plan.StatusAsOf(new DateOnly(2026, 12, 21)).Should().Be(SpendingPlanStatus.Completed);
    }

    [Fact]
    public void Finish_OnlyActive_SetsFinishedOn_KeepsBase()
    {
        var plan = Create(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 20));
        FluentActions.Invoking(() => plan.Finish(new DateOnly(2026, 12, 9), Now)).Should().Throw<SpendingPlanNotActiveException>();

        plan.Finish(new DateOnly(2026, 12, 12), Now);

        plan.FinishedOn.Should().Be(new DateOnly(2026, 12, 12));
        plan.EndDate.Should().Be(new DateOnly(2026, 12, 20));
        plan.Amount.Should().Be(1000m);
        plan.StatusAsOf(new DateOnly(2026, 12, 12)).Should().Be(SpendingPlanStatus.Completed);
        FluentActions.Invoking(() => plan.Finish(new DateOnly(2026, 12, 13), Now)).Should().Throw<SpendingPlanNotActiveException>();
    }

    [Fact]
    public void FinishedPlan_OnlyRenameAllowed()
    {
        var plan = Create(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 20));
        plan.Finish(new DateOnly(2026, 12, 12), Now);

        plan.Rename("Новое имя", Now);
        plan.Name.Should().Be("Новое имя");
        FluentActions.Invoking(() => plan.ChangeBase(Rub, 5m, plan.StartDate, plan.EndDate, [], [], Now))
            .Should().Throw<SpendingPlanFinishedException>();
    }

    [Fact]
    public void IsBaseChange_ComparesScopesAsSets()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var plan = SpendingPlan.Create(SpendingPlanId.New(), "П", Rub, 10m, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2), [a, b], [], Now);

        plan.IsBaseChange(Rub, 10m, plan.StartDate, plan.EndDate, [b, a], []).Should().BeFalse();
        plan.IsBaseChange(Rub, 11m, plan.StartDate, plan.EndDate, [a, b], []).Should().BeTrue();
        plan.IsBaseChange(Rub, 10m, plan.StartDate, plan.EndDate, [a], []).Should().BeTrue();
    }

    [Fact]
    public void MarkAsDeleted_SoftDeletes_AndRaisesEvent()
    {
        var plan = Create(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 20));
        var deletedAt = Now.AddHours(1);
        plan.MarkAsDeleted(deletedAt);

        plan.IsDeleted.Should().BeTrue();
        plan.DeletedAt.Should().Be(deletedAt);
        plan.UpdatedAt.Should().Be(deletedAt);
        plan.DomainEvents.Should().Contain(e => e is SpendingPlanDeleted);
        FluentActions.Invoking(() => plan.MarkAsDeleted(Now)).Should().Throw<SpendingPlanNotFoundException>();
    }
}
