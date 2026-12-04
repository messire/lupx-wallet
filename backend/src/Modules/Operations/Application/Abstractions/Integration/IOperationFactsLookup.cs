using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Read-only port published by Operations (ADR-0010, ADR-0014 §4): facts about financial transactions that other
/// modules link to (fund spendings, loan payments, plan executions) or aggregate (budget execution).
/// Consumers decide the meaning of a fact by <see cref="OperationFact.Kind"/> only — an expense is
/// <c>Kind == Expense</c>, never "a negative delta"; transfers and corrections are not expenses (issue #46, §1).
/// </summary>
public interface IOperationFactsLookup
{
    /// <summary>
    /// Transactions by id, including soft-deleted ones; unknown ids are omitted. An id of a former transfer leg
    /// (a posting id, ADR-0014 §5) is not resolved here — links of other modules point only to incomes and expenses.
    /// </summary>
    Task<IReadOnlyList<OperationFact>> GetByIdsAsync(
        IReadOnlyCollection<OperationId> operationIds, CancellationToken cancellationToken);

    /// <summary>
    /// Non-deleted transactions of kind Income, Expense or DeltaAdjustment (no transfers, no stated-balance
    /// corrections) with <paramref name="from"/> ≤ OperationDate ≤ <paramref name="to"/>.
    /// </summary>
    Task<IReadOnlyList<OperationFact>> ListInRangeAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

/// <summary>
/// A financial transaction as seen by other modules (ADR-0014 §4).
/// <para>
/// Target shape (issue #46): <see cref="OperationId"/>, <see cref="Kind"/>, <see cref="OperationTypeId"/>,
/// <see cref="Amount"/>, <see cref="CurrencyId"/>, <see cref="OperationDate"/>, <see cref="IsDeleted"/>,
/// <see cref="Postings"/>.
/// </para>
/// </summary>
public sealed record OperationFact
{
    /// <param name="amount">
    /// Amount of the user action in <paramref name="currencyId"/>, unsigned for Income/Expense/Transfer (for a transfer —
    /// the debited amount in the source currency), signed for DeltaAdjustment and StatedBalanceCorrection.
    /// </param>
    /// <param name="postings">All postings in their order: the primary one (Main / TransferSource) first.</param>
    public OperationFact(
        OperationId operationId,
        OperationKind kind,
        OperationTypeId? operationTypeId,
        decimal amount,
        CurrencyId currencyId,
        DateOnly operationDate,
        bool isDeleted,
        IReadOnlyList<PostingFact> postings)
    {
        OperationId = operationId;
        Kind = kind;
        OperationTypeId = operationTypeId;
        Amount = amount;
        CurrencyId = currencyId;
        OperationDate = operationDate;
        IsDeleted = isDeleted;
        Postings = postings;
    }

    public OperationId OperationId { get; init; }
    public OperationKind Kind { get; init; }

    /// <summary>Null for Transfer and StatedBalanceCorrection.</summary>
    public OperationTypeId? OperationTypeId { get; init; }

    public decimal Amount { get; init; }
    public CurrencyId CurrencyId { get; init; }
    public DateOnly OperationDate { get; init; }
    public bool IsDeleted { get; init; }
    public IReadOnlyList<PostingFact> Postings { get; init; }

    /// <summary>The Main posting, or TransferSource for a transfer (the transaction's own account and wallet).</summary>
    public PostingFact PrimaryPosting => PostingFacts.Primary(Postings);
}

/// <summary>
/// A posting of a transaction (ADR-0014 §1): a signed amount on one account in that account's currency.
/// </summary>
/// <param name="Amount">Signed, in <paramref name="CurrencyId"/> (the account currency); negative for an expense or a transfer debit.</param>
/// <param name="CoveredAmount">Spill only: unsigned amount covered, in the transaction currency.</param>
/// <param name="Rate">
/// Spill: |Amount| / CoveredAmount (account-currency units per one transaction-currency unit);
/// TransferTarget: target / source amount. Null for Main and TransferSource.
/// </param>
/// <param name="IsManualRate">The rate was entered by the user (ADR-0012 М2, М7) — Spill and TransferTarget only.</param>
public sealed record PostingFact(
    AccountId AccountId,
    WalletId WalletId,
    CurrencyId CurrencyId,
    decimal Amount,
    PostingRole Role,
    decimal? CoveredAmount = null,
    decimal? Rate = null,
    bool IsManualRate = false);

/// <summary>Helpers over a list of <see cref="PostingFact"/>.</summary>
internal static class PostingFacts
{
    /// <summary>The Main posting, or TransferSource for a transfer (ADR-0014 §1).</summary>
    public static PostingFact Primary(IReadOnlyList<PostingFact> postings) =>
        postings.FirstOrDefault(p => p.Role.IsPrimary()) ?? postings[0];
}
