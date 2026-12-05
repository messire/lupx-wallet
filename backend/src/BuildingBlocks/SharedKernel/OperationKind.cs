namespace LupexWallet.SharedKernel;

/// <summary>
/// Business kind of a financial transaction (ADR-0014 §2). Replaces the ReferenceData table
/// <c>operation_behavior_kinds</c> with its fixed GUIDs and the string <c>BehaviorKindMapping</c>: the kind is a
/// stable code shared by every module. Lives in SharedKernel because Funds, Debts, Planning, Budgeting and
/// Reporting decide "is this an expense" by the kind from the facts contract, never by the sign of a delta
/// (issue #46, §1).
/// <para>
/// <see cref="Income"/>, <see cref="Expense"/> and <see cref="DeltaAdjustment"/> are also the allowed behaviors of a
/// user <c>OperationType</c> (<see cref="OperationKinds.IsOperationTypeBehavior"/>). <see cref="Transfer"/> and
/// <see cref="StatedBalanceCorrection"/> have no operation type.
/// </para>
/// The member names are the codes in the API and in the database (<c>behavior_kind</c>, <c>kind</c>) — do not rename.
/// </summary>
public enum OperationKind
{
    Income,
    Expense,
    Transfer,
    DeltaAdjustment,
    StatedBalanceCorrection,
}

/// <summary>
/// Role of a posting inside a transaction (ADR-0014 §1). A posting is a signed amount on one account in that
/// account's currency; the balance of an account is its initial balance plus the postings of non-deleted
/// transactions.
/// </summary>
public enum PostingRole
{
    /// <summary>Account C of an income, expense, delta adjustment or stated-balance correction (the account of the transaction currency).</summary>
    Main,

    /// <summary>An expense share taken from another account of the same wallet (ADR-0012 §2): Amount &lt; 0, CoveredAmount and Rate set.</summary>
    Spill,

    /// <summary>Debit of a transfer: −Amount of the transaction, in the source account currency.</summary>
    TransferSource,

    /// <summary>Credit of a transfer: target amount in the target account currency, Rate = target / source.</summary>
    TransferTarget,
}

public static class OperationKinds
{
    /// <summary>The kinds an <c>OperationType</c> may have (ADR-0014 §2): Income, Expense, DeltaAdjustment.</summary>
    public static readonly IReadOnlyList<OperationKind> OperationTypeBehaviors =
        [OperationKind.Income, OperationKind.Expense, OperationKind.DeltaAdjustment];

    public static bool IsOperationTypeBehavior(this OperationKind kind) =>
        kind is OperationKind.Income or OperationKind.Expense or OperationKind.DeltaAdjustment;

    /// <summary>The posting that carries the transaction's own account and wallet: Main, or TransferSource for a transfer.</summary>
    public static bool IsPrimary(this PostingRole role) => role is PostingRole.Main or PostingRole.TransferSource;
}
