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
}

/// <summary>A month of the plan (first day) with its entries in force (template version, then the override).</summary>
public sealed record FinancialPlanMonthView(DateOnly Month, IReadOnlyList<FinancialPlanEntryView> Entries);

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
    IReadOnlyList<FinancialPlanMonthView> Months);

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

    /// <summary>A non-deleted plan (archived too) with the current names and availability of its sources, or null.</summary>
    Task<FinancialPlanDefinitionView?> GetWithSourcesAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// R5 (until #115 removes the baseline): an approved revision made before #114 — <paramref name="number"/>, or the latest
    /// approved one when null; null when there is none (an automatic history record is never a baseline).
    /// </summary>
    Task<FinancialPlanBaselineView?> GetRevisionAsync(Guid id, int? number, CancellationToken cancellationToken);
}

/// <summary>
/// R5: an approved revision as the baseline of the plan/fact matrix — its number, approval time, the business date of the
/// valuation and the expansion stored at approval (never recalculated).
/// </summary>
public sealed record FinancialPlanBaselineView(int Number, DateTimeOffset ApprovedAt, DateOnly AsOf, FinancialPlanExpansionView Expansion);

/// <summary>An expanded item of a month: the amount in the plan currency (null — no rate or the source is unavailable).</summary>
/// <param name="Direction">
/// Income, Expense, Reserve (fund contributions), Limit (everyday and budget limits) or Unknown (release blocker #98: a deleted
/// planned transaction whose direction cannot be read — neither income nor an assignment).
/// </param>
/// <param name="Status">Ok, Unavailable, RateMissing, OutsideScope, NoBudget, Conflict.</param>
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
/// Reverse port (ADR-0001: declared by the consumer Planning, implemented by Reporting): expands the parameters of a plan into
/// planned amounts by month with the shared projection, so that an approved revision stores them with its date, rates and
/// coverage. Pure read; creates nothing.
/// </summary>
public interface IFinancialPlanExpansion
{
    Task<FinancialPlanExpansionView> ExpandAsync(FinancialPlanDefinitionView plan, CancellationToken cancellationToken);
}
