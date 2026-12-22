using LupexWallet.SharedKernel;

namespace LupexWallet.Planning.Application;

/// <summary>What a plan entry refers to (port mirror of the domain kind, ADR-0020 §5).</summary>
public enum FinancialPlanEntryKind
{
    PlannedTransaction,
    Loan,
    Fund,
    BudgetCategory,
    Everyday,

    /// <summary>#126: the common monthly debt repayment budget (own id, currency and amount; Reporting distributes it).</summary>
    DebtRepayment,

    /// <summary>#127: the monthly saving towards one Goal fund (source id — the fund).</summary>
    GoalSaving,
}

/// <summary>Scope of a saved plan (port mirror): the operational scopes of Reporting.</summary>
public enum FinancialPlanScopeKind
{
    SpendableIncluded,
    IncludedInTotal,
}

/// <summary>
/// A resolved entry of a month. <see cref="Name"/> — of an everyday assignment, or the current name of the source when the
/// definition was read with availability; <see cref="UnavailableReason"/> — the source was deleted, cancelled, closed or
/// archived (ADR-0020 §5: shown explicitly, never silently substituted).
/// </summary>
public sealed record FinancialPlanEntryView(
    FinancialPlanEntryKind Kind,
    Guid SourceId,
    string? Name,
    decimal? Amount,
    IReadOnlyList<Guid> OperationTypeIds)
{
    public string? UnavailableReason { get; init; }

    /// <summary>
    /// Release blocker #98: the direction of a planned transaction (<c>Income</c>/<c>Expense</c>) read from its source; null — not
    /// read (no sources) or the source is deleted: the consumer must not assume an expense.
    /// </summary>
    public string? Direction { get; init; }

    /// <summary>#116 (ADR-0025 §1): the entry of this month comes from a month override, not from the template.</summary>
    public bool HasOverride { get; init; }

    /// <summary>
    /// #126/#127: the currency of the amount of a debt repayment / goal saving item. #143: of a category limit — only an amount
    /// carried over by the migration without a rate (the currency of its budget); null — the plan currency.
    /// </summary>
    public Guid? CurrencyId { get; init; }
}

/// <summary>A month of the plan (first day) with its entries in force (template version, then the override).</summary>
public sealed record FinancialPlanMonthView(DateOnly Month, IReadOnlyList<FinancialPlanEntryView> Entries)
{
    /// <summary>
    /// #115/#116 (ADR-0025 §1): the references excluded in this month by an override (their source does not take part in the
    /// month; the matrix keeps the row with planned 0 and sends its fact to «Вне плана»).
    /// </summary>
    public IReadOnlyList<FinancialPlanEntryView> Excluded { get; init; } = [];
}

/// <summary>The parameters of a saved plan for the projection (no computed values).</summary>
public sealed record FinancialPlanDefinitionView(
    Guid Id,
    string Name,
    DateOnly From,
    DateOnly To,
    CurrencyId CurrencyId,
    FinancialPlanScopeKind Scope,
    string Status,
    int Version,
    IReadOnlyList<FinancialPlanMonthView> Months)
{
    /// <summary>
    /// #143: the entries of the template in force now (what the column «Шаблон» edits) — the amount of a category limit is the
    /// template's own, not derived from the months. Not stored in the history records.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<FinancialPlanEntryView> Template { get; init; } = [];
}

