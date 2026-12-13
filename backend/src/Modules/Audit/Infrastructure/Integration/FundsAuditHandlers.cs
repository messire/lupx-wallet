using System.Globalization;
using LupexWallet.Audit.Domain;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Funds.Domain;
using MediatR;

namespace LupexWallet.Audit.Infrastructure;

/// <summary>
/// Subscribers to Funds domain events (ADR-0006, ADR-0010 §8). Fund-level changes use the
/// ChangeTracker diff of the fund row. Allocations are child entities, invisible to that diff,
/// so reserve/release entries are written on the fund with an explicit allocation change
/// (targeted enrichment, ADR-0006). Registered manually in AuditModuleExtensions.
/// </summary>
public sealed class FundCreatedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<FundCreated>>
{
    public Task Handle(DomainEventNotification<FundCreated> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "Fund", notification.DomainEvent.FundId.Value, "Created", cancellationToken);
}

public sealed class FundUpdatedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<FundUpdated>>
{
    public Task Handle(DomainEventNotification<FundUpdated> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "Fund", notification.DomainEvent.FundId.Value, "Updated", cancellationToken);
}

public sealed class FundClosedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<FundClosed>>
{
    public Task Handle(DomainEventNotification<FundClosed> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "Fund", notification.DomainEvent.FundId.Value, "Closed", cancellationToken);
}

public sealed class FundDeletedAuditHandler(AuditRecorder recorder) : INotificationHandler<DomainEventNotification<FundDeleted>>
{
    public Task Handle(DomainEventNotification<FundDeleted> notification, CancellationToken cancellationToken) =>
        recorder.RecordFromChangeTrackerAsync(notification.DomainEvent, "Fund", notification.DomainEvent.FundId.Value, "Deleted", cancellationToken);
}

public sealed class FundReservedAuditHandler(AuditRecorder recorder, DispatchDomainEventsInterceptor interceptor)
    : INotificationHandler<DomainEventNotification<FundReserved>>
{
    public Task Handle(DomainEventNotification<FundReserved> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        return FundAllocationAudit.RecordAsync(
            recorder, interceptor, e, e.FundId.Value, "Reserved", e.AccountId.Value, e.OldAllocation, e.NewAllocation,
            e.Reason == FundReserveReason.Manual ? null : ("ReserveReason", e.Reason.ToString()), e.OperationId?.Value, cancellationToken,
            e.ContributionExecutionId);
    }
}

public sealed class FundReleasedAuditHandler(AuditRecorder recorder, DispatchDomainEventsInterceptor interceptor)
    : INotificationHandler<DomainEventNotification<FundReleased>>
{
    public Task Handle(DomainEventNotification<FundReleased> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        return FundAllocationAudit.RecordAsync(
            recorder, interceptor, e, e.FundId.Value, "Released", e.AccountId.Value, e.OldAllocation, e.NewAllocation,
            ("ReleaseReason", e.Reason.ToString()), e.OperationId?.Value, cancellationToken);
    }
}

/// <summary>
/// A spending towards the target (the former debt repayment): a child entity, so the fund-row diff (UpdatedAt)
/// is enriched with the spending's values, like a loan payment on the loan's record. Stage 2 (ADR-0012 М8): the amount
/// is in the operation currency (Spending.CurrencyId), plus account C (Spending.AccountId) and the manual rate
/// (Spending.ManualRate, only when given).
/// </summary>
public sealed class FundSpendingRecordedAuditHandler(AuditRecorder recorder, DispatchDomainEventsInterceptor interceptor)
    : INotificationHandler<DomainEventNotification<FundSpendingRecorded>>
{
    public Task Handle(DomainEventNotification<FundSpendingRecorded> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        var changes = interceptor.TakeChanges(e.EventId)
            .Select(c => new AuditFieldChange(c.FieldName, c.OldValue, c.NewValue))
            .Concat(DebtsAuditEnrichment.PaymentChanges("Spending", e.OperationId, e.WalletId, e.Amount, e.SpendingDate))
            .Concat(SpendingAccountChanges(e))
            .ToList();
        return recorder.RecordAsync("Fund", e.FundId.Value, "SpendingRecorded", changes, cancellationToken);
    }

    private static IEnumerable<AuditFieldChange> SpendingAccountChanges(FundSpendingRecorded e)
    {
        yield return new AuditFieldChange("Spending.CurrencyId", null, e.Amount.CurrencyId.Value.ToString());
        if (e.AccountId is { } accountId)
        {
            yield return new AuditFieldChange("Spending.AccountId", null, accountId.Value.ToString());
        }

        if (e.ManualRate is { } rate)
        {
            yield return new AuditFieldChange("Spending.ManualRate", null, rate.ToString(CultureInfo.InvariantCulture));
        }
    }
}

