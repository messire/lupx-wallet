using LupexWallet.SharedKernel;

namespace LupexWallet.ReferenceData.Domain;

/// <summary>Reference data events (ddd-model.md, §6, "ReferenceData" section).</summary>
public sealed record WalletTypeCreated(WalletTypeId WalletTypeId) : DomainEvent;
public sealed record WalletTypeDeactivated(WalletTypeId WalletTypeId) : DomainEvent;
public sealed record WalletTypeDeleted(WalletTypeId WalletTypeId) : DomainEvent;

public sealed record OperationTypeCreated(OperationTypeId OperationTypeId) : DomainEvent;
public sealed record OperationTypeDeactivated(OperationTypeId OperationTypeId) : DomainEvent;
public sealed record OperationTypeDeleted(OperationTypeId OperationTypeId) : DomainEvent;

public sealed record CurrencyCreated(CurrencyId CurrencyId) : DomainEvent;
public sealed record CurrencyRenamed(CurrencyId CurrencyId) : DomainEvent;
public sealed record CurrencyDeleted(CurrencyId CurrencyId) : DomainEvent;

/// <summary>ADR-0018: name, icon or color changed (audit action "Updated").</summary>
public sealed record OperationTypeUpdated(OperationTypeId OperationTypeId) : DomainEvent;

/// <summary>ADR-0018: the node got another parent or position (audit action "Moved"); the branch moves with it.</summary>
public sealed record OperationTypeMoved(OperationTypeId OperationTypeId, OperationTypeId? ParentId) : DomainEvent;

/// <summary>ADR-0018 §5 п. 2: an archived node became active again (audit action "Restored").</summary>
public sealed record OperationTypeRestored(OperationTypeId OperationTypeId) : DomainEvent;

/// <summary>
/// ADR-0018 §5 п. 3: the source was merged into the target and archived (audit action "Merged"): operations (soft-deleted
/// included) and plans were re-pointed by their owners, the direct children moved under the target.
/// </summary>
public sealed record OperationTypeMerged(
    OperationTypeId SourceId,
    OperationTypeId TargetId,
    int MovedOperations,
    int MovedPlans,
    int MovedChildren) : DomainEvent;

/// <summary>ADR-0020 §1: the user settings (time zone) changed (audit action "Updated").</summary>
public sealed record UserSettingsUpdated(Guid UserSettingsId) : DomainEvent;