/// <summary>
/// Read-only port of Planning for Reporting (ADR-0024 §3, #114; ADR-0001 way 3): the open plans of a range for the month-by-month
/// applicability of the projection and the daily limit, and any plan with its sources for its matrix and rolling forecast.
/// </summary>
public interface IFinancialPlansSource
{
    /// <summary>
    /// The open (non-archived, non-deleted) plans whose period intersects [<paramref name="from"/>, <paramref name="to"/>], without
    /// the availability of their sources (the projection needs only the assignments). Replaces the single active plan (#114).
    /// </summary>
    Task<IReadOnlyList<FinancialPlanDefinitionView>> ListOpenAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>
    /// A non-deleted plan (archived too) with the current names and availability of its sources, or null. The direction of a
    /// deleted planned transaction comes from the history of the plan when it is known there (ADR-0024 §3, #115), else null.
    /// </summary>
    Task<FinancialPlanDefinitionView?> GetWithSourcesAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The captured planned intents of a plan (ADR-0024 §5), every month; empty — never captured.</summary>
    Task<IReadOnlyList<FinancialPlanIntentView>> ListIntentsAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>
/// A captured planned intent (ADR-0024 §5): month, reference, occurrence key (<c>*</c> — the marker), its date, the nominal
/// amount in the currency of the source (only <c>Known</c>), the state (<c>Known</c>, <c>Removed</c>, <c>NotApplicable</c>,
/// <c>Captured</c>, <c>Unknown</c>) and the business date of the capture.
/// </summary>
public sealed record FinancialPlanIntentView(
    DateOnly Month,
    FinancialPlanEntryKind Kind,
    Guid SourceId,
    string OccurrenceKey,
    DateOnly? OccurrenceDate,
    decimal? Amount,
    CurrencyId? CurrencyId,
    string State,
    DateOnly CapturedAsOf);

/// <summary>An expanded item of a month: the amount in the plan currency (null — no rate or the source is unavailable).</summary>
/// <param name="Direction">
/// Income, Expense, Reserve (fund contributions), Limit (everyday and budget limits) or Unknown (release blocker #98: a deleted
/// planned transaction whose direction cannot be read — neither income nor an assignment).
/// </param>
/// <param name="Status">
/// Ok, Unavailable, RateMissing, OutsideScope, Conflict, NoAmount (#143: a category limit without an amount in the month);
/// NoBudget — only in revisions approved before #143.
/// </param>
public sealed record FinancialPlanExpandedItem(
    FinancialPlanEntryKind Kind,
    Guid SourceId,
    string Name,
    string Direction,
    decimal? Amount,
    string Status,
    string? Reason)
{
    /// <summary>
    /// Release blocker #98: the limit (everyday assignment or budget category link of the same month) whose operation types
    /// include this planned transaction or loan payment — the item is inside that cap: its amount is already part of the
    /// limit's amount and does not add to the month's assigned. Null — on its own (also in revisions approved before #98).
    /// </summary>
    public FinancialPlanItemRef? IncludedIn { get; init; }
}

/// <summary>A reference to an entry of a month: its kind and source id.</summary>
public sealed record FinancialPlanItemRef(FinancialPlanEntryKind Kind, Guid SourceId);

/// <summary>
/// An expanded month: the items, the expected resources (Income), the assignments (Expense + Reserve + Limit) and the
/// unallocated rest (Income − Assigned, may be negative; not cash or free). Totals are null when an amount has no rate.
/// </summary>
public sealed record FinancialPlanExpandedMonth(
    DateOnly Month,
    bool Closed,
    decimal? Income,
    decimal? Assigned,
    decimal? Unallocated,
    IReadOnlyList<FinancialPlanExpandedItem> Items);

/// <summary>The rolling forecast of a plan, or the frozen content of a revision: date, rates and coverage of the valuation.</summary>
public sealed record FinancialPlanExpansionView(
    DateOnly AsOf,
    CurrencyId CurrencyId,
    DateOnly RatesAsOfDate,
    string RateSource,
    string CoverageStatus,
    IReadOnlyList<string> CoverageReasons,
    IReadOnlyList<FinancialPlanExpandedMonth> Months);

/// <summary>
/// A nominal occurrence of a reference in a month found by the capture (ADR-0024 §5): its key, date, the nominal amount in
/// <paramref name="CurrencyId"/> (the currency of the source; null — the nominal cannot be established: a missing rate, or a fund
/// occurrence whose date passed without an execution record), and whether it has an execution record (a fund).
/// </summary>
public sealed record FinancialPlanCapturedOccurrence(string Key, DateOnly? Date, decimal? Amount, CurrencyId? CurrencyId, bool Executed = false);

/// <summary>
/// The nominal intent of a reference in an open month (ADR-0024 §3, §5): its occurrences; <paramref name="NotApplicable"/> —
/// the source has no nominal amount (Surplus, Manual without a reserve plan).
/// </summary>
public sealed record FinancialPlanCapturedSource(
    DateOnly Month,
    FinancialPlanEntryKind Kind,
    Guid SourceId,
    bool NotApplicable,
    IReadOnlyList<FinancialPlanCapturedOccurrence> Occurrences);

/// <summary>The capture of the open months of a plan on the business date <paramref name="AsOf"/>.</summary>
public sealed record FinancialPlanIntentCapture(DateOnly AsOf, IReadOnlyList<FinancialPlanCapturedSource> Sources);

/// <summary>
/// Reverse port (ADR-0001: declared by the consumer Planning, implemented by Reporting; ADR-0024 §3): the nominal planned
/// intents of the references of a plan in its open months by occurrence keys, read from the same shared projection
/// (<c>GetFinancialPlanQuery</c>, no second math) and, for the funds, their execution records and schedule dates. Called only by
/// the background capture (ADR-0024 §5), never from a command. Pure read; creates nothing. Replaces the expansion of an approved
/// revision (#114).
/// </summary>
public interface IFinancialPlanExpansion
{
    Task<FinancialPlanIntentCapture> CaptureIntentsAsync(FinancialPlanDefinitionView plan, CancellationToken cancellationToken);
}
