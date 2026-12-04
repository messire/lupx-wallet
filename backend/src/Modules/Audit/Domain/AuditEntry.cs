using LupexWallet.SharedKernel;

namespace LupexWallet.Audit.Domain;

/// <summary>
/// AuditEntry (ddd-model.md, §2.8) — a single immutable, append-only audit log record; a plain technical model,
/// not an aggregate root (issue #46, Р12): it is created once via <see cref="Create"/>, has no mutation methods
/// and raises no domain events, so it does not derive from AggregateRoot&lt;TId&gt;. Identity is kept: the record
/// is identified by <see cref="Id"/> (Equals/GetHashCode by Id). The table is protected by the database rules
/// audit_entries_no_update / audit_entries_no_delete (ADR-0006), so existing rows are never changed.
///
/// Does not reference other aggregates by type from other bounded contexts — only by the pair
/// (EntityType: string, EntityId: Guid), so Audit stays an independent module with no reverse
/// dependencies on Wallets/ReferenceData/Operations/BalanceHistory/ExchangeRates.
/// </summary>
public sealed class AuditEntry : IEquatable<AuditEntry>
{
    public AuditEntryId Id { get; private set; }

    public string EntityType { get; private set; } = null!;

    public Guid EntityId { get; private set; }

    public string Action { get; private set; } = null!;

    public DateTimeOffset OccurredAt { get; private set; }

    public AuditActor Actor { get; private set; } = null!;

    public IReadOnlyList<AuditFieldChange> Changes { get; private set; } = [];

    private AuditEntry()
    {
        // Только для EF Core.
    }

    public static AuditEntry Create(
        string entityType, Guid entityId, string action, AuditActor actor, IReadOnlyList<AuditFieldChange>? changes = null)
    {
        if (string.IsNullOrWhiteSpace(entityType))
        {
            throw new AuditEntityTypeRequiredException();
        }

        if (string.IsNullOrWhiteSpace(action))
        {
            throw new AuditActionRequiredException();
        }

        return new AuditEntry
        {
            Id = AuditEntryId.New(),
            EntityType = entityType,
            EntityId = entityId,
            Action = action,
            OccurredAt = MonotonicClock.UtcNow(),
            Actor = actor,
            Changes = changes ?? [],
        };
    }

    public bool Equals(AuditEntry? other) => other is not null && Id == other.Id;

    public override bool Equals(object? obj) => Equals(obj as AuditEntry);

    public override int GetHashCode() => Id.GetHashCode();
}
