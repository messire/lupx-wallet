using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Domain;

// Events of the Operation aggregate — a financial transaction with postings (ADR-0014 §6; ddd-model.md, §6).
//
// The balance effect is a synchronous part of every command, not a subscription to these events (ADR-0001).
// BalanceHistory reacts to OperationCreated/Updated/Deleted/Restored and CorrectionRecalculated with a cascade
// recalculation of the affected accounts from the earliest affected date (ADR-0003). Deletion is soft only
// (ADR-0002 §3): Deleted means "marked deleted", Restored — "deletion revoked". A stated-balance correction
// (ADR-0003 §6) reuses OperationCreated/OperationUpdated when the user states or replaces a balance and adds
// CorrectionRecalculated (the system changed the amount; raised only when no other event of the aggregate is pending)
// and CorrectionRemoved (deleted together with its account); BalanceHistory does not cascade on CorrectionRemoved.

/// <summary>
/// Target shape (ADR-0014 §6): the transaction id, its <see cref="Kind"/>, its date, every account whose balance it
/// changes (<see cref="AffectedAccountIds"/>: all postings) and the wallets of those accounts
/// (<see cref="WalletIds"/>: distinct, the wallet of the primary posting — Main or TransferSource — first).
/// A transfer raises these events once for the whole transaction (no TransferCreated, no leg events).
/// </summary>
public sealed record OperationCreated : DomainEvent
{
    public OperationCreated(
        OperationId operationId, OperationKind kind, DateOnly operationDate,
        IReadOnlyList<AccountId> affectedAccountIds, IReadOnlyList<WalletId> walletIds)
    {
        OperationId = operationId;
        Kind = kind;
        OperationDate = operationDate;
        AffectedAccountIds = affectedAccountIds;
        WalletIds = walletIds;
    }

    public OperationId OperationId { get; init; }
    public OperationKind Kind { get; init; }
    public DateOnly OperationDate { get; init; }

    /// <summary>All accounts of the postings.</summary>
    public IReadOnlyList<AccountId> AffectedAccountIds { get; init; }

    public IReadOnlyList<WalletId> WalletIds { get; init; }

}

/// <summary>
/// Target shape (ADR-0014 §6): as <see cref="OperationCreated"/> plus the state before the edit
/// (<see cref="PreviousKind"/>, <see cref="PreviousOperationDate"/>, <see cref="PreviousAffectedAccountIds"/>, <see cref="PreviousWalletIds"/>).
/// UC-13 moves an operation to another wallet or account: BalanceHistory recalculates the previous accounts from
/// PreviousOperationDate and the new ones from OperationDate. Only Income/Expense/DeltaAdjustment are edited
/// (a transfer and a correction are not; the correction's system recalculation is <see cref="CorrectionRecalculated"/>,
/// a replaced stated balance raises this event).
/// </summary>
public sealed record OperationUpdated : DomainEvent
{
    public OperationUpdated(
        OperationId operationId, OperationKind kind, OperationKind previousKind, DateOnly operationDate, DateOnly previousOperationDate,
        IReadOnlyList<AccountId> affectedAccountIds, IReadOnlyList<AccountId> previousAffectedAccountIds,
        IReadOnlyList<WalletId> walletIds, IReadOnlyList<WalletId> previousWalletIds)
    {
        OperationId = operationId;
        Kind = kind;
        PreviousKind = previousKind;
        OperationDate = operationDate;
        PreviousOperationDate = previousOperationDate;
        AffectedAccountIds = affectedAccountIds;
        PreviousAffectedAccountIds = previousAffectedAccountIds;
        WalletIds = walletIds;
        PreviousWalletIds = previousWalletIds;
    }

    public OperationId OperationId { get; init; }
    public OperationKind Kind { get; init; }

    /// <summary>Kind before the edit: a type of another behavior changes the kind (UC-13; Funds treats "no longer an expense" as deleted).</summary>
    public OperationKind PreviousKind { get; init; }

    public DateOnly OperationDate { get; init; }
    public DateOnly PreviousOperationDate { get; init; }

    /// <summary>All accounts of the postings.</summary>
    public IReadOnlyList<AccountId> AffectedAccountIds { get; init; }

    /// <summary>All accounts of the postings.</summary>
    public IReadOnlyList<AccountId> PreviousAffectedAccountIds { get; init; }

    public IReadOnlyList<WalletId> WalletIds { get; init; }
    public IReadOnlyList<WalletId> PreviousWalletIds { get; init; }

    /// <summary>
    /// Issue #159: the money facts changed — the kind, currency, amount, date or any posting (wallet, account, currency, amount,
    /// covered amount, rate). False — only the type (of the same kind) or the description was edited: Funds release nothing new,
    /// whether or not the payment has processed facts (ADR-0032, «Реализация #159»). True by default (a replaced stated balance).
    /// </summary>
    public bool MoneyFactsChanged { get; init; } = true;


}

/// <summary>Soft deletion of a transaction of any kind except a correction (ADR-0002 §3). Shape as <see cref="OperationCreated"/>.</summary>
public sealed record OperationDeleted : DomainEvent
{
    public OperationDeleted(
        OperationId operationId, OperationKind kind, DateOnly operationDate,
        IReadOnlyList<AccountId> affectedAccountIds, IReadOnlyList<WalletId> walletIds)
    {
        OperationId = operationId;
        Kind = kind;
        OperationDate = operationDate;
        AffectedAccountIds = affectedAccountIds;
        WalletIds = walletIds;
    }

    public OperationId OperationId { get; init; }
    public OperationKind Kind { get; init; }
    public DateOnly OperationDate { get; init; }

    /// <summary>All accounts of the postings.</summary>
    public IReadOnlyList<AccountId> AffectedAccountIds { get; init; }

    public IReadOnlyList<WalletId> WalletIds { get; init; }

}

/// <summary>Revoked soft deletion (ADR-0002 §3). Shape as <see cref="OperationCreated"/>.</summary>
public sealed record OperationRestored : DomainEvent
{
    public OperationRestored(
        OperationId operationId, OperationKind kind, DateOnly operationDate,
        IReadOnlyList<AccountId> affectedAccountIds, IReadOnlyList<WalletId> walletIds)
    {
        OperationId = operationId;
        Kind = kind;
        OperationDate = operationDate;
        AffectedAccountIds = affectedAccountIds;
        WalletIds = walletIds;
    }

    public OperationId OperationId { get; init; }
    public OperationKind Kind { get; init; }
    public DateOnly OperationDate { get; init; }

    /// <summary>All accounts of the postings.</summary>
    public IReadOnlyList<AccountId> AffectedAccountIds { get; init; }

    public IReadOnlyList<WalletId> WalletIds { get; init; }

}

public sealed record CorrectionRecalculated(
    OperationId OperationId, WalletId WalletId, DateOnly OperationDate, AccountId? AccountId = null) : DomainEvent;
public sealed record CorrectionRemoved(
    OperationId OperationId, WalletId WalletId, DateOnly OperationDate, AccountId? AccountId = null) : DomainEvent;

