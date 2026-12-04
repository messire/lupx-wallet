using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Domain;

// Events of the Operation aggregate — a financial transaction with postings (ADR-0014 §6; ddd-model.md, §6).
// Issue #46 S0 declares the target constructors (OperationKind, WalletIds, non-null account lists) next to the
// pre-#46 ones so that subscribers (BalanceHistory, Funds, Audit) can switch in parallel; the [Obsolete] members are
// removed in the S6 cleanup.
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
/// The obsolete constructor and members are the pre-#46 shape; removed in S6.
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

    /// <summary>Pre-#46 shape; <see cref="Kind"/> is not known to it and is reported as Income. S1 switches every producer.</summary>
    [Obsolete("Issue #46: use the constructor with OperationKind and WalletIds. Removed in S6.")]
    public OperationCreated(
        OperationId OperationId, WalletId WalletId, DateOnly OperationDate,
        IReadOnlyList<AccountId>? AffectedAccountIds = null)
    {
        this.OperationId = OperationId;
        this.OperationDate = OperationDate;
        this.AffectedAccountIds = AffectedAccountIds;
        WalletIds = [WalletId];
    }

    public OperationId OperationId { get; init; }
    public OperationKind Kind { get; init; }
    public DateOnly OperationDate { get; init; }

    /// <summary>All accounts of the postings. Null only for an event built by the obsolete constructor without accounts.</summary>
    public IReadOnlyList<AccountId>? AffectedAccountIds { get; init; }

    public IReadOnlyList<WalletId> WalletIds { get; init; }

    [Obsolete("Issue #46: use WalletIds (the primary wallet is WalletIds[0]). Removed in S6.")]
    public WalletId WalletId => WalletIds[0];
}

/// <summary>
/// Target shape (ADR-0014 §6): as <see cref="OperationCreated"/> plus the state before the edit
/// (<see cref="PreviousOperationDate"/>, <see cref="PreviousAffectedAccountIds"/>, <see cref="PreviousWalletIds"/>).
/// UC-13 moves an operation to another wallet or account: BalanceHistory recalculates the previous accounts from
/// PreviousOperationDate and the new ones from OperationDate. Only Income/Expense/DeltaAdjustment are edited
/// (a transfer and a correction are not; the correction's system recalculation is <see cref="CorrectionRecalculated"/>,
/// a replaced stated balance raises this event).
/// </summary>
public sealed record OperationUpdated : DomainEvent
{
    public OperationUpdated(
        OperationId operationId, OperationKind kind, DateOnly operationDate, DateOnly previousOperationDate,
        IReadOnlyList<AccountId> affectedAccountIds, IReadOnlyList<AccountId> previousAffectedAccountIds,
        IReadOnlyList<WalletId> walletIds, IReadOnlyList<WalletId> previousWalletIds)
    {
        OperationId = operationId;
        Kind = kind;
        OperationDate = operationDate;
        PreviousOperationDate = previousOperationDate;
        AffectedAccountIds = affectedAccountIds;
        PreviousAffectedAccountIds = previousAffectedAccountIds;
        WalletIds = walletIds;
        PreviousWalletIds = previousWalletIds;
    }

    /// <summary>Pre-#46 shape; <see cref="Kind"/> is not known to it and is reported as Income. S1 switches every producer.</summary>
    [Obsolete("Issue #46: use the constructor with OperationKind and WalletIds. Removed in S6.")]
    public OperationUpdated(
        OperationId OperationId, WalletId WalletId, DateOnly OperationDate, DateOnly PreviousOperationDate, WalletId PreviousWalletId,
        IReadOnlyList<AccountId>? AffectedAccountIds = null, IReadOnlyList<AccountId>? PreviousAffectedAccountIds = null)
    {
        this.OperationId = OperationId;
        this.OperationDate = OperationDate;
        this.PreviousOperationDate = PreviousOperationDate;
        this.AffectedAccountIds = AffectedAccountIds;
        this.PreviousAffectedAccountIds = PreviousAffectedAccountIds;
        WalletIds = [WalletId];
        PreviousWalletIds = [PreviousWalletId];
    }

    public OperationId OperationId { get; init; }
    public OperationKind Kind { get; init; }
    public DateOnly OperationDate { get; init; }
    public DateOnly PreviousOperationDate { get; init; }

    /// <summary>Null only for an event built by the obsolete constructor without accounts.</summary>
    public IReadOnlyList<AccountId>? AffectedAccountIds { get; init; }

    /// <summary>Null only for an event built by the obsolete constructor without accounts.</summary>
    public IReadOnlyList<AccountId>? PreviousAffectedAccountIds { get; init; }

