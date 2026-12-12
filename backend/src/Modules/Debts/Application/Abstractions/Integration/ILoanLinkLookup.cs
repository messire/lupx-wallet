using LupexWallet.SharedKernel;

namespace LupexWallet.Debts.Application;

/// <summary>
/// Read-only port published by Debts for Planning (ADR-0020 §2, R1b; ADR-0001 §2, way c): what an explicit link of a planned
/// transaction to a loan needs to be validated — existence, currency, cancellation and the operations already linked to the
/// loan as payments (an execution of the plan by such an operation is compatible with a Confirmed link).
/// </summary>
public interface ILoanLinkLookup
{
    /// <summary>The loan or null when it does not exist.</summary>
    Task<LoanLinkInfo?> GetAsync(LoanId loanId, CancellationToken cancellationToken);
}

/// <param name="PaymentOperationIds">Operations linked to the loan as payments (deleted operations included).</param>
public sealed record LoanLinkInfo(LoanId LoanId, string Name, CurrencyId CurrencyId, bool IsCancelled, IReadOnlyList<OperationId> PaymentOperationIds);
