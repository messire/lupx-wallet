using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

/// <summary>Direction of a scheduled or forecast amount.</summary>
public enum PlanDirection
{
    Income,
    Expense,
}

/// <summary>Wallet scope of the cash trajectory (ADR-0017 §3).</summary>
public enum PlanScopeKind
{
    IncludedInTotal,
    AllWallets,
    Wallets,
}

/// <summary>Position of a period relative to asOf (ADR-0017 §2).</summary>
public enum PlanTimeframe
{
    Past,
    Current,
    Future,
}

/// <summary>Membership of a scheduled item in the scope (FinancialPlanScheduleItem.scopeMembership).</summary>
public enum PlanScopeMembership
{
    InScope,
    OutsideScope,
    Unassigned,
}

/// <summary>Source of a scheduled item (FinancialPlanScheduleItem.sourceType).</summary>
public enum PlanScheduleSourceType
{
    PlannedOccurrence,
    LoanScheduleItem,
    LoanUnscheduled,
}

/// <summary>Status of a scheduled item (FinancialPlanScheduleItem.status / originalStatus).</summary>
public enum PlanItemStatus
{
    Expected,
    PartiallyExecuted,
    Executed,
    Skipped,
    Overdue,
    Partial,
    Paid,
    Cancelled,
    OverLimit,
    Unscheduled,
}

/// <summary>Meaning of a transaction (ADR-0014 §4: by Kind only).</summary>
public enum PlanLedgerKind
{
    Income,
    Expense,
    Transfer,
    DeltaAdjustment,
    StatedBalanceCorrection,
}

/// <summary>
/// Wallet scope resolved by the handler: <paramref name="WalletIds"/> are the wallets of the cash trajectory,
/// <paramref name="OutsideWalletIds"/> the other known wallets (their plans form the outsideScope subtotal).
/// </summary>
public sealed record PlanScopeInput(PlanScopeKind Kind, IReadOnlySet<WalletId> WalletIds, IReadOnlySet<WalletId> OutsideWalletIds)
{
    /// <summary>Plans without a wallet and loan payments enter the trajectory only outside the Wallets scope (ADR-0017 §3).</summary>
    public bool UnassignedInScope => Kind != PlanScopeKind.Wallets;
}

/// <summary>A linked execution of a scheduled item (FinancialPlanExecution).</summary>
public sealed record PlanExecutionInput(OperationId OperationId, DateOnly? OperationDate, decimal Amount, bool IsCounted);

/// <summary>
/// An occurrence of a planned transaction as computed by Planning (port IPlanScheduleSource, ADR-0017 §8):
/// the amounts are the owner's, the calculator does not recompute schedule rules. Identity:
/// <c>PlannedAmount + Overpaid = Executed + Remaining + Cancelled</c>.
/// </summary>
/// <param name="Remaining">Planning's ExpectedAmount — still to be executed; 0 for Skipped/Finished.</param>
public sealed record PlanOccurrenceInput(
    PlannedTransactionId PlannedTransactionId,
    DateOnly OccurrenceDate,
    DateOnly EffectiveDate,
    OperationTypeId OperationTypeId,
    PlanDirection Direction,
    CurrencyId CurrencyId,
    WalletId? WalletId,
    bool PlanFinished,
    PlanItemStatus Status,
    decimal PlannedAmount,
    decimal Executed,
    decimal Remaining,
    decimal Cancelled,
    decimal Overpaid,
    IReadOnlyList<PlanExecutionInput> Executions,
    bool IsMoved = false,
    bool IsAmountChanged = false);

