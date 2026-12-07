namespace LupexWallet.Operations.Application;

/// <summary>
/// Read-only port published by Operations for Reporting (ADR-0017 §5, §8; ADR-0001 §2, way c): the full ledger of a date
/// range — transactions of every kind with their postings, transfers and stated-balance corrections included, for the
/// actual flows and the balance bridge of the financial plan. Unlike <see cref="IOperationFactsLookup.ListInRangeAsync"/>
/// (incomes, expenses and delta adjustments only) nothing is filtered by kind; the consumer decides the meaning of a
/// fact by <see cref="OperationFact.Kind"/> and the postings (ADR-0014 §4).
/// </summary>
public interface IOperationLedgerLookup
{
    /// <summary>
    /// Non-deleted transactions of every kind with <paramref name="from"/> ≤ OperationDate ≤ <paramref name="to"/>, one
    /// record per transaction with all its postings, ordered by OperationDate, then by creation. One query.
    /// </summary>
    Task<IReadOnlyList<OperationFact>> ListLedgerAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
}