/// <summary>
/// One entry per allocation change: field "Allocation[accountId]" with old/new amount in the account currency, plus the
/// reason (ReleaseReason always; ReserveReason when not manual) and the payment OperationId for B9 changes. Stage 2
/// (ADR-0012 М3): allocations are per account; for a migrated wallet the account id equals the wallet id (ADR-0013 §2),
/// so the field of earlier entries ("Allocation[walletId]") names the same allocation.
/// </summary>
internal static class FundAllocationAudit
{
    public static Task RecordAsync(
        AuditRecorder recorder,
        DispatchDomainEventsInterceptor interceptor,
        LupexWallet.SharedKernel.IDomainEvent domainEvent,
        Guid fundId,
        string action,
        Guid accountId,
        decimal oldAmount,
        decimal newAmount,
        (string Field, string Value)? reason,
        Guid? operationId,
        CancellationToken cancellationToken,
        Guid? contributionExecutionId = null)
    {
        // The fund-row diff is shared by all events of this save; drop it so it is not kept in the scope.
        _ = interceptor.TakeChanges(domainEvent.EventId);

        var changes = new List<AuditFieldChange>
        {
            new($"Allocation[{accountId}]", Format(oldAmount), Format(newAmount)),
        };
        if (reason is { } r)
        {
            changes.Add(new AuditFieldChange(r.Field, null, r.Value));
        }

        if (operationId is { } id)
        {
            changes.Add(new AuditFieldChange("OperationId", null, id.ToString()));
        }

        if (contributionExecutionId is { } executionId)
        {
            changes.Add(new AuditFieldChange("ContributionExecutionId", null, executionId.ToString()));
        }

        return recorder.RecordAsync("Fund", fundId, action, changes, cancellationToken);
    }

