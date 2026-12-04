using LupexWallet.SharedKernel;

namespace LupexWallet.ReferenceData.Domain;

/// <summary>
/// User-extensible operation type reference (ddd-model.md, §2.2; requirements §3). Its
/// <see cref="Behavior"/> is the <see cref="OperationKind"/> of the transactions it creates (ADR-0014 §2):
/// Income, Expense or DeltaAdjustment. A transfer and a stated-balance correction have no operation type.
/// </summary>
public sealed class OperationType : AggregateRoot<OperationTypeId>
{
    public string Name { get; private set; } = null!;

    /// <summary>
    /// Immutable after creation (ddd-model.md, §5) — changing it retroactively would change the meaning of
    /// all existing operations of this type. Stored as a stable code (<c>operation_types.behavior_kind</c>).
    /// <see cref="OperationKind.Transfer"/> occurs only on legacy rows (the pre-#46 system "Перевод" type and
    /// types created with the Transfer behavior); migration <c>OperationBehaviorAsCode</c> deactivated them
    /// and <see cref="Create"/> does not allow it.
    /// </summary>
    public OperationKind Behavior { get; private set; }

    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private OperationType()
    {
        // Только для EF Core.
    }

    public static OperationType Create(OperationTypeId id, string name, OperationKind behavior)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ReferenceItemNameRequiredException();
        }

        if (!behavior.IsOperationTypeBehavior())
        {
            throw new OperationTypeBehaviorNotAllowedException(behavior);
        }

        var now = DateTimeOffset.UtcNow;
        var operationType = new OperationType
        {
            Id = id,
            Name = name.Trim(),
            Behavior = behavior,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now,
        };

        operationType.Raise(new OperationTypeCreated(id));
        return operationType;
    }

    public void Deactivate()
    {
        IsActive = false;
        UpdatedAt = DateTimeOffset.UtcNow;
        Raise(new OperationTypeDeactivated(Id));
    }

    public void EnsureCanBeDeleted(bool isUsed)
    {
        if (isUsed)
        {
            throw new ReferenceItemInUseException("Тип операции", Id.Value, Name);
        }
    }

    public void MarkAsDeleted() => Raise(new OperationTypeDeleted(Id));
}
