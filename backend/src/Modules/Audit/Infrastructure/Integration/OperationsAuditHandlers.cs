using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Audit.Infrastructure;

/// <summary>
/// Subscribers to Operations events (ADR-0006, ADR-0014 §6). A transaction of kind Transfer is one aggregate and raises
/// OperationCreated/Deleted/Restored once; it is recorded with the entity type "Transfer" under the transaction id (= the
/// id of the former transfer for migrated rows), so the history of a transfer continues; every other kind — "Operation".
/// The entries of the former transfer legs stay under their ids (ADR-0014 §5).
///
/// Deletion is soft (ADR-0002): the aggregate is Modified, not Deleted, so the ChangeTracker diff for Deleted/Restored
/// contains the DeletedAt change (set / cleared) rather than a full snapshot of the row.
/// </summary>
internal static class OperationsAuditEntity
{
    public static string TypeOf(OperationKind kind) => kind == OperationKind.Transfer ? "Transfer" : "Operation";
}

public sealed class OperationCreatedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<OperationCreated>>
{
    public Task Handle(DomainEventNotification<OperationCreated> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(
            notification.DomainEvent, OperationsAuditEntity.TypeOf(notification.DomainEvent.Kind),
            notification.DomainEvent.OperationId.Value, "Created", cancellationToken);
}

public sealed class OperationUpdatedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<OperationUpdated>>
{
    public Task Handle(DomainEventNotification<OperationUpdated> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(
            notification.DomainEvent, OperationsAuditEntity.TypeOf(notification.DomainEvent.Kind),
            notification.DomainEvent.OperationId.Value, "Updated", cancellationToken);
}

public sealed class OperationDeletedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<OperationDeleted>>
{
    public Task Handle(DomainEventNotification<OperationDeleted> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(
            notification.DomainEvent, OperationsAuditEntity.TypeOf(notification.DomainEvent.Kind),
            notification.DomainEvent.OperationId.Value, "Deleted", cancellationToken);
}

public sealed class OperationRestoredAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<OperationRestored>>
{
    public Task Handle(DomainEventNotification<OperationRestored> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(
            notification.DomainEvent, OperationsAuditEntity.TypeOf(notification.DomainEvent.Kind),
            notification.DomainEvent.OperationId.Value, "Restored", cancellationToken);
}

/// <summary>
/// Stated-balance correction (ADR-0003, §6). Stating or replacing a balance reuses OperationCreated/OperationUpdated
/// (the diff carries the stated balance and the amount); the handlers below cover the system-initiated changes. The
/// entity type stays "Operation": a correction is a transaction of the same aggregate.
/// </summary>
public sealed class CorrectionRecalculatedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<CorrectionRecalculated>>
{
    public Task Handle(DomainEventNotification<CorrectionRecalculated> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "Operation", notification.DomainEvent.OperationId.Value, "Recalculated", cancellationToken);
}

/// <summary>The correction row is physically removed with its account or wallet, so the diff holds the old values only.</summary>
public sealed class CorrectionRemovedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<CorrectionRemoved>>
{
    public Task Handle(DomainEventNotification<CorrectionRemoved> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "Operation", notification.DomainEvent.OperationId.Value, "Deleted", cancellationToken);
}
