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
/// Read-only port of Planning for Reporting (ADR-0020 §5, R4; ADR-0001 way 3): the active plan for the projection and the
/// daily limit, and any plan for its rolling forecast. One query each; the active plan is read without the availability of
/// its sources (the projection needs only the assignments).
/// </summary>
public interface IFinancialPlansSource
{
    /// <summary>The only Active plan, or null.</summary>
    Task<FinancialPlanDefinitionView?> GetActiveAsync(CancellationToken cancellationToken);

    /// <summary>A non-deleted plan with the current names and availability of its sources, or null.</summary>
    Task<FinancialPlanDefinitionView?> GetWithSourcesAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// R5 (ADR-0020 §5–6): the frozen baseline of an approved revision of the plan — <paramref name="number"/>, or the latest
    /// one when null; null when the plan has no such revision (or was never approved).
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
