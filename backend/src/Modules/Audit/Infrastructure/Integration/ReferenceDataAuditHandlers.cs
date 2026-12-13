using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.ReferenceData.Domain;
using LupexWallet.Audit.Domain;
using MediatR;

namespace LupexWallet.Audit.Infrastructure;

/// <summary>Subscribers to ReferenceData events (create/deactivate/delete of wallet and operation types; create/rename/delete of currencies), ADR-0006.</summary>
public sealed class WalletTypeCreatedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<WalletTypeCreated>>
{
    public Task Handle(DomainEventNotification<WalletTypeCreated> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "WalletType", notification.DomainEvent.WalletTypeId.Value, "Created", cancellationToken);
}

public sealed class WalletTypeDeactivatedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<WalletTypeDeactivated>>
{
    public Task Handle(DomainEventNotification<WalletTypeDeactivated> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "WalletType", notification.DomainEvent.WalletTypeId.Value, "Deactivated", cancellationToken);
}

public sealed class WalletTypeDeletedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<WalletTypeDeleted>>
{
    public Task Handle(DomainEventNotification<WalletTypeDeleted> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "WalletType", notification.DomainEvent.WalletTypeId.Value, "Deleted", cancellationToken);
}

public sealed class OperationTypeCreatedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<OperationTypeCreated>>
{
    public Task Handle(DomainEventNotification<OperationTypeCreated> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "OperationType", notification.DomainEvent.OperationTypeId.Value, "Created", cancellationToken);
}

public sealed class OperationTypeDeactivatedAuditHandler(AuditRecorder recorder)
    : INotificationHandler<DomainEventNotification<OperationTypeDeactivated>>
{
    public Task Handle(DomainEventNotification<OperationTypeDeactivated> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "OperationType", notification.DomainEvent.OperationTypeId.Value, "Deactivated", cancellationToken);
}

public sealed class OperationTypeDeletedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<OperationTypeDeleted>>
{
    public Task Handle(DomainEventNotification<OperationTypeDeleted> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "OperationType", notification.DomainEvent.OperationTypeId.Value, "Deleted", cancellationToken);
}

public sealed class CurrencyCreatedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<CurrencyCreated>>
{
    public Task Handle(DomainEventNotification<CurrencyCreated> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "Currency", notification.DomainEvent.CurrencyId.Value, "Created", cancellationToken);
}

public sealed class CurrencyRenamedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<CurrencyRenamed>>
{
    public Task Handle(DomainEventNotification<CurrencyRenamed> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "Currency", notification.DomainEvent.CurrencyId.Value, "Updated", cancellationToken);
}

public sealed class CurrencyDeletedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<CurrencyDeleted>>
{
    public Task Handle(DomainEventNotification<CurrencyDeleted> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "Currency", notification.DomainEvent.CurrencyId.Value, "Deleted", cancellationToken);
}

// ---- ADR-0018: hierarchy of operation types (archive of a branch = one "Deactivated" entry per archived node) ----

public sealed class OperationTypeUpdatedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<OperationTypeUpdated>>
{
    public Task Handle(DomainEventNotification<OperationTypeUpdated> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "OperationType", notification.DomainEvent.OperationTypeId.Value, "Updated", cancellationToken);
}

public sealed class OperationTypeMovedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<OperationTypeMoved>>
{
    public Task Handle(DomainEventNotification<OperationTypeMoved> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "OperationType", notification.DomainEvent.OperationTypeId.Value, "Moved", cancellationToken);
}

public sealed class OperationTypeRestoredAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<OperationTypeRestored>>
{
    public Task Handle(DomainEventNotification<OperationTypeRestored> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "OperationType", notification.DomainEvent.OperationTypeId.Value, "Restored", cancellationToken);
}

/// <summary>
/// ADR-0018 §4: one "Merged" entry on the source — its archival diff plus the target and the number of re-pointed
/// operations (soft-deleted included), plans and moved children. Money and postings are never changed by a merge.
/// </summary>
public sealed class OperationTypeMergedAuditHandler(AuditRecorder recorder, DispatchDomainEventsInterceptor interceptor)
    : INotificationHandler<DomainEventNotification<OperationTypeMerged>>
{
    public Task Handle(DomainEventNotification<OperationTypeMerged> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        var changes = interceptor.TakeChanges(e.EventId)
            .Select(c => new AuditFieldChange(c.FieldName, c.OldValue, c.NewValue))
            .Concat(
            [
                new AuditFieldChange("MergedIntoId", null, e.TargetId.Value.ToString()),
                new AuditFieldChange("MovedOperations", null, e.MovedOperations.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                new AuditFieldChange("MovedPlans", null, e.MovedPlans.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                new AuditFieldChange("MovedChildren", null, e.MovedChildren.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ])
            .ToList();
        return recorder.RecordAsync("OperationType", e.SourceId.Value, "Merged", changes, cancellationToken);
    }
}

/// <summary>ADR-0020 §1: change of the user settings (time zone), diff of the singleton row.</summary>
public sealed class UserSettingsUpdatedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<UserSettingsUpdated>>
{
    public Task Handle(DomainEventNotification<UserSettingsUpdated> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "UserSettings", notification.DomainEvent.UserSettingsId, "Updated", cancellationToken);
}
