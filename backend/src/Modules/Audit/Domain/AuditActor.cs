namespace LupexWallet.Audit.Domain;

public enum AuditActorKind
{
    User,
    System,

    /// <summary>ADR-0034 §7: an integration (e.g. WalletChatGPT) — a technical source with its own id, not a user.</summary>
    Integration,
}

/// <summary>
/// VO of the change initiator (ddd-model.md, §4). SystemProcessName is set only for
/// Kind = System (name of the background service — BalanceSnapshotSchedulerHostedService,
/// ExchangeRateRefreshBackgroundService). IntegrationId/IntegrationName/CorrelationId — only for Kind = Integration
/// (ADR-0034 §7); rows written before the extension have them null.
/// </summary>
public sealed record AuditActor
{
    public const int IntegrationIdMaxLength = 64;
    public const int IntegrationNameMaxLength = 128;
    public const int CorrelationIdMaxLength = 128;

    public AuditActorKind Kind { get; }

    public string? SystemProcessName { get; }

    public string? IntegrationId { get; }

    public string? IntegrationName { get; }

    public string? CorrelationId { get; }

    private AuditActor(
        AuditActorKind kind, string? systemProcessName, string? integrationId = null, string? integrationName = null,
        string? correlationId = null)
    {
        Kind = kind;
        SystemProcessName = systemProcessName;
        IntegrationId = integrationId;
        IntegrationName = integrationName;
        CorrelationId = correlationId;
    }

    public static AuditActor User() => new(AuditActorKind.User, null);

    public static AuditActor System(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            throw new AuditSystemProcessNameRequiredException();
        }

        return new AuditActor(AuditActorKind.System, processName);
    }

    public static AuditActor Integration(string integrationId, string? integrationName, string? correlationId)
    {
        if (string.IsNullOrWhiteSpace(integrationId))
        {
            throw new AuditIntegrationIdRequiredException();
        }

        return new AuditActor(
            AuditActorKind.Integration,
            null,
            Truncate(integrationId, IntegrationIdMaxLength),
            Truncate(string.IsNullOrWhiteSpace(integrationName) ? integrationId : integrationName, IntegrationNameMaxLength),
            string.IsNullOrWhiteSpace(correlationId) ? null : Truncate(correlationId, CorrelationIdMaxLength));
    }

    private static string Truncate(string value, int maxLength) => value.Length <= maxLength ? value : value[..maxLength];
}