    public IReadOnlyList<WalletId> WalletIds { get; init; }
    public IReadOnlyList<WalletId> PreviousWalletIds { get; init; }

    [Obsolete("Issue #46: use WalletIds. Removed in S6.")]
    public WalletId WalletId => WalletIds[0];

    [Obsolete("Issue #46: use PreviousWalletIds. Removed in S6.")]
    public WalletId PreviousWalletId => PreviousWalletIds[0];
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

    /// <summary>Pre-#46 shape; <see cref="Kind"/> is not known to it and is reported as Income. S1 switches every producer.</summary>
    [Obsolete("Issue #46: use the constructor with OperationKind and WalletIds. Removed in S6.")]
    public OperationDeleted(
        OperationId OperationId, WalletId WalletId, DateOnly OperationDate,
        IReadOnlyList<AccountId>? AffectedAccountIds = null)
    {
        this.OperationId = OperationId;
        this.OperationDate = OperationDate;
        this.AffectedAccountIds = AffectedAccountIds;
        WalletIds = [WalletId];
    }

    public OperationId OperationId { get; init; }
    public OperationKind Kind { get; init; }
    public DateOnly OperationDate { get; init; }

    /// <summary>Null only for an event built by the obsolete constructor without accounts.</summary>
    public IReadOnlyList<AccountId>? AffectedAccountIds { get; init; }

    public IReadOnlyList<WalletId> WalletIds { get; init; }

    [Obsolete("Issue #46: use WalletIds (the primary wallet is WalletIds[0]). Removed in S6.")]
    public WalletId WalletId => WalletIds[0];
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

    /// <summary>Pre-#46 shape; <see cref="Kind"/> is not known to it and is reported as Income. S1 switches every producer.</summary>
    [Obsolete("Issue #46: use the constructor with OperationKind and WalletIds. Removed in S6.")]
    public OperationRestored(
        OperationId OperationId, WalletId WalletId, DateOnly OperationDate,
        IReadOnlyList<AccountId>? AffectedAccountIds = null)
    {
        this.OperationId = OperationId;
        this.OperationDate = OperationDate;
        this.AffectedAccountIds = AffectedAccountIds;
        WalletIds = [WalletId];
    }

    public OperationId OperationId { get; init; }
    public OperationKind Kind { get; init; }
    public DateOnly OperationDate { get; init; }

    /// <summary>Null only for an event built by the obsolete constructor without accounts.</summary>
    public IReadOnlyList<AccountId>? AffectedAccountIds { get; init; }

    public IReadOnlyList<WalletId> WalletIds { get; init; }

    [Obsolete("Issue #46: use WalletIds (the primary wallet is WalletIds[0]). Removed in S6.")]
    public WalletId WalletId => WalletIds[0];
}

public sealed record CorrectionRecalculated(
    OperationId OperationId, WalletId WalletId, DateOnly OperationDate, AccountId? AccountId = null) : DomainEvent;
public sealed record CorrectionRemoved(
    OperationId OperationId, WalletId WalletId, DateOnly OperationDate, AccountId? AccountId = null) : DomainEvent;
/// <summary>Removed by ADR-0014 §7 together with PUT /wallets/{id}/currency (S1 stops raising it, S6 deletes the type).</summary>
[Obsolete("ADR-0014 §7: the account currency is immutable. Removed in issue #46.")]
public sealed record CorrectionCurrencyChanged(OperationId OperationId, WalletId WalletId) : DomainEvent;

/// <summary>Removed by ADR-0014 §3: a transfer raises OperationCreated/Deleted/Restored with Kind = Transfer.</summary>
[Obsolete("ADR-0014 §3: use Operation* events with Kind == Transfer. Removed in issue #46 (stream S1).")]
public sealed record TransferCreated(
    TransferId TransferId, WalletId SourceWalletId, WalletId TargetWalletId,
    AccountId? SourceAccountId = null, AccountId? TargetAccountId = null) : DomainEvent;
/// <summary>Removed by ADR-0014 §3: a transfer raises OperationCreated/Deleted/Restored with Kind = Transfer.</summary>
[Obsolete("ADR-0014 §3: use Operation* events with Kind == Transfer. Removed in issue #46 (stream S1).")]
public sealed record TransferDeleted(TransferId TransferId) : DomainEvent;
/// <summary>Removed by ADR-0014 §3: a transfer raises OperationCreated/Deleted/Restored with Kind = Transfer.</summary>
[Obsolete("ADR-0014 §3: use Operation* events with Kind == Transfer. Removed in issue #46 (stream S1).")]
public sealed record TransferRestored(TransferId TransferId) : DomainEvent;
