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
/// <see cref="Postings"/>. The members marked <see cref="ObsoleteAttribute"/> are the pre-#46 shape kept only so
/// that the solution builds while streams S1–S5 switch over; they are derived from the target members and are
/// removed in the S6 cleanup.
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

    /// <summary>Pre-#46 shape. The kind is guessed by the old rules (sign of the delta) — the S1 implementation must use the target constructor.</summary>
    [Obsolete("Issue #46: use the constructor with OperationKind and PostingFact list. Removed in S6.")]
    public OperationFact(
        OperationId OperationId,
        WalletId WalletId,
        OperationTypeId? OperationTypeId,
        CurrencyId CurrencyId,
        decimal Amount,
        decimal AppliedDelta,
        DateOnly OperationDate,
        bool IsTransferLeg,
        bool IsCorrection,
        bool IsDeleted,
        AccountId AccountId,
        IReadOnlyList<OperationPartFact>? Parts = null)
        : this(
            OperationId,
            LegacyFacts.GuessKind(AppliedDelta, IsTransferLeg, IsCorrection, Parts),
            OperationTypeId,
            Amount,
            CurrencyId,
            OperationDate,
            IsDeleted,
            LegacyFacts.ToPostings(WalletId, AccountId, CurrencyId, AppliedDelta, IsTransferLeg, Parts))
    {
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
    public PostingFact PrimaryPosting => LegacyFacts.Primary(Postings);

    // ---- Pre-#46 members, derived from the postings. Removed in S6. ----

    [Obsolete("Issue #46: use PrimaryPosting.WalletId or Postings. Removed in S6.")]
    public WalletId WalletId => PrimaryPosting.WalletId;

    [Obsolete("Issue #46: use PrimaryPosting.AccountId or Postings. Removed in S6.")]
    public AccountId AccountId => PrimaryPosting.AccountId;

    [Obsolete("Issue #46: use PrimaryPosting.Amount or Postings. Removed in S6.")]
    public decimal AppliedDelta => PrimaryPosting.Amount;

    [Obsolete("Issue #46: use Kind == OperationKind.Transfer. Removed in S6.")]
    public bool IsTransferLeg => Kind == OperationKind.Transfer;

    [Obsolete("Issue #46: use Kind == OperationKind.StatedBalanceCorrection. Removed in S6.")]
    public bool IsCorrection => Kind == OperationKind.StatedBalanceCorrection;

    [Obsolete("Issue #46: use Postings with Role == Spill. Removed in S6.")]
    public IReadOnlyList<OperationPartFact> Parts => LegacyFacts.ToParts(Postings);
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

/// <summary>A spill part of an expense taken from another account (ADR-0012 §2, ADR-0013 §5).</summary>
/// <param name="Amount">Signed amount taken from the account, in the account currency (negative for an expense).</param>
/// <param name="CoveredAmount">Unsigned amount covered, in the operation currency.</param>
/// <param name="Rate">|Amount| / CoveredAmount — account-currency units per one operation-currency unit.</param>
[Obsolete("Issue #46: use PostingFact with Role == Spill. Removed in S6.")]
public sealed record OperationPartFact(
    AccountId AccountId,
    CurrencyId CurrencyId,
    decimal Amount,
    decimal CoveredAmount,
    decimal Rate,
    bool IsManualRate);

/// <summary>Bridges the pre-#46 contract members to postings while streams S1–S5 switch over. Removed in S6.</summary>
#pragma warning disable CS0618 // the bridge is the only legitimate user of the obsolete members
internal static class LegacyFacts
{
    public static OperationKind GuessKind(
        decimal appliedDelta, bool isTransferLeg, bool isCorrection, IReadOnlyList<OperationPartFact>? parts) =>
        isCorrection ? OperationKind.StatedBalanceCorrection
        : isTransferLeg ? OperationKind.Transfer
        : appliedDelta < 0m || (parts ?? []).Any(p => p.Amount < 0m) ? OperationKind.Expense
        : OperationKind.Income;

    public static IReadOnlyList<PostingFact> ToPostings(
        WalletId walletId, AccountId accountId, CurrencyId currencyId, decimal appliedDelta, bool isTransferLeg,
        IReadOnlyList<OperationPartFact>? parts)
    {
        var role = !isTransferLeg ? PostingRole.Main
            : appliedDelta < 0m ? PostingRole.TransferSource
            : PostingRole.TransferTarget;
        var postings = new List<PostingFact> { new(accountId, walletId, currencyId, appliedDelta, role) };
        postings.AddRange((parts ?? []).Select(p => new PostingFact(
            p.AccountId, walletId, p.CurrencyId, p.Amount, PostingRole.Spill, p.CoveredAmount, p.Rate, p.IsManualRate)));
        return postings;
    }

    public static IReadOnlyList<OperationPartFact> ToParts(IReadOnlyList<PostingFact> postings) => postings
        .Where(p => p.Role == PostingRole.Spill)
        .Select(p => new OperationPartFact(
            p.AccountId, p.CurrencyId, p.Amount, p.CoveredAmount ?? 0m, p.Rate ?? 0m, p.IsManualRate))
        .ToList();

    /// <summary>Main / TransferSource; a lone transfer leg built by the obsolete constructor has only its own posting.</summary>
    public static PostingFact Primary(IReadOnlyList<PostingFact> postings) =>
        postings.FirstOrDefault(p => p.Role.IsPrimary()) ?? postings[0];
}
#pragma warning restore CS0618
