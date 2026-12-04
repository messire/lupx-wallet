using LupexWallet.SharedKernel;

namespace LupexWallet.ReferenceData.Domain;

/// <summary>
/// Computed list of the behaviors an operation type may have (ADR-0014 §2) with their display names —
/// replaces the table <c>operation_behavior_kinds</c>: no ids, no rows, the code is the <see cref="OperationKind"/>
/// member name. Order follows <see cref="OperationKinds.OperationTypeBehaviors"/>.
/// </summary>
public static class OperationTypeBehaviors
{
    public static IReadOnlyList<(OperationKind Code, string Name)> All { get; } =
        OperationKinds.OperationTypeBehaviors.Select(kind => (kind, NameOf(kind))).ToList();

    public static string NameOf(OperationKind kind) => kind switch
    {
        OperationKind.Income => "Доход",
        OperationKind.Expense => "Расход",
        OperationKind.DeltaAdjustment => "Ручная корректировка",
        OperationKind.Transfer => "Перевод",
        OperationKind.StatedBalanceCorrection => "Корректирующая сумма",
        _ => kind.ToString(),
    };

    /// <summary>
    /// Strict parse of an API code: only the member names of <see cref="OperationKind"/> that are allowed for an
    /// operation type (numbers, other kinds and the pre-#46 code "Adjustment" are rejected).
    /// </summary>
    public static bool TryParse(string? code, out OperationKind behavior)
    {
        foreach (var kind in OperationKinds.OperationTypeBehaviors)
        {
            if (string.Equals(kind.ToString(), code, StringComparison.Ordinal))
            {
                behavior = kind;
                return true;
            }
        }

        behavior = default;
        return false;
    }
}
