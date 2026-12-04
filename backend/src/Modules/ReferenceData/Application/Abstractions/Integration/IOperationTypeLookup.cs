using LupexWallet.SharedKernel;

namespace LupexWallet.ReferenceData.Application;

/// <summary>
/// Narrow read-only contract published by ReferenceData (ADR-0001) — synchronous resolution of an operation
/// type's behavior, required for the correctness of commands that create incomes, expenses and delta
/// adjustments (Operations, Funds, Debts, Planning) and for budget membership (Budgeting).
/// The behavior is an <see cref="OperationKind"/> (ADR-0014 §2): Income, Expense or DeltaAdjustment.
/// </summary>
public interface IOperationTypeLookup
{
    Task<OperationTypeLookupResult?> GetAsync(OperationTypeId id, CancellationToken cancellationToken);
}

/// <summary>
/// Target shape (ADR-0014 §2): <see cref="Id"/>, <see cref="Name"/>, <see cref="Behavior"/>, <see cref="IsActive"/>.
/// <see cref="Behavior"/> is <see cref="OperationKind.Transfer"/> only for the deactivated legacy rows of the
/// former system "Transfer" type (migration <c>OperationBehaviorAsCode</c>); such a type cannot be used by any command.
/// </summary>
public sealed record OperationTypeLookupResult
{
    public OperationTypeLookupResult(OperationTypeId id, string name, OperationKind behavior, bool isActive)
    {
        Id = id;
        Name = name;
        Behavior = behavior;
        IsActive = isActive;
    }

    public OperationTypeId Id { get; init; }
    public string Name { get; init; }
    public OperationKind Behavior { get; init; }
    public bool IsActive { get; init; }
}
