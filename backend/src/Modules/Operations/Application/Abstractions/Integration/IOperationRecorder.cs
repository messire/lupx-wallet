using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Writing port published by Operations for modules that record a real income or expense as part of
/// their own command (ADR-0010: loan payment, fund spending, execution of a planned transaction).
/// Runs the regular CreateOperation use case inside the caller's transaction, so balance,
/// balance history and audit behave exactly as for an operation created through the API.
/// The kind of the recorded transaction is the behavior of <see cref="OperationRecordRequest.OperationTypeId"/>
/// (Income or Expense; ADR-0014 §2). Transfers and stated balances are never recorded through this port.
/// </summary>
public interface IOperationRecorder
{
    /// <summary>
    /// Records a transaction in <see cref="OperationRecordRequest.CurrencyId"/> on the wallet's account of that
    /// currency (created when missing, К1); an expense is spilled over the other accounts exactly as POST /operations
    /// does, or by the explicit <see cref="OperationRecordRequest.Parts"/>.
    /// </summary>
    Task<RecordedOperation> RecordAsync(OperationRecordRequest request, CancellationToken cancellationToken);
}

/// <param name="CurrencyId">
/// Transaction currency. Target contract (ADR-0014 §4, issue #46 Р3): required — the "currency of the wallet's
/// single account" fallback for null is removed. Stream S1 makes the parameter non-nullable; every caller outside
/// Operations already passes a currency.
/// </param>
/// <param name="Parts">Explicit spill parts (expense only); null — the server computes them.</param>
public sealed record OperationRecordRequest(
    WalletId WalletId,
    OperationTypeId OperationTypeId,
    CurrencyId? CurrencyId,
    decimal Amount,
    DateOnly OperationDate,
    IReadOnlyList<OperationPartInput>? Parts);

/// <summary>An explicit spill part from another account (ADR-0012 М7): Amount in the account currency, CoveredAmount in the operation currency, both &gt; 0.</summary>
public sealed record OperationPartInput(AccountId AccountId, decimal Amount, decimal CoveredAmount);

/// <summary>
/// The recorded transaction (ADR-0014 §4). Target shape: <see cref="OperationId"/>, <see cref="Kind"/>,
/// <see cref="Amount"/>, <see cref="CurrencyId"/>, <see cref="OperationDate"/>, <see cref="Postings"/>.
/// The obsolete members are the pre-#46 shape derived from the postings; removed in S6.
/// </summary>
public sealed record RecordedOperation
{
    /// <param name="postings">All postings, Main first, then Spill postings in the order of the spill.</param>
    public RecordedOperation(
        OperationId operationId,
        OperationKind kind,
        decimal amount,
        CurrencyId currencyId,
        DateOnly operationDate,
        IReadOnlyList<PostingFact> postings)
    {
        OperationId = operationId;
        Kind = kind;
        Amount = amount;
        CurrencyId = currencyId;
        OperationDate = operationDate;
        Postings = postings;
    }

    /// <summary>
    /// Pre-#46 shape. It carries no kind: it is assumed to be an Expense (loan payment, fund spending — the main
    /// callers) with the uncovered rest of the amount on account C. The S1 implementation must use the target constructor.
    /// </summary>
    [Obsolete("Issue #46: use the constructor with OperationKind and PostingFact list. Removed in S6.")]
    public RecordedOperation(
        OperationId OperationId,
        WalletId WalletId,
        CurrencyId CurrencyId,
        decimal Amount,
        DateOnly OperationDate,
        AccountId AccountId,
        IReadOnlyList<OperationPartFact>? Parts = null)
        : this(
            OperationId,
            OperationKind.Expense,
            Amount,
            CurrencyId,
            OperationDate,
            LegacyFacts.ToPostings(
                WalletId, AccountId, CurrencyId,
                -(Amount - (Parts ?? []).Sum(p => p.CoveredAmount)),
                isTransferLeg: false, Parts))
    {
    }

    public OperationId OperationId { get; init; }
    public OperationKind Kind { get; init; }
    public decimal Amount { get; init; }
    public CurrencyId CurrencyId { get; init; }
    public DateOnly OperationDate { get; init; }
    public IReadOnlyList<PostingFact> Postings { get; init; }

    /// <summary>The Main posting (account C of the transaction).</summary>
    public PostingFact PrimaryPosting => LegacyFacts.Primary(Postings);

    [Obsolete("Issue #46: use PrimaryPosting.WalletId. Removed in S6.")]
    public WalletId WalletId => PrimaryPosting.WalletId;

    [Obsolete("Issue #46: use PrimaryPosting.AccountId. Removed in S6.")]
    public AccountId AccountId => PrimaryPosting.AccountId;

    [Obsolete("Issue #46: use Postings with Role == Spill. Removed in S6.")]
    public IReadOnlyList<OperationPartFact> Parts => LegacyFacts.ToParts(Postings);
}
