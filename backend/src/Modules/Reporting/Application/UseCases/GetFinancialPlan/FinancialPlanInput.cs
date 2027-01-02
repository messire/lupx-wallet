using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

/// <summary>Direction of a scheduled or forecast amount.</summary>
public enum PlanDirection
{
    Income,
    Expense,
}

/// <summary>Position of a period relative to asOf (ADR-0017 §2).</summary>
public enum PlanTimeframe
{
    Past,
    Current,
    Future,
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

/// <summary>State of the explicit plan ↔ loan link (ADR-0020 §2, R1b).</summary>
public enum PlanLoanLinkState
{
    /// <summary>Possible duplicate: both flows count; the affected metrics are partial where both take part.</summary>
    Pending,

    /// <summary>The plan represents the loan schedule: only the loan flow counts.</summary>
    Confirmed,

    /// <summary>Not a duplicate: independent flows.</summary>
    Rejected,

    /// <summary>Independent flows.</summary>
    Independent,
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
    bool IsAmountChanged = false)
{
    /// <summary>R1b (ADR-0020 §2): explicitly linked loan of the plan; null — no link.</summary>
    public LoanId? LinkedLoanId { get; init; }

    /// <summary>R1b: state of the loan link; null — no link (independent flows).</summary>
    public PlanLoanLinkState? LoanLinkState { get; init; }

    /// <summary>R1b: the plan is a payment of this fund goal; its forecast payment releases the fund reserve on the plan account.</summary>
    public FundId? FundId { get; init; }

    /// <summary>Confirmed: the plan represents the loan schedule and is not a flow of its own (shared <see cref="LoanLinkAttribution"/>).</summary>
    public bool RepresentsLoan => LoanLinkAttribution.RoleOf(LinkedLoanId, LoanLinkState) == LoanLinkRole.RepresentsLoan;
}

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
    decimal Overpaid)
{
    /// <summary>R1b (ADR-0020 §2): wallet of the future payments; with the loan currency it names their account. Null — unknown.</summary>
    public WalletId? DefaultWalletId { get; init; }

    /// <summary>R1b: expense type the payments count against in budgets; null — not mapped (budget coverage partial).</summary>
    public OperationTypeId? ExpenseOperationTypeId { get; init; }
}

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
    DateTimeOffset CreatedAt)
{
    /// <summary>#126: an active Debt without a loan link — a member of the debt repayment queue.</summary>
    public bool InDebtQueue { get; init; }

    /// <summary>#125: Goal, Debt or Unclassified.</summary>
    public string Kind { get; init; } = "Unclassified";

    /// <summary>Queue order: higher first, then the fund id.</summary>
    public int Priority { get; init; }

    /// <summary>The return date of a debt / the target date of a goal (a limit, never a payment).</summary>
    public DateOnly? TargetDate { get; init; }

    /// <summary>#126: the reserve journal of the fund is complete from this date (earlier months: actual incomplete); null — from its start.</summary>
    public DateOnly? ReserveJournalFrom { get; init; }
}

/// <summary>#126/#127: the kind of a budget item of a saved plan.</summary>
public enum PlanFundBudgetKind
{
    /// <summary>«Погашение долгов» — distributed over the debt queue.</summary>
    DebtRepayment,

    /// <summary>«Накопление на цель» — one Goal fund.</summary>
    GoalSaving,
}

/// <summary>
/// #126/#127: a budget item of an applied saved plan in one month — its amount in its own currency (0 — skipped), the goal of a
/// saving, and the attributed contributions already made in that month (journal of Funds, the scope accounts, in the budget currency
/// by Latest; null — a contribution without a rate, never 0).
/// </summary>
public sealed record PlanFundBudgetInput(
    Guid PlanId,
    DateOnly Month,
    PlanFundBudgetKind Kind,
    Guid EntryId,
    FundId? GoalFundId,
    decimal Amount,
    CurrencyId CurrencyId)
{
    public decimal? Actual { get; init; } = 0m;

    /// <summary>The month starts before the reserve journal of a target fund is complete: its actual cannot be reconstructed in full.</summary>
    public bool ActualIncomplete { get; init; }

    /// <summary>
    /// GoalSaving: the reserve journal of the goal is complete from this date (any fund status — a closed goal keeps it; Codex review
    /// of #133); null — complete from its start or not loaded (then the active fund list decides).
    /// </summary>
    public DateOnly? GoalJournalFrom { get; init; }

    /// <summary>Critic M3: a closed month — the actual in the calculation currency at the historical rates of the lines; null — unknown.</summary>
    public decimal? ClosedActualConverted { get; init; }
}

