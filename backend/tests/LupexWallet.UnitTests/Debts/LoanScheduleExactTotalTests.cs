using FluentAssertions;
using LupexWallet.Debts.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Debts;

/// <summary>
/// Review of issue #121: the exact Σ schedule (R1 — an overflow is a validation error, never a 500; R2 — a total that decimal
/// cannot hold exactly is rejected, never rounded), a change that changes nothing (R-121-3), positions never reused (N4).
/// </summary>
public sealed class LoanScheduleExactTotalTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly DateOnly Today = new(2026, 12, 16);
    private static readonly DateOnly First = new(2027, 1, 10);

    private static Loan TwelveBy500() => LoanFixtures.New(Eur, 500m, First, 12);

    [Fact]
    public void ExactTotal_SumsExactly_IgnoringTrailingZeros()
    {
        LoanScheduleAmounts.ExactTotal([0.1m, 0.2m, 500.000m]).Should().Be(500.3m);
        LoanScheduleAmounts.ExactTotal(0.333333m, 3).Should().Be(0.999999m);
        LoanScheduleAmounts.ExactTotal([]).Should().Be(0m);
    }

    [Fact]
    public void ExactTotal_TooLarge_IsOverflow_TooManyDigits_IsPrecision()
    {
        FluentActions.Invoking(() => LoanScheduleAmounts.ExactTotal([decimal.MaxValue, decimal.MaxValue]))
            .Should().Throw<LoanScheduleTotalOverflowException>();
        FluentActions.Invoking(() => LoanScheduleAmounts.ExactTotal(7.922816251426433759354395033m, 12))
            .Should().Throw<LoanScheduleAmountPrecisionException>("12 × P needs 29 significant digits — decimal would round it");
    }

    [Fact]
    public void Terms_TooPreciseMonthlyPayment_Rejected_NoSilentRounding()
    {
        FluentActions.Invoking(() => new LoanScheduleTerms(7.922816251426433759354395033m, First, 12, null).Generate())
            .Should().Throw<LoanScheduleAmountPrecisionException>();
        FluentActions.Invoking(() => LoanFixtures.New(Eur, 7.922816251426433759354395033m, First, 12))
            .Should().Throw<LoanScheduleAmountPrecisionException>();
    }

    [Theory]
    [InlineData(LoanScheduleAmountScope.Single)]
    [InlineData(LoanScheduleAmountScope.ThisAndFollowing)]
    public void AmountChange_Overflow_IsValidationError_NothingChanged(LoanScheduleAmountScope scope)
    {
        var loan = TwelveBy500();

        FluentActions.Invoking(() => loan.PlanAmountChange(0, decimal.MaxValue, scope, 0m, Today))
            .Should().Throw<LoanScheduleTotalOverflowException>();
        FluentActions.Invoking(() => loan.ChangeScheduleAmount(0, decimal.MaxValue, scope, 0m, Today, false))
            .Should().Throw<LoanScheduleTotalOverflowException>();
        loan.AmountToRepay.Amount.Should().Be(6000m);
        loan.DomainEvents.OfType<LoanScheduleChanged>().Should().BeEmpty();
    }

    [Fact]
    public void AmountChange_TooPrecise_IsRejected()
    {
        var loan = TwelveBy500();

        FluentActions.Invoking(() => loan.PlanAmountChange(
                0, 7.922816251426433759354395033m, LoanScheduleAmountScope.ThisAndFollowing, 0m, Today))
            .Should().Throw<LoanScheduleAmountPrecisionException>();
    }

    [Fact]
    public void Replace_Overflow_AndPrecision_AreValidationErrors()
    {
        var loan = TwelveBy500();
        var huge = new[]
        {
            new LoanScheduleItemInput(null, First, decimal.MaxValue),
            new LoanScheduleItemInput(null, First.AddMonths(1), decimal.MaxValue),
        };

        FluentActions.Invoking(() => loan.PlanReplace(huge, 0m, Today)).Should().Throw<LoanScheduleTotalOverflowException>();
        FluentActions.Invoking(() => loan.ReplaceSchedule(huge, 0m, Today, false)).Should().Throw<LoanScheduleTotalOverflowException>();

        var precise = new[]
        {
            new LoanScheduleItemInput(null, First, 7.922816251426433759354395033m),
            new LoanScheduleItemInput(null, First.AddMonths(1), 700m),
        };
        FluentActions.Invoking(() => loan.PlanReplace(precise, 0m, Today)).Should().Throw<LoanScheduleAmountPrecisionException>();
    }

    [Fact]
    public void AmountChange_SameAmount_AffectsNothing_WritesNothing()
    {
        var loan = TwelveBy500();

        var single = loan.ChangeScheduleAmount(3, 500m, LoanScheduleAmountScope.Single, 0m, Today, false);
        single.AffectedCount.Should().Be(0);
        loan.DomainEvents.OfType<LoanScheduleChanged>().Should().BeEmpty("a change that changes nothing is not written");

        loan.ChangeScheduleAmount(5, 600m, LoanScheduleAmountScope.Single, 0m, Today, false);
        var following = loan.PlanAmountChange(3, 600m, LoanScheduleAmountScope.ThisAndFollowing, 0m, Today);
        following.AffectedCount.Should().Be(8, "items 3..11 except item 5, which already is 600");
        following.Rows.Single(x => x.Position == 5).Affected.Should().BeFalse();
    }

    [Fact]
    public void Replace_RemovedPosition_IsNeverReused()
    {
        var loan = LoanFixtures.New(Eur, 100m, First, 3);
        var schedule = loan.OrderedSchedule();

        // PUT 1: the last item (position 2) is removed.
        loan.ReplaceSchedule(
            [new(schedule[0].Position, schedule[0].DueDate, 100m), new(schedule[1].Position, schedule[1].DueDate, 100m)],
            0m, Today, false);
        // PUT 2: a new item is added — it gets position 3, not the removed 2.
        loan.ReplaceSchedule(
            [new(0, schedule[0].DueDate, 100m), new(1, schedule[1].DueDate, 100m), new(null, schedule[2].DueDate, 150m)],
            0m, Today, false);

        loan.OrderedSchedule().Select(x => x.Position).Should().Equal(0, 1, 3);
        loan.AmountToRepay.Amount.Should().Be(350m);
    }
}
