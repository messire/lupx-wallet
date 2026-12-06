namespace LupexWallet.Debts.Domain;

/// <summary>
/// Pure schedule rules of a loan (ADR-0010 §3): payments cover the earliest unpaid items first,
/// item statuses are derived, equal monthly payments can be generated.
/// </summary>
public static class LoanScheduleCalculator
{
    /// <summary>
    /// Distributes the counted paid total over the items in order. Matching every payment against the
    /// earliest unpaid items gives the same result as distributing their sum, which is why the sum is enough.
    /// </summary>
    public static IReadOnlyList<LoanScheduleItemState> Evaluate(
        IReadOnlyList<LoanScheduleEntry> orderedItems, decimal countedPaid, DateOnly today)
    {
        var pool = Math.Max(0m, countedPaid);
        var result = new List<LoanScheduleItemState>(orderedItems.Count);
        foreach (var item in orderedItems)
        {
            var paid = Math.Min(item.Amount, pool);
            pool -= paid;

            var status = paid >= item.Amount ? LoanScheduleItemStatus.Paid
                : item.DueDate < today ? LoanScheduleItemStatus.Overdue
                : paid > 0m ? LoanScheduleItemStatus.Partial
                : LoanScheduleItemStatus.Expected;

            result.Add(new LoanScheduleItemState(item.DueDate, item.Amount, paid, status));
        }

        return result;
    }

    /// <summary>The first item that is not fully paid (overdue ones included), or null.</summary>
    public static LoanScheduleItemState? NextPayment(IReadOnlyList<LoanScheduleItemState> states) =>
        states.FirstOrDefault(x => x.Status != LoanScheduleItemStatus.Paid);

    /// <summary>
    /// Full schedule of a loan for the financial plan (ADR-0017 §6, issue #58), evaluated against <paramref name="asOf"/>
    /// instead of the module's own "today". The schedule is limited by the amount to repay in the order
    /// (DueDate, Position): <c>payable_i = min(amount_i, amountToRepay − Σ payable_&lt;i)</c>, the rest of the item is
    /// over the limit (not owed, outside the identity). Counted payments cover the earliest items by their payable
    /// amounts (the same rule as <see cref="Evaluate"/>); what the schedule does not cover is an undated obligation,
    /// paid by the payments above <c>Σ payable</c>; payments above the amount to repay are an overpayment of it.
    /// A cancelled loan expects nothing: its unpaid part is cancelled, the payments stay. Every item keeps both statuses:
    /// <see cref="LoanScheduleItemProjection.Status"/> by the payable amount and
    /// <see cref="LoanScheduleItemProjection.OriginalStatus"/> as <see cref="Evaluate"/> gives it (the loan page).
    /// Identity of every item and of the undated obligation: <c>payable + overpaid = paid + remaining + cancelled</c>.
    /// </summary>
    /// <param name="orderedItems">The current schedule ordered by (DueDate, Position) — <see cref="Loan.OrderedSchedule"/>.</param>
    public static LoanScheduleProjection Project(
        IReadOnlyList<LoanScheduleEntry> orderedItems, decimal amountToRepay, decimal countedPaid, bool isCancelled, DateOnly asOf)
    {
        var paidTotal = Math.Max(0m, countedPaid);
        var limit = Math.Max(0m, amountToRepay);
        var originalStates = Evaluate(orderedItems, paidTotal, asOf);

        var items = new List<LoanScheduleItemProjection>(orderedItems.Count);
        var unassigned = limit;
        var pool = paidTotal;
        for (var i = 0; i < orderedItems.Count; i++)
        {
            var item = orderedItems[i];
            var payable = Math.Min(item.Amount, unassigned);
            unassigned -= payable;
            var paid = Math.Min(payable, pool);
            pool -= paid;

            var unpaid = payable - paid;
            var remaining = isCancelled ? 0m : unpaid;
            var cancelled = isCancelled ? unpaid : 0m;
            var isOverdue = remaining > 0m && item.DueDate < asOf;

            var status = payable <= 0m ? LoanScheduleItemProjectedStatus.OverLimit
                : paid >= payable ? LoanScheduleItemProjectedStatus.Paid
                : isCancelled ? LoanScheduleItemProjectedStatus.Cancelled
                : isOverdue ? LoanScheduleItemProjectedStatus.Overdue
                : paid > 0m ? LoanScheduleItemProjectedStatus.Partial
                : LoanScheduleItemProjectedStatus.Expected;

            items.Add(new LoanScheduleItemProjection(
                item.Position, item.DueDate, item.Amount, payable, item.Amount - payable, paid, remaining, cancelled,
                status, originalStates[i].Status, isOverdue));
        }

        // What the schedule does not cover is owed without a date; every payment above Σ payable goes to it.
        var unscheduled = unassigned;
        var unscheduledPaid = pool;
        var unscheduledUnpaid = Math.Max(0m, unscheduled - unscheduledPaid);
        return new LoanScheduleProjection(
            items,
            unscheduled,
            unscheduledPaid,
            isCancelled ? 0m : unscheduledUnpaid,
            isCancelled ? unscheduledUnpaid : 0m,
            Math.Max(0m, unscheduledPaid - unscheduled));
    }