/// <summary>
/// A reserve position of an active fund (port IFundReservesSource, ADR-0032 §2; #160): AccountId — the account of an addressed
/// position, null — the whole wallet (<see cref="WalletId"/>); Amount — the nominal in <see cref="CurrencyId"/> (null — the
/// currency of the account, the legacy shape of the callers that give only addressed positions in the account currency).
/// </summary>
public sealed record PlanFundAllocationInput(FundId FundId, AccountId? AccountId, decimal Amount, LoanId? LinkedLoanId)
{
    /// <summary>The position id (FundReservePosition.AllocationId); Guid.Empty — unknown (tests).</summary>
    public Guid AllocationId { get; init; }

    /// <summary>The wallet of the position; null — the wallet of <see cref="AccountId"/>.</summary>
    public WalletId? WalletId { get; init; }

    /// <summary>The position currency; null — the currency of <see cref="AccountId"/>.</summary>
    public CurrencyId? CurrencyId { get; init; }
}

/// <summary>
/// #160 (ADR-0032 §3): a pair without a rate in the reserve coverage of a wallet and the amount (in From) it leaves unvalued — the
/// reserve is not zero, the reserved/free of the scope are partial with this pair and amount.
/// </summary>
public sealed record PlanReserveMissingRate(WalletId WalletId, CurrencyId FromCurrencyId, CurrencyId ToCurrencyId, decimal Amount);

/// <summary>A limit of a budget category with its actual of the whole month (port IBudgetAnalyticsSource, ADR-0017 §13).</summary>
/// <param name="Actual">Actual of the category in the budget currency, as GET /budgets/{id}/execution (all wallets, historical rate).</param>
/// <param name="OperationTypeIds">Operation types of the category — its still expected planned expenses are subtracted.</param>
public sealed record PlanBudgetCategoryInput(
    ExpenseCategoryId ExpenseCategoryId,
    string Name,
    decimal Limit,
    decimal Actual,
    IReadOnlyList<OperationTypeId> OperationTypeIds)
{
    /// <summary>R1b (ADR-0020 §2): the category is necessary — its residual estimate is in the mandatory trajectory.</summary>
    public bool IsNecessary { get; init; }
}

/// <summary>A monthly budget in its own currency (port IBudgetAnalyticsSource): limits, actual, unbudgeted actual, excluded operations.</summary>
/// <param name="Month">First day of the budget month.</param>
public sealed record PlanBudgetInput(
    BudgetId BudgetId,
    DateOnly Month,
    CurrencyId CurrencyId,
    IReadOnlyList<PlanBudgetCategoryInput> Categories,
    decimal UnbudgetedActual,
    int ExcludedOperationCount);

