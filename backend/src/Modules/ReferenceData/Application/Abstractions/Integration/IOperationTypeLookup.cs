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

/// <summary>
/// Pre-#46 string codes and fixed ids of the former table <c>operation_behavior_kinds</c> ↔ <see cref="OperationKind"/>.
/// The only place left in code that knows them (the domain class <c>OperationBehaviorKind</c> was removed in S2);
/// serves just the obsolete members above. Removed in S6.
/// </summary>
#pragma warning disable CS0618
internal static class LegacyBehaviorCodes
{
    private const string IncomeCode = "Income";
    private const string ExpenseCode = "Expense";
    private const string TransferCode = "Transfer";
    private const string AdjustmentCode = "Adjustment";

    public static OperationKind Parse(string code) => code switch
    {
        IncomeCode => OperationKind.Income,
        ExpenseCode => OperationKind.Expense,
        TransferCode => OperationKind.Transfer,
        AdjustmentCode => OperationKind.DeltaAdjustment,
        _ => throw new InvalidOperationException($"Неизвестный код поведения операции: '{code}'."),
    };

    public static string Format(OperationKind kind) => kind switch
    {
        OperationKind.Income => IncomeCode,
        OperationKind.Expense => ExpenseCode,
        OperationKind.Transfer => TransferCode,
        OperationKind.DeltaAdjustment => AdjustmentCode,
        _ => throw new InvalidOperationException($"Вид '{kind}' не бывает поведением типа операции."),
    };

    public static OperationBehaviorKindId WellKnownId(OperationKind kind) => kind switch
    {
        OperationKind.Income => new(new Guid("24064f7c-82b3-4407-a1bb-b3706c0643c1")),
        OperationKind.Expense => new(new Guid("d042ac13-0644-4ded-8fdd-518e6035b107")),
        OperationKind.Transfer => new(new Guid("107ca9ff-3b38-4a58-85d7-236703f49a46")),
        OperationKind.DeltaAdjustment => new(new Guid("322fb879-0c8e-464e-bca1-9e84964ad232")),
        _ => throw new InvalidOperationException($"Вид '{kind}' не бывает поведением типа операции."),
    };
}
#pragma warning restore CS0618
