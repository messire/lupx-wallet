using FluentAssertions;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// Планы резервирования фонда (ADR-0017 §14): правило наступлений (Once/Monthly, короткий месяц, EndDate, окно),
/// проверки полей и изменения через агрегат Fund (закрытый фонд, события для аудита).
/// </summary>
public sealed class FundReservePlanTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly AccountId Account = new(Guid.NewGuid());

    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    private static IReadOnlyList<DateOnly> Occurrences(
        FundReservePlanFrequency frequency, DateOnly start, DateOnly? end, DateOnly from, DateOnly to) =>
        FundReservePlanSchedule.Occurrences(frequency, start, end, from, to).ToList();

    private static FundReservePlanValues Values(
        decimal amount = 100m,
        FundReservePlanFrequency frequency = FundReservePlanFrequency.Monthly,
        DateOnly? start = null,
        DateOnly? end = null) =>
        new(Account, Usd, amount, frequency, start ?? D(2026, 12, 10), end);

    private static Fund CreateFund() => Fund.Create(FundId.New(), "Отпуск", 1000m, Usd, null, null, null);

    // ---- Наступления ----

    [Fact]
    public void Once_OccursOnlyOnStartDate_WhenInsideTheWindow()
    {
        Occurrences(FundReservePlanFrequency.Once, D(2026, 12, 10), null, D(2026, 12, 1), D(2026, 12, 31))
            .Should().Equal(D(2026, 12, 10));
        Occurrences(FundReservePlanFrequency.Once, D(2026, 12, 10), null, D(2026, 12, 10), D(2026, 12, 10))
            .Should().Equal(D(2026, 12, 10));
        Occurrences(FundReservePlanFrequency.Once, D(2026, 12, 10), null, D(2026, 12, 11), D(2027, 12, 31)).Should().BeEmpty();
        Occurrences(FundReservePlanFrequency.Once, D(2026, 12, 10), null, D(2026, 11, 1), D(2026, 12, 9)).Should().BeEmpty();
    }

    [Fact]
    public void Monthly_OccursOnTheStartDay_EveryMonth_FromTheStart()
    {
        Occurrences(FundReservePlanFrequency.Monthly, D(2026, 12, 10), null, D(2026, 11, 1), D(2027, 3, 31))
            .Should().Equal(D(2026, 12, 10), D(2027, 1, 10), D(2027, 2, 10), D(2027, 3, 10));
    }

    [Fact]
    public void Monthly_On31st_FallsOnTheLastDayOfShortMonths_AndReturnsTo31st()
    {
        Occurrences(FundReservePlanFrequency.Monthly, D(2027, 1, 31), null, D(2027, 1, 1), D(2027, 5, 31))
            .Should().Equal(D(2027, 1, 31), D(2027, 2, 28), D(2027, 3, 31), D(2027, 4, 30), D(2027, 5, 31));
        Occurrences(FundReservePlanFrequency.Monthly, D(2028, 1, 30), null, D(2028, 2, 1), D(2028, 3, 31))
            .Should().Equal(D(2028, 2, 29), D(2028, 3, 30));
    }

    [Fact]
    public void Monthly_WindowStartsLater_SkipsEarlierOccurrences_IncludingAClampedDayBeforeFrom()
    {
        // Февральское наступление из 31-го приходится на 29.02.2028: окно с этой даты его включает, окно с 01.03 — нет.
        Occurrences(FundReservePlanFrequency.Monthly, D(2027, 10, 31), null, D(2028, 2, 29), D(2028, 3, 31))
            .Should().Equal(D(2028, 2, 29), D(2028, 3, 31));
        Occurrences(FundReservePlanFrequency.Monthly, D(2027, 10, 31), null, D(2028, 3, 1), D(2028, 3, 31))
            .Should().Equal(D(2028, 3, 31));
        Occurrences(FundReservePlanFrequency.Monthly, D(2026, 12, 15), null, D(2027, 2, 16), D(2027, 4, 15))
            .Should().Equal(D(2027, 3, 15), D(2027, 4, 15));
    }

    [Fact]
    public void Monthly_EndDate_IsTheLastPossibleOccurrence_Inclusive()
    {
        Occurrences(FundReservePlanFrequency.Monthly, D(2026, 12, 10), D(2027, 2, 10), D(2026, 12, 1), D(2027, 12, 31))
            .Should().Equal(D(2026, 12, 10), D(2027, 1, 10), D(2027, 2, 10));
        Occurrences(FundReservePlanFrequency.Monthly, D(2026, 12, 10), D(2027, 2, 9), D(2026, 12, 1), D(2027, 12, 31))
            .Should().Equal(D(2026, 12, 10), D(2027, 1, 10));
        Occurrences(FundReservePlanFrequency.Monthly, D(2026, 12, 10), D(2026, 12, 10), D(2026, 12, 1), D(2027, 12, 31))
            .Should().Equal(D(2026, 12, 10));
        Occurrences(FundReservePlanFrequency.Monthly, D(2026, 12, 10), D(2027, 2, 10), D(2027, 3, 1), D(2027, 12, 31))
            .Should().BeEmpty();
    }

    [Fact]
    public void EmptyOrInvertedWindow_GivesNothing()
    {
        Occurrences(FundReservePlanFrequency.Monthly, D(2026, 12, 10), null, D(2027, 1, 1), D(2026, 12, 31)).Should().BeEmpty();
        Occurrences(FundReservePlanFrequency.Monthly, D(2026, 12, 10), null, D(2026, 12, 11), D(2027, 1, 9)).Should().BeEmpty();
    }

    // ---- Проверки полей ----

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Validate_NonPositiveAmount_Throws(decimal amount)
    {
        var act = () => FundReservePlan.Validate(amount, FundReservePlanFrequency.Once, D(2026, 12, 10), null);

        act.Should().Throw<FundAmountMustBePositiveException>();
    }

    [Fact]
    public void Validate_EndDateWithOnce_Throws()
    {
        var act = () => FundReservePlan.Validate(1m, FundReservePlanFrequency.Once, D(2026, 12, 10), D(2026, 12, 31));

        act.Should().Throw<FundReservePlanEndDateNotAllowedException>();
    }

    [Fact]
    public void Validate_EndDateBeforeStart_Throws_EqualIsAllowed()
    {
        var before = () => FundReservePlan.Validate(1m, FundReservePlanFrequency.Monthly, D(2026, 12, 10), D(2026, 12, 9));
        var equal = () => FundReservePlan.Validate(1m, FundReservePlanFrequency.Monthly, D(2026, 12, 10), D(2026, 12, 10));

        before.Should().Throw<FundReservePlanEndDateBeforeStartException>();
        equal.Should().NotThrow();
    }

    [Fact]
    public void Validate_UnknownFrequency_Throws()
    {
        var act = () => FundReservePlan.Validate(1m, (FundReservePlanFrequency)7, D(2026, 12, 10), null);

        act.Should().Throw<FundReservePlanFrequencyInvalidException>();
    }

    // ---- Агрегат ----

    [Fact]
    public void Add_Update_Remove_ChangeThePlans_AndRaiseEventsWithOldAndNewValues()
    {
        var fund = CreateFund();
        fund.ClearDomainEvents();
        var id = FundReservePlanId.New();

        var plan = fund.AddReservePlan(id, Values());
        fund.ReservePlans.Should().ContainSingle().Which.Should().BeSameAs(plan);
        plan.FundId.Should().Be(fund.Id);
        fund.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<FundReservePlanCreated>()
            .Which.Values.Should().Be(Values());

        fund.ClearDomainEvents();
        fund.UpdateReservePlan(id, Values(amount: 250m, end: D(2027, 6, 10)));
        plan.Amount.Should().Be(250m);
        plan.EndDate.Should().Be(D(2027, 6, 10));
        var updated = fund.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<FundReservePlanUpdated>().Subject;
        updated.OldValues.Amount.Should().Be(100m);
        updated.NewValues.Amount.Should().Be(250m);

        fund.ClearDomainEvents();
        fund.RemoveReservePlan(id);
        fund.ReservePlans.Should().BeEmpty();
        fund.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<FundReservePlanDeleted>()
            .Which.OldValues.Amount.Should().Be(250m);
    }

    [Fact]
    public void Add_InvalidValues_Throws_AndAddsNothing()
    {
        var fund = CreateFund();

        var act = () => fund.AddReservePlan(FundReservePlanId.New(), Values(frequency: FundReservePlanFrequency.Once, end: D(2027, 1, 1)));

        act.Should().Throw<FundReservePlanEndDateNotAllowedException>();
        fund.ReservePlans.Should().BeEmpty();
    }

    [Fact]
    public void ClosedFund_PlansCannotBeAddedOrChanged_ButCanBeRemoved()
    {
        var fund = CreateFund();
        var id = FundReservePlanId.New();
        fund.AddReservePlan(id, Values());
        fund.Close();

        var add = () => fund.AddReservePlan(FundReservePlanId.New(), Values());
        var update = () => fund.UpdateReservePlan(id, Values(amount: 5m));

        add.Should().Throw<FundClosedException>();
        update.Should().Throw<FundClosedException>();
        fund.ReservePlans.Should().ContainSingle("закрытие фонда планы не удаляет (ADR-0017 §14)");

        fund.RemoveReservePlan(id);
        fund.ReservePlans.Should().BeEmpty();
    }

    [Fact]
    public void UnknownPlan_UpdateOrRemove_ThrowsNotFound()
    {
        var fund = CreateFund();

        var update = () => fund.UpdateReservePlan(FundReservePlanId.New(), Values());
        var remove = () => fund.RemoveReservePlan(FundReservePlanId.New());

        update.Should().Throw<FundReservePlanNotFoundException>();
        remove.Should().Throw<FundReservePlanNotFoundException>();
    }

    [Fact]
    public void ReservePlans_AreOrderedByCreation()
    {
        var fund = CreateFund();
        var first = fund.AddReservePlan(FundReservePlanId.New(), Values(amount: 1m));
        var second = fund.AddReservePlan(FundReservePlanId.New(), Values(amount: 2m));

        fund.ReservePlans.Should().Equal(first, second);
    }
}