    /// <summary>
    /// N equal monthly payments from <paramref name="firstPaymentDate"/> (day of month clamped to the
    /// month's last day). Each payment is the total divided by N, rounded down to 2 decimals; the last
    /// one takes the remainder so the schedule adds up to the total exactly.
    /// </summary>
    public static IReadOnlyList<LoanScheduleEntry> GenerateEqualMonthly(decimal total, DateOnly firstPaymentDate, int numberOfPayments)
    {
        if (numberOfPayments < 1 || numberOfPayments > Loan.MaxGeneratedPayments)
        {
            throw new LoanScheduleGenerationCountOutOfRangeException(Loan.MaxGeneratedPayments);
        }

        var regular = Math.Floor(total / numberOfPayments * 100m) / 100m;
        if (regular <= 0m)
        {
            throw new LoanScheduleItemAmountMustBePositiveException();
        }

        var entries = new List<LoanScheduleEntry>(numberOfPayments);
        for (var i = 0; i < numberOfPayments; i++)
        {
            var amount = i == numberOfPayments - 1 ? total - regular * (numberOfPayments - 1) : regular;
            entries.Add(new LoanScheduleEntry(firstPaymentDate.AddMonths(i), amount));
        }

        return entries;
    }
}

/// <summary>Full schedule of a loan for the financial plan (ADR-0017 §6) — <see cref="LoanScheduleCalculator.Project"/>.</summary>
/// <param name="Items">Schedule items in (DueDate, Position) order; two items of one date stay separate.</param>
/// <param name="UnscheduledAmount">Amount to repay not covered by the schedule: <c>amountToRepay − Σ payable</c> (no date).</param>
/// <param name="UnscheduledPaid">All counted payments above <c>Σ payable</c> (the overpayment included).</param>
/// <param name="UnscheduledRemaining">Still owed without a date (0 for a cancelled loan).</param>
/// <param name="UnscheduledCancelled">Unpaid undated part of a cancelled loan (0 otherwise).</param>
/// <param name="OverpaidAmount">Counted payments above the amount to repay: <c>max(0, UnscheduledPaid − UnscheduledAmount)</c>.</param>
public sealed record LoanScheduleProjection(
    IReadOnlyList<LoanScheduleItemProjection> Items,
    decimal UnscheduledAmount,
    decimal UnscheduledPaid,
    decimal UnscheduledRemaining,
    decimal UnscheduledCancelled,
    decimal OverpaidAmount);

/// <summary>A schedule item limited by the amount to repay (ADR-0017 §6). Identity: <c>Payable = Paid + Remaining + Cancelled</c>.</summary>
/// <param name="Position">Entered position in the current schedule version (with the loan — the item key).</param>
/// <param name="Amount">The item amount as entered (<c>originalAmount</c>, outside the identity).</param>
/// <param name="PayableAmount">Part of the item within the amount to repay (<c>assigned</c>).</param>
/// <param name="OverLimitAmount"><c>Amount − PayableAmount</c>: not owed, outside the identity.</param>
/// <param name="PaidAmount">Counted payments assigned to the item (never above <see cref="PayableAmount"/>).</param>
/// <param name="RemainingAmount">Still expected (0 for a cancelled loan).</param>
/// <param name="CancelledAmount">Unpaid part of an item of a cancelled loan (0 otherwise).</param>
/// <param name="Status">Status by the payable amount.</param>
/// <param name="OriginalStatus">Status by the entered amount, as <see cref="LoanScheduleCalculator.Evaluate"/> gives it on the loan page.</param>
/// <param name="IsOverdue">Something is still expected and the due date is before <c>asOf</c>.</param>
public sealed record LoanScheduleItemProjection(
    int Position,
    DateOnly DueDate,
    decimal Amount,
    decimal PayableAmount,
    decimal OverLimitAmount,
    decimal PaidAmount,
    decimal RemainingAmount,
    decimal CancelledAmount,
    LoanScheduleItemProjectedStatus Status,
    LoanScheduleItemStatus OriginalStatus,
    bool IsOverdue);
