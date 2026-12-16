namespace LupexWallet.Debts.Domain;

/// <summary>
/// Pure schedule rules of a loan (ADR-0010 §3): payments cover the earliest unpaid items first,
/// item statuses are derived. Generation from the terms — <see cref="LoanScheduleTerms"/> (ADR-0026 §2).
/// </summary>
public static class LoanScheduleCalculator
{
    /// <summary>
    /// Distributes the counted paid total over the items in order. Matching every payment against the
    /// earliest unpaid items gives the same result as distributing their sum, which is why the sum is enough.
    /// ADR-0026 §10: an executed item is Paid without payments (PaidAmount 0) and takes nothing from the pool.
    /// </summary>
    public static IReadOnlyList<LoanScheduleItemState> Evaluate(
        IReadOnlyList<LoanScheduleEntry> orderedItems, decimal countedPaid, DateOnly today)
    {
        var pool = Math.Max(0m, countedPaid);
        var result = new List<LoanScheduleItemState>(orderedItems.Count);
        foreach (var item in orderedItems)
        {
            if (item.IsExecuted)
            {
                result.Add(new LoanScheduleItemState(item.Position, item.DueDate, item.Amount, 0m, LoanScheduleItemStatus.Paid, true));
                continue;
            }

            var paid = Math.Min(item.Amount, pool);
            pool -= paid;

            var status = paid >= item.Amount ? LoanScheduleItemStatus.Paid
                : item.DueDate < today ? LoanScheduleItemStatus.Overdue
                : paid > 0m ? LoanScheduleItemStatus.Partial
                : LoanScheduleItemStatus.Expected;

            result.Add(new LoanScheduleItemState(item.Position, item.DueDate, item.Amount, paid, status));
        }

        return result;
    }

    /// <summary>The first item that is not fully paid (overdue ones included), or null.</summary>
    public static LoanScheduleItemState? NextPayment(IReadOnlyList<LoanScheduleItemState> states) =>
        states.FirstOrDefault(x => x.Status != LoanScheduleItemStatus.Paid);

    /// <summary>
    /// Full schedule of a loan for the financial plan (ADR-0017 §6, issue #58), evaluated against <paramref name="asOf"/>
    /// instead of the module's own "today". The schedule is limited by the amount to repay in the order
    /// (DueDate, Position): <c>payable_i = min(amount_i, amountToRepay − Σ payable_&lt;i)</c> (ADR-0026: for a loan that is not
    /// legacy the amount to repay is Σ schedule, so nothing is over the limit or unscheduled), the rest of the item is
    /// over the limit (not owed, outside the identity). Counted payments cover the earliest items by their payable
    /// amounts (the same rule as <see cref="Evaluate"/>); what the schedule does not cover is an undated obligation,
    /// paid by the payments above <c>Σ payable</c>; payments above the amount to repay are an overpayment of it.
    /// A cancelled loan expects nothing: its unpaid part is cancelled, the payments stay. Every item keeps both statuses:
    /// <see cref="LoanScheduleItemProjection.Status"/> by the payable amount and
    /// <see cref="LoanScheduleItemProjection.OriginalStatus"/> as <see cref="Evaluate"/> gives it (the loan page).
    /// Identity of every item and of the undated obligation: <c>payable + overpaid = paid + executed + remaining + cancelled</c>
    /// (ADR-0026 §10: an executed item is settled without payments, takes nothing from the payments and expects nothing).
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
            if (item.IsExecuted)
            {
                // ADR-0026 §10: settled without payments — nothing paid, expected or cancelled; takes nothing from the pool.
                items.Add(new LoanScheduleItemProjection(
                    item.Position, item.DueDate, item.Amount, payable, item.Amount - payable, 0m, 0m, 0m,
                    payable <= 0m ? LoanScheduleItemProjectedStatus.OverLimit : LoanScheduleItemProjectedStatus.Paid,
                    originalStates[i].Status, false)
                {
                    ExecutedAmount = payable,
                    IsExecuted = true,
                });
                continue;
            }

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

/// <summary>
/// A schedule item limited by the amount to repay (ADR-0017 §6). Identity: <c>Payable = Paid + Executed + Remaining + Cancelled</c>
/// (<see cref="ExecutedAmount"/> — ADR-0026 §10, non-zero only for an executed item).
/// </summary>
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
    bool IsOverdue)
{
    /// <summary>ADR-0026 §10: the payable part settled without payments by an executed item (0 for other items).</summary>
    public decimal ExecutedAmount { get; init; }

    /// <summary>ADR-0026 §10: the item is executed (settled at creation without payments).</summary>
    public bool IsExecuted { get; init; }
}
