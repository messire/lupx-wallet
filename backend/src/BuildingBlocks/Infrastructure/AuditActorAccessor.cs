namespace LupexWallet.BuildingBlocks.Infrastructure;

/// <summary>
/// Identifies who is executing the current processing chain — an HTTP user or a background
/// process (ADR-0006). Lives in BuildingBlocks.Infrastructure rather than
/// Audit.Application/Domain because it is read/written not only by Audit handlers but also
/// by background services in other modules
/// (BalanceHistory.Infrastructure.BalanceSnapshotSchedulerHostedService,
/// ExchangeRates.Infrastructure.ExchangeRateRefreshBackgroundService) — placing it inside
/// the Audit module would require them to reference Audit directly, which the module
/// boundary rule forbids (high-level-architecture.md, §2).
/// ADR-0034 §7: a third kind — an integration (e.g. WalletChatGPT) identified by <see cref="IntegrationId"/> and
/// <see cref="IntegrationName"/>, with the <see cref="CorrelationId"/> of the request (or, with #168, of the draft). The
/// integration is a technical source, not a user: it is never recorded as User or System.
/// </summary>
public sealed record AuditActorContext(bool IsSystem, string? SystemProcessName)
{
    public static readonly AuditActorContext User = new(IsSystem: false, SystemProcessName: null);

    /// <summary>Id of the integration credential (Integrations:Clients:n:Id); null for User/System.</summary>
    public string? IntegrationId { get; init; }

    /// <summary>Display name of the integration (Integrations:Clients:n:Name).</summary>
    public string? IntegrationName { get; init; }

    /// <summary>Correlation id of the action (request trace id or #168 draft id); set for integrations only.</summary>
    public string? CorrelationId { get; init; }

    public bool IsIntegration => !IsSystem && IntegrationId is not null;
}

public interface IAuditActorAccessor
{
    AuditActorContext Current { get; }

    /// <summary>
    /// Must be called by background services as the first action within their own DI
    /// scope, before sending a MediatR command — otherwise audit would default to marking
    /// a system action as performed by a user (see <see cref="AuditActorContext.User"/>).
    /// </summary>
    void SetSystemActor(string processName);

    /// <summary>
    /// Marks the current scope as executed by an integration (ADR-0034 §7) — set by the Host for an authenticated
    /// integration principal before the endpoint runs; cascading handlers of the same scope inherit it.
    /// </summary>
    void SetIntegrationActor(string integrationId, string integrationName, string? correlationId);
}

/// <summary>
/// Scoped: ASP.NET Core creates a new DI scope per HTTP request, so a fresh instance
/// already defaults to "User" — no separate middleware is needed. Cascading side effects
/// triggered synchronously within the same scope (e.g. balance history recalculation from
/// an Operations event handler) correctly inherit the same value.
/// </summary>
public sealed class AuditActorAccessor : IAuditActorAccessor
{
    public AuditActorContext Current { get; private set; } = AuditActorContext.User;

    public void SetSystemActor(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            throw new ArgumentException("Имя системного процесса обязательно.", nameof(processName));
        }

        Current = new AuditActorContext(IsSystem: true, SystemProcessName: processName);
    }

    public void SetIntegrationActor(string integrationId, string integrationName, string? correlationId)
    {
        if (string.IsNullOrWhiteSpace(integrationId))
        {
            throw new ArgumentException("Идентификатор интеграции обязателен.", nameof(integrationId));
        }

        Current = new AuditActorContext(IsSystem: false, SystemProcessName: null)
        {
            IntegrationId = integrationId,
            IntegrationName = string.IsNullOrWhiteSpace(integrationName) ? integrationId : integrationName,
            CorrelationId = correlationId,
        };
    }
}
