using FluentAssertions;
using LupexWallet.Debts.Domain;
using Xunit;

namespace LupexWallet.UnitTests.Debts;

/// <summary>Generation of a schedule from the monthly payment and the term (ADR-0026 §2, issue #121, acceptance 1).</summary>
public sealed class LoanScheduleTermsTests
{
    private static IReadOnlyList<LoanScheduleEntry> Generate(decimal p, DateOnly first, int? n = null, DateOnly? last = null) =>
        new LoanScheduleTerms(p, first, n, last).Generate();

    [Fact]
    public void Count_500x12_TwelveItemsOf500_Total6000_DayKept()
    {
        var items = Generate(500m, new DateOnly(2027, 1, 15), n: 12);

        items.Should().HaveCount(12).And.OnlyContain(x => x.Amount == 500m);
        items.Sum(x => x.Amount).Should().Be(6000m);
        items.Select(x => x.Position).Should().Equal(Enumerable.Range(0, 12));
        items.Select(x => x.DueDate).Should().Equal(Enumerable.Range(0, 12).Select(i => new DateOnly(2027, 1, 15).AddMonths(i)));
    }

    [Fact]
    public void LastDate_MatchingTheCount_GivesTheSameSchedule()
    {
        var byCount = Generate(500m, new DateOnly(2027, 1, 15), n: 12);
        var byLast = Generate(500m, new DateOnly(2027, 1, 15), last: new DateOnly(2027, 12, 15));

        byLast.Select(x => (x.Position, x.DueDate, x.Amount)).Should().Equal(byCount.Select(x => (x.Position, x.DueDate, x.Amount)));
    }

    [Fact]
    public void Jan31_To_Apr15_LeapYear_FourItems_Feb29_LastExactlyAsGiven()
    {
        var items = Generate(100m, new DateOnly(2028, 1, 31), last: new DateOnly(2028, 4, 15));

        items.Select(x => x.DueDate).Should().Equal(
            new DateOnly(2028, 1, 31), new DateOnly(2028, 2, 29), new DateOnly(2028, 3, 31), new DateOnly(2028, 4, 15));
        items.Should().OnlyContain(x => x.Amount == 100m);
    }

    [Fact]
    public void Jan31_ByCount_NonLeapYear_ClampsToFeb28_ThenBackTo31()
    {
        Generate(100m, new DateOnly(2027, 1, 31), n: 3).Select(x => x.DueDate)
            .Should().Equal(new DateOnly(2027, 1, 31), new DateOnly(2027, 2, 28), new DateOnly(2027, 3, 31));
    }

    [Fact]
    public void SinglePayment_ByCountOrSameLastDate()
    {
        var first = new DateOnly(2027, 5, 10);
        Generate(700m, first, n: 1).Should().ContainSingle().Which.Should().Be(new LoanScheduleEntry(first, 700m));
        Generate(700m, first, last: first).Should().ContainSingle().Which.DueDate.Should().Be(first);
    }

    [Fact]
    public void Count600_IsTheUpperBound()
    {
        var items = Generate(1m, new DateOnly(2027, 1, 1), n: 600);
        items.Should().HaveCount(600);
        items[^1].DueDate.Should().Be(new DateOnly(2076, 12, 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(601)]
    public void InvalidCount_Throws(int n) =>
        FluentActions.Invoking(() => Generate(100m, new DateOnly(2027, 1, 1), n: n))
            .Should().Throw<LoanScheduleGenerationCountOutOfRangeException>();

    [Fact]
    public void LastDateBeyond600Months_Throws() =>
        FluentActions.Invoking(() => Generate(100m, new DateOnly(2027, 1, 1), last: new DateOnly(2077, 1, 1)))
            .Should().Throw<LoanScheduleGenerationCountOutOfRangeException>();

    [Fact]
    public void BothOrNeitherTermVariant_Throws()
    {
        FluentActions.Invoking(() => Generate(100m, new DateOnly(2027, 1, 1), n: 3, last: new DateOnly(2027, 3, 1)))
            .Should().Throw<LoanScheduleTermsAmbiguousException>();
        FluentActions.Invoking(() => Generate(100m, new DateOnly(2027, 1, 1)))
            .Should().Throw<LoanScheduleTermsAmbiguousException>();
    }

    [Fact]
    public void LastBeforeFirst_Throws() =>
        FluentActions.Invoking(() => Generate(100m, new DateOnly(2027, 3, 1), last: new DateOnly(2027, 2, 28)))
            .Should().Throw<LoanLastPaymentBeforeFirstException>();

    [Fact]
    public void TwoDifferentDatesInOneMonth_Throws() =>
        FluentActions.Invoking(() => Generate(100m, new DateOnly(2027, 3, 1), last: new DateOnly(2027, 3, 20)))
            .Should().Throw<LoanTwoDatesInOneMonthException>();

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void NonPositiveAmount_Throws(int amount) =>
        FluentActions.Invoking(() => Generate(amount, new DateOnly(2027, 1, 1), n: 3))
            .Should().Throw<LoanScheduleItemAmountMustBePositiveException>();

    [Fact]
    public void TotalOverflow_Throws() =>
        FluentActions.Invoking(() => Generate(decimal.MaxValue / 2m, new DateOnly(2027, 1, 1), n: 3))
            .Should().Throw<LoanScheduleTotalOverflowException>();

    [Fact]
    public void HighPrecisionAmount_KeptAsIs_TotalIsPTimesN()
    {
        var items = Generate(0.333333m, new DateOnly(2027, 1, 1), n: 3);
        items.Should().OnlyContain(x => x.Amount == 0.333333m);
        items.Sum(x => x.Amount).Should().Be(0.999999m, "no division of a total, no adjustment of the last item");
    }
}
