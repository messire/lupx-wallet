namespace LupexWallet.Debts.Domain;

/// <summary>
/// Terms a loan schedule is generated from (ADR-0026 §2, issue #121): the monthly payment amount P, the first payment date
/// and exactly one of the number of payments N or the last payment date. Every item is P; the total is P × N — no division of
/// a total, no adjustment of the last item. Dates are <c>first.AddMonths(i)</c> (the day of the first payment is kept, a month
/// without it gets its last day: 31 Jan → 28/29 Feb → 31 Mar). With the last date, N is the number of calendar months between
/// the dates plus one and the last item is due exactly on the given date (31 Jan → 15 Apr: 31.01, 28/29.02, 31.03, 15.04).
/// </summary>
public sealed record LoanScheduleTerms(
    decimal MonthlyPaymentAmount, DateOnly FirstPaymentDate, int? NumberOfPayments, DateOnly? LastPaymentDate)
{
    /// <summary>Validates the terms and builds the schedule (positions 0..N-1). Nothing is stored by this call.</summary>
    public IReadOnlyList<LoanScheduleEntry> Generate()
    {
        if (MonthlyPaymentAmount <= 0m)
        {
            throw new LoanScheduleItemAmountMustBePositiveException();
        }

        if ((NumberOfPayments is null) == (LastPaymentDate is null))
        {
            throw new LoanScheduleTermsAmbiguousException();
        }

        var count = NumberOfPayments ?? CountByLastDate(FirstPaymentDate, LastPaymentDate!.Value);
        if (count < 1 || count > Loan.MaxGeneratedPayments)
        {
            throw new LoanScheduleGenerationCountOutOfRangeException(Loan.MaxGeneratedPayments);
        }

        try
        {
            _ = checked(MonthlyPaymentAmount * count);
        }
        catch (OverflowException)
        {
            throw new LoanScheduleTotalOverflowException();
        }

        var entries = new List<LoanScheduleEntry>(count);
        for (var i = 0; i < count; i++)
        {
            DateOnly due;
            try
            {
                due = LastPaymentDate is { } last && i == count - 1 ? last : FirstPaymentDate.AddMonths(i);
            }
            catch (ArgumentOutOfRangeException)
            {
                throw new LoanScheduleDateOutOfRangeException();
            }

            entries.Add(new LoanScheduleEntry(due, MonthlyPaymentAmount) { Position = i });
        }

        return entries;
    }

    /// <summary>
    /// The schedule of a loan being created (ADR-0026 §10, owner 2026-12-16): <see cref="Generate"/> with every item due
    /// strictly before <paramref name="today"/> (the business date of creation) marked executed — settled without any
    /// payment. Items due today or later are open.
    /// </summary>
    public IReadOnlyList<LoanScheduleEntry> GenerateForCreation(DateOnly today) =>
        Generate().Select(x => x.DueDate < today ? x with { IsExecuted = true } : x).ToList();

    private static int CountByLastDate(DateOnly first, DateOnly last)
    {
        if (last < first)
        {
            throw new LoanLastPaymentBeforeFirstException();
        }

        var months = (last.Year - first.Year) * 12 + (last.Month - first.Month);
        if (months == 0 && last != first)
        {
            throw new LoanTwoDatesInOneMonthException();
        }

        return months + 1;
    }
}