/// <summary>
/// The budget choice of a calendar month as resolved by Budgeting (ADR-0020 §2, R1b): the budgets the forecast uses, the
/// categories limited by two or more of them (not summed, partial) and the explicitly chosen budgets that no longer exist.
/// </summary>
/// <param name="Month">First day of the month.</param>
/// <param name="IsExplicit">The user chose the set explicitly (otherwise every budget of the month).</param>
public sealed record PlanBudgetSelectionInput(
    DateOnly Month,
    bool IsExplicit,
    IReadOnlyCollection<BudgetId> EffectiveBudgetIds,
    IReadOnlyCollection<ExpenseCategoryId> ConflictCategoryIds,
    IReadOnlyCollection<BudgetId> MissingBudgetIds)
{
    public bool Uses(BudgetId budgetId, ExpenseCategoryId categoryId) =>
        EffectiveBudgetIds.Contains(budgetId) && !ConflictCategoryIds.Contains(categoryId);
}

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
    IReadOnlyList<PlanBudgetSelectionInput>? BudgetSelections = null)
{
    /// <summary>
    /// R1b (ADR-0020 §2): the budget choice of the months; a month without an entry uses every budget (as before R1b, for
    /// callers that do not resolve the choice).
    /// </summary>
    public IReadOnlyList<PlanBudgetSelectionInput> BudgetSelectionList => BudgetSelections ?? [];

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
    /// #114 (ADR-0024 §3): the saved plans applied to this projection, each with only the months it applies to (the single open
    /// plan of the request scope covering the month, or the plan being expanded — all its months); empty — no plan, everything
    /// as before R4. Never two plans for one month.
    /// </summary>
    public IReadOnlyList<PlanAssignmentPlanInput> AssignmentPlans { get; init; } = [];

    /// <summary>
    /// #114: the months where open plans of the request scope overlap (legacy data): no assignment applies; the forecast, the free
    /// balance and the trajectory that would include them are partial with the reason.
    /// </summary>
    public IReadOnlyList<PlanMonthApplicability> PlanConflicts { get; init; } = [];

    /// <summary>
    /// #126/#127: the debt repayment and goal saving items of the applied saved plans, month by month. In such a month the item is
    /// the item's amount distributed to its funds (debts by priority, then the fund id) — #139: the only planned reserves.
    /// </summary>
    public IReadOnlyList<PlanFundBudgetInput> FundBudgets { get; init; } = [];

    /// <summary>
    /// #126/#127, #139: the dated reserve movements of the funds (journal of Funds: reserves, legacy executions and their undo, releases
    /// by the user) on the scope accounts in the budget months; netted per fund and month, never below 0.
    /// </summary>
    public IReadOnlyList<PlanFundContributionInput> FundContributions { get; init; } = [];

    /// <summary>
    /// #126: the actual spendings that are debt returns — recorded while their fund was a Debt (critic C2: by the type at the time of
    /// the fact; any status of the fund).
    /// </summary>
    public IReadOnlySet<OperationId> DebtReturnOperationIds { get; init; } = new HashSet<OperationId>();

    /// <summary>
    /// #160 (ADR-0032 §3): the reserved amount of each account after the coverage of the wallet (IFundReservationsLookup — the same
    /// numbers as free-funds): addressed positions, the covered parts of the whole-wallet positions and, on the primary account,
    /// their uncovered rest, in the account currency. Null — no coverage given (unit tests of the calculator): the addressed
    /// positions in the account currency are summed per account.
    /// </summary>
    public IReadOnlyDictionary<AccountId, decimal>? AccountReservations { get; init; }

    /// <summary>#160: the pairs without a rate of the reserve coverage (pair and amount), per wallet.</summary>
    public IReadOnlyList<PlanReserveMissingRate> ReserveMissingRates { get; init; } = [];
}

/// <summary>#126, #139: a dated reserve movement of a fund (signed), account currency; IsDebt — the fund was a Debt at the time of the line (critic C2).</summary>
public sealed record PlanFundContributionInput(FundId FundId, CurrencyId CurrencyId, DateOnly Date, decimal Amount, bool IsDebt);

/// <summary>Kind of a plan assignment in the projection (R4): an own everyday limit or the plan's limit of an expense category (#143).</summary>
public enum PlanAssignmentKind
{
    Everyday,
    BudgetCategory,
}

/// <summary>
/// An assignment of a month (R4): an everyday limit with its own amount (plan currency) and explicit expense types, or a limit of
/// the plan for an expense category (#143, ADR-0030): the amount of the plan in this month (null — not set) and the types the
/// category covers by the branches of the type tree (#141), whatever the monthly budgets hold.
/// </summary>
public sealed record PlanAssignmentInput(
    PlanAssignmentKind Kind, Guid SourceId, string Name, decimal? Amount, IReadOnlyList<OperationTypeId> OperationTypeIds)
{
    /// <summary>#143: the currency of an amount carried over by the migration without a rate; null — the plan currency.</summary>
    public CurrencyId? CurrencyId { get; init; }

    /// <summary>R1b (ADR-0020 §2), #143: the category is necessary — the residual of its limit is in the mandatory trajectory.</summary>
    public bool IsNecessary { get; init; }
}

/// <param name="Month">First day of the month.</param>
public sealed record PlanAssignmentMonthInput(DateOnly Month, IReadOnlyList<PlanAssignmentInput> Items);

/// <summary>
/// A saved plan whose assignments take part in the projection (R4): <see cref="From"/>/<see cref="To"/> — its whole period,
/// <see cref="Months"/> — only the months it applies to (#114).
/// </summary>
public sealed record PlanAssignmentPlanInput(
    Guid PlanId, string Name, CurrencyId CurrencyId, DateOnly From, DateOnly To, IReadOnlyList<PlanAssignmentMonthInput> Months)
{
    /// <summary>#126/#127: the debt repayment / goal saving items of the plan, by month (filtered with <see cref="Months"/>).</summary>
    public IReadOnlyList<PlanFundBudgetInput> FundBudgets { get; init; } = [];
}
