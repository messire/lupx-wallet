using LupexWallet.SharedKernel;

namespace LupexWallet.Debts.Application;

/// <summary>
/// Read-only port published by Debts (ADR-0001 §2, way c: owned by the data owner, implemented in
/// Debts.Infrastructure). Consumers: Funds (loan link validation, B9 payment lookup) and Reporting
/// (loans summary, upcoming payments, cash-flow forecast — ADR-0010 §7). Paid amounts are derived
/// from the current operation facts, the same way the Debts API does. Only loans: debts were merged
/// into funds (ADR-0010 B13).
/// </summary>
public interface IDebtObligationsLookup
{
    /// <summary>The loan, or null if it does not exist.</summary>
    Task<ObligationReference?> FindLoanAsync(Guid loanId, CancellationToken cancellationToken);

    /// <summary>The loan payment linked to the operation, or null if the operation pays no loan.</summary>
    Task<LinkedObligationPayment?> FindPaymentByOperationAsync(OperationId operationId, CancellationToken cancellationToken);

    /// <summary>Not cancelled loans with a remaining amount above zero.</summary>
    Task<IReadOnlyList<OpenObligation>> ListOpenObligationsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Not fully paid schedule items of open loans with DueDate ≤ <paramref name="to"/>, overdue
    /// ones included (no lower bound), ordered by due date. OutstandingAmount is limited by the loan's remaining
    /// amount spread over its unpaid items in schedule order; items left with nothing to pay are omitted.
    /// </summary>
    Task<IReadOnlyList<UnpaidLoanScheduleItem>> ListUnpaidScheduleItemsAsync(DateOnly to, CancellationToken cancellationToken);
}

public sealed record ObligationReference(Guid Id, CurrencyId CurrencyId, bool IsCancelled);

/// <param name="Amount">
/// What the payment's operation is worth now, in the loan currency: its current amount from the transaction facts
/// (issue #46, Р6 — the same rule as for a fund spending; the payment keeps no copy of the amount). Null when the
/// operation is now in another currency or its transaction is unknown (then the worth is not known).
/// </param>
/// <param name="IsObligationCancelled">The loan is cancelled.</param>
/// <param name="RemainingWithoutPayment">
/// What the obligation still needs when this payment does not count: the obligation amount minus the other counted
/// payments, never below zero (review v0.4.0, R3 — a restored payment releases a reserve only up to it).
/// </param>
public sealed record LinkedObligationPayment(
    Guid ObligationId, decimal? Amount, bool IsObligationCancelled, decimal RemainingWithoutPayment);

public sealed record OpenObligation(
    Guid Id, string Name, Guid CreditorId, string CreditorName, CurrencyId CurrencyId, decimal RemainingAmount);

/// <param name="Status">Never Paid: one of Partial, Overdue, Expected.</param>
/// <param name="Position">The item key with the loan (ADR-0026 §4): stable when amounts change; two items of one date differ by it.</param>
public sealed record UnpaidLoanScheduleItem(
    Guid LoanId,
    string LoanName,
    Guid CreditorId,
    string CreditorName,
    CurrencyId CurrencyId,
    DateOnly DueDate,
    decimal Amount,
    decimal PaidAmount,
    decimal OutstandingAmount,
    string Status,
    bool IsOverdue,
    int Position);