/// <summary>
/// A loan schedule item as computed by Debts (port ILoanScheduleSource, ADR-0017 §6): <paramref name="Assigned"/>
/// is the payable amount within the loan amount, <paramref name="OverLimit"/> the part above it.
/// Identities: <c>Assigned = Executed + Remaining + Cancelled</c>, <c>OriginalAmount = Assigned + OverLimit</c>.
/// </summary>
public sealed record LoanScheduleItemInput(
    int Position,
    DateOnly DueDate,
    decimal OriginalAmount,
    decimal Assigned,
    decimal OverLimit,
    decimal Executed,
    decimal Remaining,
    decimal Cancelled,
    PlanItemStatus Status,
    PlanItemStatus OriginalStatus);

/// <summary>
/// A loan with its whole schedule (paid items and repaid/cancelled loans included) and the obligation not
/// covered by the schedule (ADR-0017 §6). Identity of the undated part:
/// <c>Unscheduled + Overpaid = UnscheduledPaid + UnscheduledRemaining + UnscheduledCancelled</c>.
/// </summary>
public sealed record LoanScheduleInput(
    LoanId LoanId,
    string Name,
    CurrencyId CurrencyId,
    IReadOnlyList<LoanScheduleItemInput> Items,
    decimal Unscheduled,
    decimal UnscheduledPaid,
    decimal UnscheduledRemaining,
    decimal UnscheduledCancelled,
    decimal Overpaid);

/// <summary>A posting of a transaction: signed amount on one account in the account currency (ADR-0014 §1).</summary>
public sealed record PlanPostingInput(AccountId AccountId, WalletId WalletId, CurrencyId CurrencyId, decimal Amount);

/// <summary>
/// A non-deleted transaction of the ledger (port IOperationLedgerLookup). <paramref name="Amount"/> is unsigned
/// for Income/Expense/Transfer and signed for corrections; links explain a fact, never add a second one.
/// </summary>
public sealed record PlanLedgerOperationInput(
    OperationId OperationId,
    PlanLedgerKind Kind,
    DateOnly OperationDate,
    CurrencyId CurrencyId,
    decimal Amount,
    OperationTypeId? OperationTypeId,
    IReadOnlyList<PlanPostingInput> Postings,
    PlannedTransactionId? PlannedTransactionId = null,
    DateOnly? OccurrenceDate = null,
    LoanId? LoanId = null,
    FundId? FundId = null);

/// <summary>An account of any wallet (port IWalletScopeSource); balances before AccountingStartDate are 0.</summary>
/// <param name="IsArchived">The account or its wallet is archived — a reserve plan on it is not covered (ADR-0017 §14).</param>
public sealed record PlanAccountInput(
    AccountId AccountId,
    WalletId WalletId,
    CurrencyId CurrencyId,
    decimal CurrentBalance,
    decimal InitialBalance,
    DateOnly AccountingStartDate,
    bool IsArchived = false);

/// <summary>An active fund (port IFundReservesSource): target and what is left to it in the fund currency, oldest first.</summary>
public sealed record PlanFundInput(
    FundId FundId,
    string Name,
    CurrencyId CurrencyId,
    decimal TargetAmount,
    decimal RemainingToTarget,
    LoanId? LinkedLoanId,
    DateTimeOffset CreatedAt);

/// <summary>An allocation of an active fund on an account, in the account currency (port IFundReservesSource).</summary>
public sealed record PlanFundAllocationInput(FundId FundId, AccountId AccountId, decimal Amount, LoanId? LinkedLoanId);

/// <summary>
/// An occurrence of a reserve plan of an active fund (port IFundReservePlansSource, ADR-0017 §14): the amount is in the
/// account currency. <paramref name="WalletId"/> is null when the account was deleted.
/// </summary>
public sealed record PlanReserveOccurrenceInput(
    Guid ReservePlanId,
    FundId FundId,
    AccountId AccountId,
    WalletId? WalletId,
    CurrencyId CurrencyId,
    DateOnly Date,
    decimal Amount,
    DateTimeOffset PlanCreatedAt);

