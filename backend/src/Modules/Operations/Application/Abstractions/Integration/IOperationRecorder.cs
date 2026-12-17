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
/// Transaction currency, required (ADR-0014 §4, issue #46 Р3): the "currency of the wallet's single account" fallback is
/// removed.
/// </param>
/// <param name="Parts">Explicit spill parts (expense only); null — the server computes them.</param>
/// <param name="Description">Issue #130 (critic N8): the optional description of the income/expense, validated as in POST /operations.</param>
public sealed record OperationRecordRequest(
    WalletId WalletId,
    OperationTypeId OperationTypeId,
    CurrencyId CurrencyId,
    decimal Amount,
    DateOnly OperationDate,
    IReadOnlyList<OperationPartInput>? Parts,
    string? Description = null);

/// <summary>An explicit spill part from another account (ADR-0012 М7): Amount in the account currency, CoveredAmount in the operation currency, both &gt; 0.</summary>
public sealed record OperationPartInput(AccountId AccountId, decimal Amount, decimal CoveredAmount);

/// <summary>
/// The recorded transaction (ADR-0014 §4). Target shape: <see cref="OperationId"/>, <see cref="Kind"/>,
/// <see cref="Amount"/>, <see cref="CurrencyId"/>, <see cref="OperationDate"/>, <see cref="Postings"/>.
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

    public OperationId OperationId { get; init; }
    public OperationKind Kind { get; init; }
    public decimal Amount { get; init; }
    public CurrencyId CurrencyId { get; init; }
    public DateOnly OperationDate { get; init; }
    public IReadOnlyList<PostingFact> Postings { get; init; }

    /// <summary>The Main posting (account C of the transaction).</summary>
    public PostingFact PrimaryPosting => PostingFacts.Primary(Postings);
}
