using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Planning.Domain;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace LupexWallet.Audit.Infrastructure;

/// <summary>
/// Subscribers to the FinancialPlan events of Planning (ADR-0006, ADR-0020 §5, R4). Entity type "FinancialPlan", entity id —
/// the plan; every command is audited by the ChangeTracker diff of the plan row: the template and month overrides are jsonb
/// columns of the row (old and new value in the diff), status, version and latest revision are columns too. A replaced active
/// plan gets its own "Archived" entry from the same activation.
/// </summary>
public static class FinancialPlanAuditHandlers
{
    public const string EntityType = "FinancialPlan";

    public static void Register(IServiceCollection services)
    {
        services.AddScoped<INotificationHandler<DomainEventNotification<FinancialPlanCreated>>, Handler<FinancialPlanCreated>>(
            p => new Handler<FinancialPlanCreated>(p.GetRequiredService<AuditRecorder>(), "Created", e => e.FinancialPlanId.Value));
        services.AddScoped<INotificationHandler<DomainEventNotification<FinancialPlanUpdated>>, Handler<FinancialPlanUpdated>>(
            p => new Handler<FinancialPlanUpdated>(p.GetRequiredService<AuditRecorder>(), "Updated", e => e.FinancialPlanId.Value));
        services.AddScoped<INotificationHandler<DomainEventNotification<FinancialPlanTemplateChanged>>, Handler<FinancialPlanTemplateChanged>>(
            p => new Handler<FinancialPlanTemplateChanged>(p.GetRequiredService<AuditRecorder>(), "TemplateChanged", e => e.FinancialPlanId.Value));
        services.AddScoped<INotificationHandler<DomainEventNotification<FinancialPlanMonthChanged>>, Handler<FinancialPlanMonthChanged>>(
            p => new Handler<FinancialPlanMonthChanged>(p.GetRequiredService<AuditRecorder>(), "MonthChanged", e => e.FinancialPlanId.Value));
        services.AddScoped<INotificationHandler<DomainEventNotification<FinancialPlanActivated>>, Handler<FinancialPlanActivated>>(
            p => new Handler<FinancialPlanActivated>(p.GetRequiredService<AuditRecorder>(), "Activated", e => e.FinancialPlanId.Value));
        services.AddScoped<INotificationHandler<DomainEventNotification<FinancialPlanArchived>>, Handler<FinancialPlanArchived>>(
            p => new Handler<FinancialPlanArchived>(p.GetRequiredService<AuditRecorder>(), "Archived", e => e.FinancialPlanId.Value));
        services.AddScoped<INotificationHandler<DomainEventNotification<FinancialPlanApproved>>, Handler<FinancialPlanApproved>>(
            p => new Handler<FinancialPlanApproved>(p.GetRequiredService<AuditRecorder>(), "Approved", e => e.FinancialPlanId.Value));
        services.AddScoped<INotificationHandler<DomainEventNotification<FinancialPlanDeleted>>, Handler<FinancialPlanDeleted>>(
            p => new Handler<FinancialPlanDeleted>(p.GetRequiredService<AuditRecorder>(), "Deleted", e => e.FinancialPlanId.Value));
    }

    public sealed class Handler<TEvent>(AuditRecorder recorder, string action, Func<TEvent, Guid> entityId)
        : INotificationHandler<DomainEventNotification<TEvent>>
        where TEvent : LupexWallet.SharedKernel.IDomainEvent
    {
        public Task Handle(DomainEventNotification<TEvent> notification, CancellationToken cancellationToken) =>
            recorder.RecordFromChangeTrackerAsync(
                notification.DomainEvent, EntityType, entityId(notification.DomainEvent), action, cancellationToken);
    }
}
