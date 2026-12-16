namespace LupexWallet.Planning.Api;

// DTO по контракту docs/api/openapi.yaml (тег Planning; схемы PlannedTransaction, PlannedOccurrence и др.).

public sealed record MoneyResponse(string Amount, Guid CurrencyId);

public sealed record CursorPageMeta(string? NextCursor, bool HasMore);

/// <summary>Interval defaults to 1; Until and Count are mutually exclusive; DayOfMonth (1–31) only for Monthly.</summary>
public sealed record RecurrenceContract(string Frequency, int? Interval, DateOnly? Until, int? Count, int? DayOfMonth = null);

/// <summary>Amount is nullable so that a missing field is answered with 400 instead of a zero amount.</summary>
public sealed record PlannedTransactionWriteRequest(
    Guid OperationTypeId,
    decimal? Amount,
    Guid CurrencyId,
    Guid? WalletId,
    string? Description,
    DateOnly StartDate,
    RecurrenceContract? Recurrence);

public sealed record PlannedTransactionResponse(
    Guid Id,
    Guid OperationTypeId,
    string Direction,
    MoneyResponse Amount,
    Guid? WalletId,
    string? Description,
    DateOnly StartDate,
    RecurrenceContract? Recurrence,
    string Status,
    bool HasExecutions,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? FinishedAt,
    IReadOnlyList<PlannedAmountChangeResponse> AmountChanges,
    Guid? LoanId,
    string? LoanLinkState,
    Guid? FundId);

/// <summary>PUT /planned-transactions/{id}/loan-link (ADR-0020 §2, R1b).</summary>
public sealed record PlannedLoanLinkRequest(Guid? LoanId, string? State);

/// <summary>PUT /planned-transactions/{id}/fund-link (ADR-0020 §2, R1b).</summary>
public sealed record PlannedFundLinkRequest(Guid? FundId);

/// <summary>Plan amount from a date on (ADR-0010 §6, В12).</summary>
public sealed record PlannedAmountChangeResponse(DateOnly EffectiveFrom, MoneyResponse Amount);

public sealed record PlannedTransactionPageResponse(IReadOnlyList<PlannedTransactionResponse> Data, CursorPageMeta Pagination);

public sealed record PlannedOccurrenceExecutionResponse(Guid OperationId, MoneyResponse Amount, bool IsOperationDeleted, DateTimeOffset ExecutedAt);

public sealed record PlannedOccurrenceResponse(
    Guid PlannedTransactionId,
    DateOnly OccurrenceDate,
    DateOnly EffectiveDate,
    Guid OperationTypeId,
    string Direction,
    Guid? WalletId,
    string? Description,
    MoneyResponse PlannedAmount,
    MoneyResponse ExecutedAmount,
    MoneyResponse ExpectedAmount,
    string Status,
    bool IsOverdue,
    bool IsMoved,
    bool IsAmountChanged,
    IReadOnlyList<PlannedOccurrenceExecutionResponse> Executions,
    string? LoanLinkState,
    Guid? FundId = null);

public sealed record PlannedOccurrenceListResponse(DateOnly From, DateOnly To, IReadOnlyList<PlannedOccurrenceResponse> Data);

public sealed record PlannedOccurrenceMoveRequest(DateOnly? Date);

/// <summary>
/// Amount null returns the occurrence to the plan amount. ApplyToFollowing true sets the amount of this and
/// all following occurrences (ADR-0010 §6, В12); then Amount is required.
/// </summary>
public sealed record PlannedOccurrenceAmountRequest(decimal? Amount, bool? ApplyToFollowing = null);

/// <summary>All fields optional: the plan wallet, the remaining amount and the effective date are used by default.</summary>
/// <summary>Parts — explicit spill parts from other accounts (expense only, ADR-0012 М7), as in OperationCreateRequest.</summary>
public sealed record PlannedOccurrenceExecuteRequest(
    Guid? WalletId, decimal? Amount, DateOnly? OperationDate, IReadOnlyList<OperationPartRequest>? Parts = null, decimal? ManualRate = null);

