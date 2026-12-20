using System.Globalization;
using LupexWallet.Audit.Domain;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.ExchangeRates.Domain;
using MediatR;

namespace LupexWallet.Audit.Infrastructure;

/// <summary>
/// Subscribers to ExchangeRates events (ADR-0006) — enriched manually: events are batched (the
/// result of a whole refresh run, several currency pairs at once), not tied to a single
/// aggregate/ChangeTracker row (see the comment in ExchangeRatesEvents.cs), so
/// DispatchDomainEventsInterceptor.TakeChanges is meaningless here.
///
/// entity_id = Guid.Empty — there is no single owning row for the event (several pairs per
/// run), but audit.audit_entries.entity_id NOT NULL requires some value (schema.md). Known
/// simplification: currencies are represented as CurrencyId (Guid), not as a code (e.g. "USD")
/// — enrichment via ReferenceData.Application.ICurrencyLookup is not implemented in this slice
/// for simplicity (see ADR-0006).
/// </summary>
public sealed class ExchangeRatesUpdatedAuditHandler(AuditRecorder recorder)
    : INotificationHandler<DomainEventNotification<ExchangeRatesUpdated>>
{
    public Task Handle(DomainEventNotification<ExchangeRatesUpdated> notification, CancellationToken cancellationToken)
    {
        var changes = notification.DomainEvent.UpdatedPairs
            .Select(pair => new AuditFieldChange(
                $"{pair.FromCurrencyId.Value}->{pair.ToCurrencyId.Value}", null, pair.Rate.ToString(CultureInfo.InvariantCulture)))
            .ToList();

        return recorder.RecordAsync("ExchangeRateQuote", Guid.Empty, "RatesUpdated", changes, cancellationToken);
    }
}

public sealed class ExchangeRateUpdateFailedAuditHandler(AuditRecorder recorder)
    : INotificationHandler<DomainEventNotification<ExchangeRateUpdateFailed>>
{
    public Task Handle(DomainEventNotification<ExchangeRateUpdateFailed> notification, CancellationToken cancellationToken)
    {
        var changes = notification.DomainEvent.FailedPairs
            .Select(pair => new AuditFieldChange($"{pair.FromCurrencyId.Value}->{pair.ToCurrencyId.Value}", null, pair.Reason))
            .ToList();

        return recorder.RecordAsync("ExchangeRateQuote", Guid.Empty, "RateUpdateFailed", changes, cancellationToken);
    }
}

/// <summary>
/// One entry per history load pass (ADR-0004 §9, ADR-0006): loaded ranges per pair
/// (<c>from-&gt;to</c> → <c>yyyy-MM-dd..yyyy-MM-dd</c>) and pairs whose load failed
/// (<c>from-&gt;to</c> → reason), like ExchangeRatesUpdated — batched, entity_id = Guid.Empty.
/// </summary>
public sealed class ExchangeRateHistoryLoadedAuditHandler(AuditRecorder recorder)
    : INotificationHandler<DomainEventNotification<ExchangeRateHistoryLoaded>>
{
    public Task Handle(DomainEventNotification<ExchangeRateHistoryLoaded> notification, CancellationToken cancellationToken)
    {
        var changes = notification.DomainEvent.Loaded
            .Select(range => new AuditFieldChange(
                $"{range.FromCurrencyId.Value}->{range.ToCurrencyId.Value}",
                null,
                $"{range.RangeFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}..{range.RangeTo.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"))
            .Concat(notification.DomainEvent.Failed
                .Select(pair => new AuditFieldChange($"{pair.FromCurrencyId.Value}->{pair.ToCurrencyId.Value}", null, pair.Reason)))
            .ToList();

        return recorder.RecordAsync("ExchangeRateQuote", Guid.Empty, "HistoryLoaded", changes, cancellationToken);
    }
}

/// <summary>
/// #142 (ADR-0031): a rate entered by hand — one entry per rate: the stored pair, the rate and its date («latest» without one).
/// </summary>
public sealed class ExchangeRateSetManuallyAuditHandler(AuditRecorder recorder)
    : INotificationHandler<DomainEventNotification<ExchangeRateSetManually>>
{
    public Task Handle(DomainEventNotification<ExchangeRateSetManually> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        var changes = new List<AuditFieldChange>
        {
            new($"{e.FromCurrencyId.Value}->{e.ToCurrencyId.Value}", null, e.Rate.ToString(CultureInfo.InvariantCulture)),
            new("RateDate", null, e.RateDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "latest"),
        };

        return recorder.RecordAsync("ExchangeRateQuote", Guid.Empty, "RateSetManually", changes, cancellationToken);
    }
}
