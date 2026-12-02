using System.Globalization;
using LupexWallet.Audit.Domain;
using LupexWallet.BalanceHistory.Domain;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Audit.Infrastructure;

/// <summary>
/// Subscribers to BalanceHistory events (ADR-0006) — enriched manually from event fields
/// instead of via DispatchDomainEventsInterceptor.TakeChanges: BalanceSnapshot is identified by
/// a composite key (WalletId, SnapshotDate) with no surrogate Id, and SnapshotDate is part of
/// the primary key, so the default ChangeTracker diff (which excludes key properties) would not
/// include it in changes — several recalculated dates for the same wallet in one transaction
/// would become indistinguishable. entity_id = WalletId (history owner), SnapshotDate is an
/// explicit field in changes. Stage 2 (ADR-0013 §8): snapshots are per account, so AccountId is an
/// explicit field too (several accounts of one wallet on one date stay distinguishable); entity_id stays
/// WalletId so that audit links by wallet keep working.
///
/// ddd-model.md §6 requires one AuditEntry per recalculated snapshot (not one aggregated record
/// per cascading recalculation run) — see ADR-0006, audit scope section.
/// </summary>
public sealed class BalanceSnapshotCreatedAuditHandler(AuditRecorder recorder)
    : INotificationHandler<DomainEventNotification<BalanceSnapshotCreated>>
{
    public Task Handle(DomainEventNotification<BalanceSnapshotCreated> notification, CancellationToken cancellationToken)
    {
        var domainEvent = notification.DomainEvent;
        IReadOnlyList<AuditFieldChange> changes =
        [
            new AuditFieldChange("SnapshotDate", null, domainEvent.SnapshotDate.ToString("O", CultureInfo.InvariantCulture)),
            new AuditFieldChange("Balance", null, domainEvent.Balance.Amount.ToString(CultureInfo.InvariantCulture)),
        ];

        return recorder.RecordAsync(
            "BalanceSnapshot", domainEvent.WalletId.Value, "SnapshotCreated",
            SnapshotAccount.Append(changes, domainEvent.AccountId, created: true, removed: false), cancellationToken);
    }
}

public sealed class BalanceSnapshotUpdatedAuditHandler(AuditRecorder recorder)
    : INotificationHandler<DomainEventNotification<BalanceSnapshotUpdated>>
{
    public Task Handle(DomainEventNotification<BalanceSnapshotUpdated> notification, CancellationToken cancellationToken)
    {
        var domainEvent = notification.DomainEvent;
        var snapshotDate = domainEvent.SnapshotDate.ToString("O", CultureInfo.InvariantCulture);
        IReadOnlyList<AuditFieldChange> changes =
        [
            new AuditFieldChange("SnapshotDate", snapshotDate, snapshotDate),
            new AuditFieldChange(
                "Balance",
                domainEvent.OldBalance.Amount.ToString(CultureInfo.InvariantCulture),
                domainEvent.NewBalance.Amount.ToString(CultureInfo.InvariantCulture)),
        ];

        return recorder.RecordAsync(
            "BalanceSnapshot", domainEvent.WalletId.Value, "SnapshotUpdated",
            SnapshotAccount.Append(changes, domainEvent.AccountId, created: false, removed: false), cancellationToken);
    }
}

/// <summary>
/// One record per deleted snapshot (ADR-0002 §2): raised when a wallet or account is deleted or its
/// currency changes and the history is rebuilt.
/// </summary>
public sealed class BalanceSnapshotDeletedAuditHandler(AuditRecorder recorder)
    : INotificationHandler<DomainEventNotification<BalanceSnapshotDeleted>>
{
    public Task Handle(DomainEventNotification<BalanceSnapshotDeleted> notification, CancellationToken cancellationToken)
    {
        var domainEvent = notification.DomainEvent;
        IReadOnlyList<AuditFieldChange> changes =
        [
            new AuditFieldChange("SnapshotDate", domainEvent.SnapshotDate.ToString("O", CultureInfo.InvariantCulture), null),
            new AuditFieldChange("Balance", domainEvent.Balance.Amount.ToString(CultureInfo.InvariantCulture), null),
        ];

        return recorder.RecordAsync(
            "BalanceSnapshot", domainEvent.WalletId.Value, "SnapshotDeleted",
            SnapshotAccount.Append(changes, domainEvent.AccountId, created: false, removed: true), cancellationToken);
    }
}

/// <summary>
/// Stage 2 (ADR-0013 §8): the snapshot's account as an explicit AccountId field (old → new like SnapshotDate);
/// absent when the event carries no account (events built before stage 2).
/// </summary>
internal static class SnapshotAccount
{
    public static IReadOnlyList<AuditFieldChange> Append(
        IReadOnlyList<AuditFieldChange> changes, AccountId? accountId, bool created, bool removed)
    {
        if (accountId is not { } id)
        {
            return changes;
        }

        var value = id.Value.ToString();
        return [.. changes, new AuditFieldChange("AccountId", created ? null : value, removed ? null : value)];
    }
}