/// <summary>A limit of a budget category with its actual of the whole month (port IBudgetAnalyticsSource, ADR-0017 §13).</summary>
/// <param name="Actual">Actual of the category in the budget currency, as GET /budgets/{id}/execution (all wallets, historical rate).</param>
/// <param name="OperationTypeIds">Operation types of the category — its still expected planned expenses are subtracted.</param>
public sealed record PlanBudgetCategoryInput(
    ExpenseCategoryId ExpenseCategoryId,
    string Name,
    decimal Limit,
    decimal Actual,
    IReadOnlyList<OperationTypeId> OperationTypeIds);

/// <summary>A monthly budget in its own currency (port IBudgetAnalyticsSource): limits, actual, unbudgeted actual, excluded operations.</summary>
/// <param name="Month">First day of the budget month.</param>
public sealed record PlanBudgetInput(
    BudgetId BudgetId,
    DateOnly Month,
    CurrencyId CurrencyId,
    IReadOnlyList<PlanBudgetCategoryInput> Categories,
    decimal UnbudgetedActual,
    int ExcludedOperationCount);

/// <summary>Key of a day-end balance of an account (port IAccountClosingBalancesLookup).</summary>
public readonly record struct PlanAccountDate(AccountId AccountId, DateOnly Date);

/// <summary>
/// Everything the pure <see cref="FinancialPlanCalculator"/> needs, already read by the handler in one snapshot.
/// <para>
/// <see cref="Occurrences"/> must hold every occurrence with EffectiveDate in [From, To] and every occurrence
/// with Remaining &gt; 0 and EffectiveDate before To (overdue of any age — it is carried to asOf once, without an
/// overdue window — and the months between asOf and From of a future period). <see cref="ClosingBalances"/> must hold the closings of
/// <see cref="FinancialPlanCalculator.RequiredClosingDates"/> for every account; for a date on or after asOf
/// the current balance is used when a closing is absent.
/// </para>
/// </summary>
public sealed record FinancialPlanInput(
    DateOnly AsOf,
    DateOnly From,
    DateOnly To,
    PlanScopeInput Scope,
    IReadOnlyList<PlanAccountInput> Accounts,
    IReadOnlyDictionary<PlanAccountDate, decimal> ClosingBalances,
    IReadOnlyList<PlanOccurrenceInput> Occurrences,
    IReadOnlyList<LoanScheduleInput> Loans,
    IReadOnlyList<PlanLedgerOperationInput> Ledger,
    IReadOnlyList<PlanFundAllocationInput> FundAllocations,
    IReadOnlyList<PlanBudgetInput>? Budgets = null,
    IReadOnlyList<PlanOccurrenceInput>? BudgetTailOccurrences = null,
    IReadOnlyList<PlanFundInput>? Funds = null,
    IReadOnlyList<PlanReserveOccurrenceInput>? ReserveOccurrences = null)
{
    /// <summary>Budgets of the months from the month of min(From, asOf) to the month of To (ADR-0017 §13).</summary>
    public IReadOnlyList<PlanBudgetInput> BudgetList => Budgets ?? [];

    /// <summary>
    /// Occurrences after To up to the end of its month — only for the still expected planned expenses of a budget
    /// category (plannedRemaining of the month of To, ADR-0017 §13); they are not part of the schedule or trajectory.
    /// </summary>
    public IReadOnlyList<PlanOccurrenceInput> BudgetTailOccurrenceList => BudgetTailOccurrences ?? [];

    /// <summary>Active funds for reserves.funds[] (ADR-0017 §7); the allocations themselves are <see cref="FundAllocations"/>.</summary>
    public IReadOnlyList<PlanFundInput> FundList => Funds ?? [];

    /// <summary>
    /// Occurrences of the reserve plans dated within [asOf, To] (ADR-0017 §14); earlier ones are ignored — a reserve
    /// already made is in the current allocations.
    /// </summary>
    public IReadOnlyList<PlanReserveOccurrenceInput> ReserveOccurrenceList => ReserveOccurrences ?? [];
}
