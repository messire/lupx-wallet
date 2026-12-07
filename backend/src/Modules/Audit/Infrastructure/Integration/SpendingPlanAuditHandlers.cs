using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Planning.Domain;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace LupexWallet.Audit.Infrastructure;

/// <summary>
/// Subscribers to the SpendingPlan events of Planning (ADR-0006, ADR-0019 §8). Entity type "SpendingPlan", entity id — the
/// plan; every event is the ChangeTracker diff of the plan row (the scopes are uuid[] columns of the row, so a changed
/// scope is in the diff with its old and new ids). Previous base parameters stay in the audit after a recalculation.
/// </summary>
public static class SpendingPlanAuditHandlers
{
    public const string EntityType = "SpendingPlan";

    public static void Register(IServiceCollection services)
    {
        services.AddScoped<INotificationHandler<DomainEventNotification<SpendingPlanCreated>>, SpendingPlanCreatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<SpendingPlanUpdated>>, SpendingPlanUpdatedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<SpendingPlanFinished>>, SpendingPlanFinishedAuditHandler>();
        services.AddScoped<INotificationHandler<DomainEventNotification<SpendingPlanDeleted>>, SpendingPlanDeletedAuditHandler>();
    }
}

public sealed class SpendingPlanCreatedAuditHandler(AuditRecorder recorder)
    : INotificationHandler<DomainEventNotification<SpendingPlanCreated>>
{
    public Task Handle(DomainEventNotification<SpendingPlanCreated> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(
            notification.DomainEvent, SpendingPlanAuditHandlers.EntityType, notification.DomainEvent.SpendingPlanId.Value, "Created", cancellationToken);
}

public sealed class SpendingPlanUpdatedAuditHandler(AuditRecorder recorder)
    : INotificationHandler<DomainEventNotification<SpendingPlanUpdated>>
{
    public Task Handle(DomainEventNotification<SpendingPlanUpdated> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(
            notification.DomainEvent, SpendingPlanAuditHandlers.EntityType, notification.DomainEvent.SpendingPlanId.Value, "Updated", cancellationToken);
}

public sealed class SpendingPlanFinishedAuditHandler(AuditRecorder recorder)
    : INotificationHandler<DomainEventNotification<SpendingPlanFinished>>
{
    public Task Handle(DomainEventNotification<SpendingPlanFinished> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(
            notification.DomainEvent, SpendingPlanAuditHandlers.EntityType, notification.DomainEvent.SpendingPlanId.Value, "Finished", cancellationToken);
}

public sealed class SpendingPlanDeletedAuditHandler(AuditRecorder recorder)
    : INotificationHandler<DomainEventNotification<SpendingPlanDeleted>>
{
    public Task Handle(DomainEventNotification<SpendingPlanDeleted> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(
            notification.DomainEvent, SpendingPlanAuditHandlers.EntityType, notification.DomainEvent.SpendingPlanId.Value, "Deleted", cancellationToken);
}
