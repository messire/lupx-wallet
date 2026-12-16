using LupexWallet.SharedKernel;

namespace LupexWallet.Debts.Application;

/// <summary>
/// Read-only port published by Debts for the financial plan of Reporting (ADR-0017 §6, §8; ADR-0001 §2, way c: owned by
/// the data owner, implemented in Debts.Infrastructure). Unlike <see cref="IDebtObligationsLookup"/> it returns every loan
/// (active, repaid and cancelled) with the full schedule limited by the amount to repay, evaluated against the given
/// <c>asOf</c> — never against the module's own "today". Paid amounts are derived from the current operation facts
/// (<see cref="PaymentFacts"/>), the same way the Debts API does.
/// </summary>
public interface ILoanScheduleSource
{
    /// <summary>All loans ordered by name, then id, each with its schedule items in (DueDate, Position) order.</summary>
    /// <param name="asOf">The date overdue items and statuses are evaluated against.</param>
    Task<IReadOnlyList<LoanScheduleView>> ListLoanSchedulesAsync(DateOnly asOf, CancellationToken cancellationToken);
}

/// <summary>
/// A loan with its full schedule (ADR-0017 §6, §8). Identity of every item and of the undated obligation:
/// <c>Payable + Overpaid = Paid + Executed + Remaining + Cancelled</c> (items are never overpaid; Executed — ADR-0026 §10).
/// </summary>
/// <param name="Status"><c>Active</c>, <c>Repaid</c> or <c>Cancelled</c> (ObligationStatus).</param>
/// <param name="CountedPaid">Sum of the counted payments (in the loan currency).</param>
/// <param name="UnscheduledAmount">Amount to repay not covered by the schedule — an obligation without a date.</param>
/// <param name="UnscheduledPaid">All counted payments above the schedule's payable sum (the overpayment included).</param>
/// <param name="UnscheduledRemaining">Still owed without a date (0 for a cancelled loan).</param>
/// <param name="UnscheduledCancelled">Unpaid undated part of a cancelled loan (0 otherwise).</param>
/// <param name="OverpaidAmount">Counted payments above the amount to repay.</param>
public sealed record LoanScheduleView(
    Guid LoanId,
    string Name,
    Guid CreditorId,
    string CreditorName,
    CurrencyId CurrencyId,
    decimal AmountToRepay,
    string Status,
    decimal CountedPaid,
    IReadOnlyList<LoanSchedulePaymentView> Payments,
    IReadOnlyList<LoanScheduleItemView> Items,
    decimal UnscheduledAmount,
    decimal UnscheduledPaid,
    decimal UnscheduledRemaining,
    decimal UnscheduledCancelled,
    decimal OverpaidAmount)
{
    /// <summary>R1b (ADR-0020 §2): wallet of the future payments; with the loan currency it names their account. Null — unknown.</summary>
    public WalletId? DefaultWalletId { get; init; }

    /// <summary>R1b (ADR-0020 §2): expense operation type the payments count against in budgets; null — not mapped.</summary>
    public OperationTypeId? ExpenseOperationTypeId { get; init; }
}

/// <summary>A payment linked to the loan.</summary>
/// <param name="Amount">
/// The operation's current amount when it is known and in the loan currency, otherwise null (as
/// <see cref="LinkedObligationPayment.Amount"/>).
/// </param>
/// <param name="IsCounted">The operation exists, is not deleted, is an expense and is in the loan currency.</param>
public sealed record LoanSchedulePaymentView(OperationId OperationId, decimal? Amount, bool IsCounted);

/// <summary>A schedule item limited by the amount to repay; key — (LoanId, Position) of the current schedule version.</summary>
/// <param name="Amount">The item amount as entered (<c>originalAmount</c>).</param>
/// <param name="PayableAmount">Part within the amount to repay (<c>assigned</c>).</param>
/// <param name="OverLimitAmount"><c>Amount − PayableAmount</c>, not owed.</param>
/// <param name="PaidAmount">Counted payments assigned to the item (<c>executed</c>).</param>
/// <param name="RemainingAmount">Still expected (0 for a cancelled loan).</param>
/// <param name="CancelledAmount">Unpaid part of an item of a cancelled loan.</param>
/// <param name="Status">By the payable amount: Paid, Partial, Overdue, Expected, OverLimit or Cancelled.</param>
/// <param name="OriginalStatus">By the entered amount, as on the loan page: Paid, Partial, Overdue or Expected.</param>
/// <param name="IsOverdue">Something is still expected and the due date is before <c>asOf</c>.</param>
public sealed record LoanScheduleItemView(
    int Position,
    DateOnly DueDate,
    decimal Amount,
    decimal PayableAmount,
    decimal OverLimitAmount,
    decimal PaidAmount,
    decimal RemainingAmount,
    decimal CancelledAmount,
    string Status,
    string OriginalStatus,
    bool IsOverdue)
{
    /// <summary>
    /// ADR-0026 §10: the payable part settled without payments by an executed item (0 otherwise). Identity:
    /// <c>Payable = Paid + Executed + Remaining + Cancelled</c>. Not a fact: no operation, nothing expected.
    /// </summary>
    public decimal ExecutedAmount { get; init; }

    /// <summary>ADR-0026 §10: executed item (status Paid, settled at creation without payments).</summary>
    public bool IsExecuted { get; init; }
}
