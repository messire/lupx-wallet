using LupexWallet.ReferenceData.Domain;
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

    /// <summary>
    /// Pre-#46: the transfer took the system "Transfer" type. A transfer has no operation type since ADR-0014 §2;
    /// stream S1 stops calling it, the S6 cleanup removes it from the contract and from the implementation.
    /// </summary>
    [Obsolete("ADR-0014 §2: a transfer has no operation type. Removed in issue #46 (S1 stops calling, S6 removes).")]
    Task<OperationTypeLookupResult?> FindActiveByBehaviorKindCodeAsync(string behaviorKindCode, CancellationToken cancellationToken);
}

/// <summary>
/// Target shape (ADR-0014 §2): <see cref="Id"/>, <see cref="Name"/>, <see cref="Behavior"/>, <see cref="IsActive"/>.
/// <see cref="Behavior"/> is <see cref="OperationKind.Transfer"/> only for the deactivated legacy rows of the
/// former system "Transfer" type (migration <c>OperationBehaviorAsCode</c>); such a type cannot be used by any command.
/// The obsolete members are the pre-#46 shape, removed in S6.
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

#pragma warning disable CS0618 // the pre-#46 shape is built from the obsolete id type
    [Obsolete("Issue #46: use the constructor with OperationKind. Removed in S6.")]
    public OperationTypeLookupResult(
        OperationTypeId Id, string Name, OperationBehaviorKindId BehaviorKindId, string BehaviorKindCode, bool IsActive)
        : this(Id, Name, LegacyBehaviorCodes.Parse(BehaviorKindCode), IsActive)
    {
    }

    [Obsolete("Issue #46: use Behavior. Removed in S6.")]
    public OperationBehaviorKindId BehaviorKindId => LegacyBehaviorCodes.WellKnownId(Behavior);
#pragma warning restore CS0618

    public OperationTypeId Id { get; init; }
    public string Name { get; init; }
    public OperationKind Behavior { get; init; }
    public bool IsActive { get; init; }

    /// <summary>Pre-#46 code: "Income" | "Expense" | "Transfer" | "Adjustment".</summary>
    [Obsolete("Issue #46: use Behavior. Removed in S6.")]
    public string BehaviorKindCode => LegacyBehaviorCodes.Format(Behavior);
}

/// <summary>Pre-#46 string codes of <c>operation_behavior_kinds</c> ↔ <see cref="OperationKind"/>. Removed in S6.</summary>
#pragma warning disable CS0618
internal static class LegacyBehaviorCodes
{
    public static OperationKind Parse(string code) => code switch
    {
        OperationBehaviorKind.Codes.Income => OperationKind.Income,
        OperationBehaviorKind.Codes.Expense => OperationKind.Expense,
        OperationBehaviorKind.Codes.Transfer => OperationKind.Transfer,
        OperationBehaviorKind.Codes.Adjustment => OperationKind.DeltaAdjustment,
        _ => throw new InvalidOperationException($"Неизвестный код поведения операции: '{code}'."),
    };

    public static string Format(OperationKind kind) => kind switch
    {
        OperationKind.Income => OperationBehaviorKind.Codes.Income,
        OperationKind.Expense => OperationBehaviorKind.Codes.Expense,
        OperationKind.Transfer => OperationBehaviorKind.Codes.Transfer,
        OperationKind.DeltaAdjustment => OperationBehaviorKind.Codes.Adjustment,
        _ => throw new InvalidOperationException($"Вид '{kind}' не бывает поведением типа операции."),
    };

    public static OperationBehaviorKindId WellKnownId(OperationKind kind) => kind switch
    {
        OperationKind.Income => OperationBehaviorKind.WellKnownIds.Income,
        OperationKind.Expense => OperationBehaviorKind.WellKnownIds.Expense,
        OperationKind.Transfer => OperationBehaviorKind.WellKnownIds.Transfer,
        OperationKind.DeltaAdjustment => OperationBehaviorKind.WellKnownIds.Adjustment,
        _ => throw new InvalidOperationException($"Вид '{kind}' не бывает поведением типа операции."),
    };
}
#pragma warning restore CS0618