    private static string Format(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Reserve plans (ADR-0017 §14): child entities, so the fund-row diff (UpdatedAt) is replaced by explicit fields
/// "ReservePlan[planId].Field" — all fields on create (old null) and delete (new null), only the changed ones on update.
/// </summary>
public sealed class FundReservePlanCreatedAuditHandler(AuditRecorder recorder, DispatchDomainEventsInterceptor interceptor)
    : INotificationHandler<DomainEventNotification<FundReservePlanCreated>>
{
    public Task Handle(DomainEventNotification<FundReservePlanCreated> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        return FundReservePlanAudit.RecordAsync(recorder, interceptor, e, e.FundId, e.ReservePlanId, "ReservePlanCreated", null, e.Values, cancellationToken);
    }
}

public sealed class FundReservePlanUpdatedAuditHandler(AuditRecorder recorder, DispatchDomainEventsInterceptor interceptor)
    : INotificationHandler<DomainEventNotification<FundReservePlanUpdated>>
{
    public Task Handle(DomainEventNotification<FundReservePlanUpdated> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        return FundReservePlanAudit.RecordAsync(
            recorder, interceptor, e, e.FundId, e.ReservePlanId, "ReservePlanUpdated", e.OldValues, e.NewValues, cancellationToken);
    }
}

public sealed class FundReservePlanDeletedAuditHandler(AuditRecorder recorder, DispatchDomainEventsInterceptor interceptor)
    : INotificationHandler<DomainEventNotification<FundReservePlanDeleted>>
{
    public Task Handle(DomainEventNotification<FundReservePlanDeleted> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        return FundReservePlanAudit.RecordAsync(
            recorder, interceptor, e, e.FundId, e.ReservePlanId, "ReservePlanDeleted", e.OldValues, null, cancellationToken);
    }
}

internal static class FundReservePlanAudit
{
    public static Task RecordAsync(
        AuditRecorder recorder,
        DispatchDomainEventsInterceptor interceptor,
        LupexWallet.SharedKernel.IDomainEvent domainEvent,
        LupexWallet.SharedKernel.FundId fundId,
        FundReservePlanId planId,
        string action,
        FundReservePlanValues? oldValues,
        FundReservePlanValues? newValues,
        CancellationToken cancellationToken)
    {
        // The fund-row diff (UpdatedAt) is shared by all events of this save; drop it so it is not kept in the scope.
        _ = interceptor.TakeChanges(domainEvent.EventId);

        var oldFields = Fields(oldValues);
        var newFields = Fields(newValues);
        var changes = oldFields.Keys.Union(newFields.Keys)
            .Select(name => (
                Name: name,
                Old: oldFields.GetValueOrDefault(name),
                New: newFields.GetValueOrDefault(name)))
            .Where(f => f.Old != f.New)
            .Select(f => new AuditFieldChange($"ReservePlan[{planId.Value}].{f.Name}", f.Old, f.New))
            .ToList();

        return recorder.RecordAsync("Fund", fundId.Value, action, changes, cancellationToken);
    }

    private static Dictionary<string, string?> Fields(FundReservePlanValues? values) => values is null
        ? []
        : new Dictionary<string, string?>
        {
            ["AccountId"] = values.AccountId.Value.ToString(),
            ["CurrencyId"] = values.CurrencyId.Value.ToString(),
            ["Amount"] = values.Amount.ToString(CultureInfo.InvariantCulture),
            ["Frequency"] = values.Frequency.ToString(),
            ["StartDate"] = values.StartDate.ToString("O", CultureInfo.InvariantCulture),
            ["EndDate"] = values.EndDate?.ToString("O", CultureInfo.InvariantCulture),
        };
}

/// <summary>
/// R3 (ADR-0020 §4): an execution record of a schedule occurrence changed — one entry on the fund with the action
/// Contribution{Executed|Reconciled|RemainderCancelled|RemainderRestored} and the fields
/// "Contribution[scheduleId/revision/date].ExecutedAmount|PlannedAmount|ExecutionId|RemainderCancelled".
/// </summary>
public sealed class FundContributionChangedAuditHandler(AuditRecorder recorder, DispatchDomainEventsInterceptor interceptor)
    : INotificationHandler<DomainEventNotification<FundContributionChanged>>
{
    public Task Handle(DomainEventNotification<FundContributionChanged> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        _ = interceptor.TakeChanges(e.EventId);
        var prefix = $"Contribution[{e.Key.ScheduleId}/{e.Key.Revision}/{e.Key.OriginalDate.ToString("O", CultureInfo.InvariantCulture)}]";
        var changes = new List<AuditFieldChange>
        {
            new($"{prefix}.ExecutionId", null, e.ExecutionId.Value.ToString()),
        };
        if (e.OldExecutedAmount != e.NewExecutedAmount)
        {
            changes.Add(new AuditFieldChange($"{prefix}.ExecutedAmount", Format(e.OldExecutedAmount), Format(e.NewExecutedAmount)));
        }

        if (e.PlannedAmount is { } planned)
        {
            changes.Add(new AuditFieldChange($"{prefix}.PlannedAmount", null, Format(planned)));
        }

        if (e.Change is FundContributionChange.RemainderCancelled or FundContributionChange.RemainderRestored)
        {
            changes.Add(new AuditFieldChange(
                $"{prefix}.RemainderCancelled",
                (e.Change == FundContributionChange.RemainderRestored).ToString(),
                (e.Change == FundContributionChange.RemainderCancelled).ToString()));
        }

        return recorder.RecordAsync("Fund", e.FundId.Value, "Contribution" + e.Change, changes, cancellationToken);
    }

    private static string Format(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}
