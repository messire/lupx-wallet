namespace LupexWallet.SharedKernel;

// Строго типизированные идентификаторы агрегатов (ddd-model.md, "Общие соглашения").
// Живут в SharedKernel, а не в Domain своего модуля, чтобы другие модули могли
// ссылаться на чужой агрегат по Id, не завися от его модуля (high-level-architecture.md, §2).

public readonly record struct WalletId(Guid Value)
{
    public static WalletId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString();
}

/// <summary>
/// Account — the part of a wallet in one currency (ADR-0012 §1). A child entity of the Wallet
/// aggregate, but referenced by id from other modules (operations, snapshots, fund allocations),
/// hence the id type lives here. The single account of a wallet migrated at stage 2 reuses the
/// wallet id (ADR-0013 §2): <c>account_id = wallet_id</c>.
/// </summary>
public readonly record struct AccountId(Guid Value)
{
    public static AccountId New() => new(Guid.NewGuid());

    /// <summary>Id of the account a pre-stage-2 wallet was migrated into (ADR-0013 §2).</summary>
    public static AccountId OfMigratedWallet(WalletId walletId) => new(walletId.Value);

    public override string ToString() => Value.ToString();
}

public readonly record struct WalletTypeId(Guid Value)
{
    public static WalletTypeId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString();
}

public readonly record struct OperationTypeId(Guid Value)
{
    public static OperationTypeId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString();
}

/// <summary>Removed by ADR-0014 §2: the behavior is <see cref="OperationKind"/>. Deleted by stream S2 together with the table mapping.</summary>
[Obsolete("ADR-0014 §2: use OperationKind. Removed in issue #46 (stream S2 / S6 cleanup).")]
public readonly record struct OperationBehaviorKindId(Guid Value)
{
    public static OperationBehaviorKindId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString();
}

public readonly record struct CurrencyId(Guid Value)
{
    public static CurrencyId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString();
}

public readonly record struct OperationId(Guid Value)
{
    public static OperationId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString();
}

/// <summary>
/// Removed by ADR-0014 §3: a transfer is an <see cref="OperationId"/> transaction of kind
/// <see cref="OperationKind.Transfer"/>, its id is the former transfer id. Deleted by stream S1.
/// </summary>
[Obsolete("ADR-0014 §3: a transfer is an Operation of kind Transfer; use OperationId. Removed in issue #46 (stream S1).")]
public readonly record struct TransferId(Guid Value)
{
    public static TransferId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString();
}

public readonly record struct AuditEntryId(Guid Value)
{
    public static AuditEntryId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString();
}

// ---- Planning (ADR-0010 §6) ----

public readonly record struct PlannedTransactionId(Guid Value)
{
    public static PlannedTransactionId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString();
}

// ---- Budgeting (ADR-0010 §5) ----

public readonly record struct ExpenseCategoryId(Guid Value)
{
    public static ExpenseCategoryId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString();
}

public readonly record struct BudgetId(Guid Value)
{
    public static BudgetId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString();
}

// ---- Funds (ADR-0010 §4) ----

public readonly record struct FundId(Guid Value)
{
    public static FundId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString();
}

// ---- Debts (ADR-0010 §3) ----

public readonly record struct CreditorId(Guid Value)
{
    public static CreditorId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString();
}

public readonly record struct DebtId(Guid Value)
{
    public static DebtId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString();
}

public readonly record struct LoanId(Guid Value)
{
    public static LoanId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString();
}