/// <summary>OperationPartRequest of openapi.yaml: Amount in the account currency, CoveredAmount in the operation currency.</summary>
public sealed record OperationPartRequest(Guid? AccountId, decimal? Amount, decimal? CoveredAmount);

public sealed record PlannedOccurrenceExecutionResultResponse(PlannedOccurrenceResponse Occurrence, Guid OperationId);

// ---- Spending plans (ADR-0019; openapi SpendingPlan*) ----

/// <summary>POST /spending-plans. Amount is nullable so that a missing field is answered with 400.</summary>
public sealed record SpendingPlanCreateRequest(
    string? Name,
    Guid? CurrencyId,
    decimal? Amount,
    DateOnly? StartDate,
    DateOnly? EndDate,
    IReadOnlyList<Guid>? WalletIds,
    IReadOnlyList<Guid>? OperationTypeIds);

/// <summary>PATCH /spending-plans/{id}: a missing field is unchanged; a base change needs ConfirmRecalculation = true.</summary>
public sealed record SpendingPlanUpdateRequest(
    string? Name,
    Guid? CurrencyId,
    decimal? Amount,
    DateOnly? StartDate,
    DateOnly? EndDate,
    IReadOnlyList<Guid>? WalletIds,
    IReadOnlyList<Guid>? OperationTypeIds,
    bool? ConfirmRecalculation);

public sealed record SpendingPlanResponse(
    Guid Id,
    string Name,
    Guid CurrencyId,
    string Amount,
    DateOnly StartDate,
    DateOnly EndDate,
    DateOnly? FinishedOn,
    IReadOnlyList<Guid> WalletIds,
    IReadOnlyList<Guid> OperationTypeIds,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

// ---- Saved financial plans (ADR-0020 §5, R4; openapi SavedFinancialPlan*) ----

/// <summary>An entry of the template or of a month (request and response): amount — decimal string.</summary>
public sealed record SavedFinancialPlanEntryContract(
    string? Kind,
    Guid? SourceId,
    string? Name,
    decimal? Amount,
    IReadOnlyList<Guid>? OperationTypeIds,
    bool? Excluded,
    Guid? CurrencyId = null);

/// <summary>#126/#127: CurrencyId — the currency of a DebtRepayment / GoalSaving amount (null for the other kinds).</summary>
public sealed record SavedFinancialPlanEntryResponse(
    string Kind,
    Guid SourceId,
    string? Name,
    string? Amount,
    IReadOnlyList<Guid> OperationTypeIds,
    bool Excluded,
    Guid? CurrencyId = null);

/// <summary>POST /financial-plans.</summary>
public sealed record SavedFinancialPlanCreateRequest(string? Name, DateOnly? From, DateOnly? To, Guid? CurrencyId, string? Scope);

/// <summary>PATCH /financial-plans/{id}: version is required; a missing field is unchanged.</summary>
public sealed record SavedFinancialPlanUpdateRequest(int? Version, string? Name, DateOnly? From, DateOnly? To, Guid? CurrencyId, string? Scope);

/// <summary>PUT /financial-plans/{id}/template and /months/{month}.</summary>
public sealed record SavedFinancialPlanEntriesRequest(int? Version, IReadOnlyList<SavedFinancialPlanEntryContract>? Entries);

/// <summary>POST /financial-plans/{id}/archive.</summary>
public sealed record SavedFinancialPlanCommandRequest(int? Version);

public sealed record SavedFinancialPlanMonthResponse(string Month, bool Closed, bool HasOverride, IReadOnlyList<SavedFinancialPlanEntryResponse> Entries);

/// <summary>A history record header (#114): kind Approved (before #114) or Change (automatic).</summary>
public sealed record SavedFinancialPlanHistoryHeaderResponse(
    int Number, string Kind, string? Action, DateTimeOffset RecordedAt, DateOnly AsOf, int? PlanVersion);

/// <summary>Another open plan of the same scope occupying months of this one (legacy data, ADR-0024 §6).</summary>
public sealed record SavedFinancialPlanOverlapResponse(Guid PlanId, string Name, DateOnly From, DateOnly To, IReadOnlyList<string> Months);

public sealed record SavedFinancialPlanResponse(
    Guid Id,
    string Name,
    DateOnly From,
    DateOnly To,
    Guid CurrencyId,
    string Scope,
    string Status,
    int Version,
    int LatestRevision,
    DateTimeOffset? ArchivedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string EditFrom,
    bool IsEmpty,
    bool ParametersEditable,
    IReadOnlyList<SavedFinancialPlanEntryResponse> Template,
    IReadOnlyList<SavedFinancialPlanMonthResponse> Overrides,
    IReadOnlyList<SavedFinancialPlanMonthResponse> Months,
    IReadOnlyList<SavedFinancialPlanHistoryHeaderResponse> History,
    IReadOnlyList<SavedFinancialPlanOverlapResponse> Overlaps);

public sealed record FinancialPlanExpandedItemResponse(
    string Kind, Guid SourceId, string Name, string Direction, string? Amount, string Status, string? Reason,
    FinancialPlanExpandedItemRefResponse? IncludedIn);

/// <summary>Release blocker #98: the limit of the month an item is inside of; null in revisions approved before #98.</summary>
public sealed record FinancialPlanExpandedItemRefResponse(string Kind, Guid SourceId);

public sealed record FinancialPlanExpandedMonthResponse(
    string Month, bool Closed, string? Income, string? Assigned, string? Unallocated, IReadOnlyList<FinancialPlanExpandedItemResponse> Items);

public sealed record FinancialPlanExpansionResponse(
    DateOnly AsOf,
    Guid CurrencyId,
    DateOnly RatesAsOfDate,
    string RateSource,
    FinancialPlanExpansionCoverageResponse Coverage,
    IReadOnlyList<FinancialPlanExpandedMonthResponse> Months);

public sealed record FinancialPlanExpansionCoverageResponse(string Status, IReadOnlyList<string> Reasons);

public sealed record SavedFinancialPlanRevisionParametersResponse(
    string Name, DateOnly From, DateOnly To, Guid CurrencyId, string Scope, string Status, int Version,
    IReadOnlyList<SavedFinancialPlanRevisionMonthResponse> Months);

/// <summary>A month of a history record: its entries with the context of their sources at the time of the record (#116, N3).</summary>
public sealed record SavedFinancialPlanRevisionMonthResponse(
    string Month, bool Closed, bool HasOverride, IReadOnlyList<SavedFinancialPlanRevisionEntryResponse> Entries);

/// <summary>
/// An entry of a history record (#116, N3): the entry plus the context of its source stored with the record —
/// <c>UnavailableReason</c> (the source was unavailable then; null — available or not recorded) and <c>Direction</c>
/// (<c>Income</c>/<c>Expense</c> of a planned transaction; null — not recorded or another kind).
/// </summary>
public sealed record SavedFinancialPlanRevisionEntryResponse(
    string Kind,
    Guid SourceId,
    string? Name,
    string? Amount,
    IReadOnlyList<Guid> OperationTypeIds,
    bool Excluded,
    string? UnavailableReason,
    string? Direction,
    Guid? CurrencyId = null);

/// <summary>A history record (#114): an approved revision made before #114 or an automatic Change record.</summary>
public sealed record SavedFinancialPlanRevisionResponse(
    Guid FinancialPlanId,
    int Number,
    string Kind,
    string? Action,
    int? PlanVersion,
    DateTimeOffset RecordedAt,
    DateTimeOffset? ApprovedAt,
    DateOnly AsOf,
    SavedFinancialPlanRevisionParametersResponse Parameters,
    System.Text.Json.JsonElement? Changes,
    FinancialPlanExpansionResponse? Expansion);
