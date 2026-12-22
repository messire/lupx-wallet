using System.Globalization;
using LupexWallet.Funds.Application;
using LupexWallet.Planning.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

// ---- Model of GET /reporting/financial-plans/{id}/matrix (FinancialPlanMatrix in docs/api/openapi.yaml; R5, #115, #116) ----

/// <summary>Why a value of <see cref="MatrixAmounts"/> is null (ADR-0025 §1): never a silent 0.</summary>
public static class MatrixReason
{
    /// <summary>Fact, remaining and deviation of a future month — not applicable by time.</summary>
    public const string FutureMonth = "FutureMonth";

    /// <summary>
    /// The item has no nominal amount: a legacy «Fund» link (#139 — a fund has no contribution schedule; before it Surplus or Manual
    /// without a reserve plan) or a category limit without an amount in the month (#143: a link made before it whose template was
    /// never set — an absent amount, never a 0): the planned deviation does not apply.
    /// </summary>
    public const string NoPlannedAmount = "NoPlannedAmount";

    /// <summary>The intent of a closed month was not captured and cannot be restored (ADR-0024 §5).</summary>
    public const string IntentUnknown = "IntentUnknown";

    public const string RateMissing = "RateMissing";
    public const string SourceUnavailable = "SourceUnavailable";

    /// <summary>A conflict of the chosen budgets (R1b).</summary>
    public const string Conflict = "Conflict";

    /// <summary>A part is unknown (also «взнос до начала фиксации», ADR-0024 §5).</summary>
    public const string Partial = "Partial";

    /// <summary>Remaining and deviation of the period totals do not apply (ADR-0025 §1 «Итоги периода»).</summary>
    public const string Period = "Period";

    /// <summary>«Отклонение за закрытые месяцы» of a period without a closed month.</summary>
    public const string NoClosedMonths = "NoClosedMonths";

    /// <summary>
    /// Reasons of a null planned amount «without a plan by design» (ADR-0025 §1, review S3/S4): the item has no nominal (a legacy
    /// fund link, a category limit without an amount) or a budget conflict — its fact and forecast are not comparable with a plan.
    /// </summary>
    public static bool AddsNothing(string? reason) => reason is NoPlannedAmount or Conflict;

    /// <summary>
    /// Amounts that are «without a plan» in a sum (ADR-0025 §1, review S3/S4, C1): a planned amount null by design, or an
    /// unavailable source (SourceUnavailable) with no fact and no forecast. An unavailable source with a fact or a forecast is not:
    /// its planned is unknown, so the planned-based values of the sum are Partial (never «the fact fits a plan of 0»).
    /// </summary>
    public static bool WithoutPlan(MatrixAmounts a) => a.Planned is null && (AddsNothing(a.Unavailable.Planned)
        || (a.Unavailable.Planned == SourceUnavailable
            && (a.Actual == 0m || (a.Actual is null && a.Unavailable.Actual == FutureMonth))
            && a.Forecast == 0m));
}

/// <summary>
/// The fact and the forecast of the rows «without a plan» of a sum (ADR-0025 §1, review S3/S4): the planned-based values of the
/// sum are over the comparable rows only — <c>deviation = (actual − withoutPlan.actual) − planned</c>,
/// <c>forecastDeviation = (forecast − withoutPlan.forecast) − planned</c>.
/// </summary>
public sealed record MatrixWithoutPlan(MatrixValue Actual, MatrixValue Forecast)
{
    public static readonly MatrixWithoutPlan Zero = new(MatrixValue.Of(0m), MatrixValue.Of(0m));
}

/// <summary>The reason of each null value of <see cref="MatrixAmounts"/> (null — the value is known).</summary>
public sealed record MatrixUnavailable(
    string? Planned = null, string? Actual = null, string? Remaining = null, string? Deviation = null, string? Forecast = null,
    string? ForecastDeviation = null);

/// <summary>A value with the reason it is unknown.</summary>
public readonly record struct MatrixValue(decimal? Amount, string? Reason = null)
{
    public static MatrixValue Of(decimal amount) => new(amount);

    public static MatrixValue Unknown(string reason) => new(null, reason);

    public static MatrixValue operator +(MatrixValue a, MatrixValue b) =>
        a.Amount is { } x && b.Amount is { } y ? new MatrixValue(x + y) : new MatrixValue(null, a.Reason ?? b.Reason ?? MatrixReason.Partial);
}

/// <summary>
/// The amounts of a cell (#115, ADR-0025 §1) in the plan currency: <see cref="Planned"/> — the intent of the current version of the
/// plan; <see cref="Actual"/> — the fact (on asOf in the current month); <see cref="Remaining"/> = planned − actual;
/// <see cref="Deviation"/> = actual − planned; <see cref="Forecast"/> — fact + only the still expected rest;
/// <see cref="ForecastDeviation"/> = forecast − planned. <see cref="Unavailable"/> names the reason of every null.
/// </summary>
public sealed record MatrixAmounts(
    decimal? Planned, decimal? Actual, decimal? Remaining, decimal? Deviation, decimal? Forecast, decimal? ForecastDeviation,
    MatrixUnavailable Unavailable)
{
    public static readonly MatrixAmounts Zero = From(MatrixValue.Of(0m), MatrixValue.Of(0m), MatrixValue.Of(0m));

    /// <summary>Remaining, deviation and forecast deviation of one item from its planned, actual and forecast values.</summary>
    public static MatrixAmounts From(MatrixValue planned, MatrixValue actual, MatrixValue forecast)
    {
        var remaining = planned.Amount is { } p1 && actual.Amount is { } a1
            ? MatrixValue.Of(p1 - a1)
            : MatrixValue.Unknown(actual.Reason == MatrixReason.FutureMonth ? MatrixReason.FutureMonth : planned.Reason ?? actual.Reason ?? MatrixReason.Partial);
        var deviation = planned.Amount is { } p2 && actual.Amount is { } a2 ? MatrixValue.Of(a2 - p2) : remaining;
        var forecastDeviation = planned.Amount is { } p3 && forecast.Amount is { } f3
            ? MatrixValue.Of(f3 - p3)
            : MatrixValue.Unknown(planned.Reason ?? forecast.Reason ?? MatrixReason.Partial);
        return Build(planned, actual, remaining, deviation, forecast, forecastDeviation);
    }

    public static MatrixAmounts Build(
        MatrixValue planned, MatrixValue actual, MatrixValue remaining, MatrixValue deviation, MatrixValue forecast, MatrixValue forecastDeviation) => new(
        planned.Amount, actual.Amount, remaining.Amount, deviation.Amount, forecast.Amount, forecastDeviation.Amount,
        new MatrixUnavailable(
            planned.Amount is null ? planned.Reason ?? MatrixReason.Partial : null,
            actual.Amount is null ? actual.Reason ?? MatrixReason.Partial : null,
            remaining.Amount is null ? remaining.Reason ?? MatrixReason.Partial : null,
            deviation.Amount is null ? deviation.Reason ?? MatrixReason.Partial : null,
            forecast.Amount is null ? forecast.Reason ?? MatrixReason.Partial : null,
            forecastDeviation.Amount is null ? forecastDeviation.Reason ?? MatrixReason.Partial : null));

    /// <summary>The rows «without a plan» of a sum (groups, months, totals); null for an item or a line «Вне плана».</summary>
    public MatrixWithoutPlan? WithoutPlan { get; init; }

    public MatrixValue PlannedValue => new(Planned, Unavailable.Planned);
    public MatrixValue ActualValue => new(Actual, Unavailable.Actual);
    public MatrixValue RemainingValue => new(Remaining, Unavailable.Remaining);
    public MatrixValue DeviationValue => new(Deviation, Unavailable.Deviation);
    public MatrixValue ForecastValue => new(Forecast, Unavailable.Forecast);
    public MatrixValue ForecastDeviationValue => new(ForecastDeviation, Unavailable.ForecastDeviation);
}

/// <summary>Balances of the scope at a point (null — unknown: a historical reserve has no history, ADR-0017 §7).</summary>
public sealed record MatrixBalance(decimal? Cash, decimal? Reserved, decimal? Free);

/// <summary>
/// A drill-down line of an item: <c>Scheduled</c> (a planned occurrence / loan payment by its effective date), <c>Execution</c>
/// (an operation or an executed contribution), <c>Forecast</c> (a still expected movement or contribution by its projection
/// date), <c>Limit</c>/<c>Planned</c>/<c>Estimate</c> (of an assignment), <c>Intent</c> (a captured planned intent of a closed
/// month). Amounts in the plan currency. <see cref="Label"/> — the source of an off-plan line («Вне плана»).
/// </summary>
public sealed record MatrixDetail(string Type, DateOnly? Date, decimal? Amount, string? Status, Guid? OperationId)
{
    public string? Label { get; init; }
}

/// <summary>The rows of the plan in UI groups (#115/#116; not a new domain classification).</summary>
public static class MatrixGroup
{
    public const string Income = "Income";
    public const string Payments = "Payments";
    public const string Everyday = "Everyday";
    public const string Goals = "Goals";

    /// <summary>A deleted planned transaction whose direction is unknown: neither income nor an assignment (#98).</summary>
    public const string Unknown = "Unknown";
}

/// <summary>
/// A plan entry in a month: its source (kind + id), name, direction, UI group, the amounts, the effective assignment (#115: the
/// assignment of the financial forecast and «Нераспределено», not the planned amount) and the state.
/// <see cref="Status"/>: Ok, Unavailable, RateMissing, OutsideScope, Conflict, Excluded (#116).
/// </summary>
public sealed record MatrixItem(
    FinancialPlanEntryKind Kind,
    Guid SourceId,
    string Name,
    string Direction,
    string Group,
    MatrixAmounts Amounts,
    decimal? EffectiveAssigned,
    string Status,
    string? Reason,
    IReadOnlyList<MatrixDetail> Details)
{
    /// <summary>#98: the limit of the month this planned transaction / loan is inside of — its sums are part of the limit's row.</summary>
    public FinancialPlanItemRef? IncludedIn { get; init; }

    /// <summary>The entry of this month comes from a month override (#116).</summary>
    public bool HasOverride { get; init; }

    /// <summary>The reference is excluded in this month: the row stays with planned 0, its fact is in «Вне плана» (#116).</summary>
    public bool Excluded { get; init; }

    public bool Closed { get; init; }

    /// <summary>#126/#127: the breakdown of a debt repayment / goal saving item of the month (read-only); null for the other kinds.</summary>
    public MatrixFundBudget? FundBudget { get; init; }
}

/// <summary>
/// #126/#127: the breakdown of a budget item in a month, in the item currency (<see cref="CurrencyId"/>): planned, actual
/// contributions, distributed, the allocations in queue order, the unallocated rest (free; null — unknown), the actual returns of the
/// debts in the month (plan currency; separate from the contributions, never added to them) and the warnings.
/// </summary>
public sealed record MatrixFundBudget(
    Guid CurrencyId,
    decimal Planned,
    decimal? Actual,
    decimal? Distributed,
    decimal? Unallocated,
    string Status,
    IReadOnlyList<PlanFundBudgetAllocation> Allocations,
    decimal? Repaid,
    IReadOnlyList<string> Warnings);

/// <summary>A UI group of a month or of the period: the amounts of its rows (without the items inside a limit) and the effective assignment.</summary>
public sealed record MatrixGroupAmounts(string Group, MatrixAmounts Amounts, decimal? EffectiveAssigned);

/// <summary>A read-model line «Вне плана» (#115): planned 0, the fact and the expected movements not attributed to any row.</summary>
public sealed record MatrixOffPlanLine(MatrixAmounts Amounts, IReadOnlyList<MatrixDetail> Details);

public sealed record MatrixOffPlan(MatrixOffPlanLine Income, MatrixOffPlanLine Expense);

/// <summary>Executed contributions of funds that are not in the plan of the month — only a reconciliation line, not a reserve of the plan.</summary>
public sealed record MatrixReserveOutsidePlan(decimal? Amount, IReadOnlyList<MatrixDetail> Details);

/// <summary>
/// Reconciliation of the rows with the full fact of the projection (#115): the actual of the income rows (with «Вне плана»)
/// against <c>factIncome</c>, of the expense rows against <c>factExpense</c>; Partial with the reason otherwise.
/// </summary>
public sealed record MatrixReconciliation(
    decimal? ActualIncome, decimal? ActualExpense, PlanCoverageStatus Status, IReadOnlyList<string> Reasons, MatrixReserveOutsidePlan ReserveOutsidePlan);

/// <summary>
/// A month of the matrix (#115). Opening/closing balances come from the shared projection; <see cref="Income"/> — income rows +
/// «Вне плана»; <see cref="Expense"/> — payments + everyday limits + «Вне плана» (planned = the limits of the user + payments
/// outside limits, once); <see cref="Reserve"/> — the goals (without contributions outside the plan); <see cref="EffectiveAssigned"/>
/// — Σ effective assignments of the rows; <see cref="Unallocated"/> = income.planned − effectiveAssigned (not cash or free).
/// </summary>
public sealed record MatrixMonth(
    DateOnly Month,
    PlanTimeframe Timeframe,
    bool Closed,
    DateOnly? ActualAsOf,
    MatrixBalance Opening,
    MatrixBalance Closing,
    MatrixAmounts Income,
    MatrixAmounts Expense,
    MatrixAmounts Reserve,
    IReadOnlyList<MatrixGroupAmounts> Groups,
    MatrixOffPlan OffPlan,
    decimal? EffectiveAssigned,
    decimal? Unallocated,
    decimal FactIncome,
    decimal FactExpense,
    MatrixReconciliation Reconciliation,
    PlanDatedAmount MinCash,
    PlanDatedAmount MinFree,
    DateOnly? FirstNegativeCashDate,
    DateOnly? FirstNegativeFreeDate,
    decimal? Deficit,
    decimal ReserveShortfall,
    PlanCoverageStatus CoverageStatus,
    IReadOnlyList<string> CoverageReasons,
    IReadOnlyList<MatrixItem> Items)
{
    /// <summary>
    /// The plan or the fact of the month is incomplete (review S3/S4, C2): the reconciliation with the projection is Partial, an
    /// intent is unknown (IntentUnknown, «взнос до начала фиксации»), or a row of an unknown direction has a fact or a plan. Not the
    /// coverage of the balances (e.g. «История резервов не хранится»). Not part of the API.
    /// </summary>
    public bool PlanFactIncomplete { get; init; }

    /// <summary>
    /// #142: the structured reasons of <see cref="CoverageReasons"/> (the same sentences): only real gaps of the month. The regular
    /// limits of the model (the reserve history is not stored) are not a reason of the month — they are told at the value.
    /// </summary>
    public IReadOnlyList<PlanCoverageReason> CoverageDetails { get; init; } = [];

    /// <summary>
    /// #142: the completeness of <see cref="Closing"/>.Free itself — the FreeBalance coverage of the month in the shared projection
    /// (Unavailable with a Limitation for a past month). The coverage of the month is never carried onto this amount.
    /// </summary>
    public MatrixValueCoverage ClosingFreeCoverage { get; init; } = MatrixValueCoverage.Complete;
}

/// <summary>#142: the completeness of one amount of the matrix with its own reasons.</summary>
public sealed record MatrixValueCoverage(PlanCoverageStatus Status, IReadOnlyList<PlanCoverageReason> Details)
{
    public static readonly MatrixValueCoverage Complete = new(PlanCoverageStatus.Complete, []);
}

/// <summary>
/// «Отклонение за закрытые месяцы» (#115): Σ deviation of the closed months; Partial (sums null, months named) when a closed month
/// is incomplete, NotApplicable when there is none, Complete otherwise.
/// </summary>
public sealed record MatrixClosedMonths(
    int Count, decimal? Income, decimal? Expense, decimal? Reserve, string Status, IReadOnlyList<string> Reasons, MatrixClosedMonthsUnavailable Unavailable);

/// <summary>
/// The reason of each null of <see cref="MatrixClosedMonths"/>: Partial (a closed month is incomplete), NoClosedMonths, or the
/// reason «without a plan by design» (e.g. NoPlannedAmount — only Surplus funds in every closed month).
/// </summary>
public sealed record MatrixClosedMonthsUnavailable(string? Income, string? Expense, string? Reserve);

/// <summary>The current month of the period and the date of its fact («факт на сегодня»).</summary>
public sealed record MatrixCurrentMonth(DateOnly Month, DateOnly ActualAsOf);

/// <summary>
/// Totals of the period (#115): planned and forecast of every month, forecast deviation of the whole period, actual up to asOf;
/// remaining and deviation of the period do not apply (<see cref="MatrixReason.Period"/>).
/// </summary>
public sealed record MatrixTotals(
    MatrixAmounts Income,
    MatrixAmounts Expense,
    MatrixAmounts Reserve,
    IReadOnlyList<MatrixGroupAmounts> Groups,
    decimal? EffectiveAssigned,
    decimal? Unallocated,
    decimal FactIncome,
    decimal FactExpense,
    MatrixClosedMonths ClosedMonths,
    MatrixCurrentMonth? CurrentMonth,
    MatrixBalance Opening,
    MatrixBalance Closing,
    PlanDatedAmount MinFree,
    DateOnly? FirstNegativeCashDate,
    DateOnly? FirstNegativeFreeDate,
    decimal? Deficit,
    decimal ReserveShortfall);

/// <summary>
/// The template column of an editor row (#116): Amount (one amount in every open month), BySchedule, NoAmount (#139: a legacy «Fund» link
/// without a planned amount of its own — only its fact), Unknown.
/// </summary>
public sealed record MatrixRowTemplate(string State, decimal? Amount);

/// <summary>
/// The existing command an edit of the amount goes to (#116), or None with the reason. <paramref name="SourceCurrencyId"/> — the
/// currency of the linked source's own amount (planned transaction, budget of the month) when it is known: an <c>Edit*</c> action
/// is given only for a source in the plan currency; a source in another currency is <c>OpenSource</c> with the reason (review S5, C3).
/// </summary>
public sealed record MatrixEditAction(string Action, string? Reason = null, CurrencyId? SourceCurrencyId = null);

public sealed record MatrixRowEditActions(MatrixEditAction Template, MatrixEditAction Month);

/// <summary>A row of the editor (#116): one per entry of the plan over the period.</summary>
public sealed record MatrixRow(
    FinancialPlanEntryKind Kind,
    Guid SourceId,
    string Name,
    string Group,
    string Direction,
    bool Necessary,
    string? SecondaryLabel,
    string? UnavailableReason,
    MatrixRowTemplate Template,
    MatrixRowEditActions EditAction);

public sealed record MatrixPlanRef(Guid PlanId, string Name);

/// <summary>Global applicability of a month of the plan in its scope (#114/#116): Applied, Conflict (legacy overlap), Archived.</summary>
public sealed record MatrixApplicability(DateOnly Month, string Status, IReadOnlyList<MatrixPlanRef> ConflictingPlans);

/// <summary>Status of the reconciliation with the main page (ADR-0020 §3, issue #81; #114, ADR-0025 §3).</summary>
public enum MatrixMainPageStatus
{
    /// <summary>
    /// The plan is applicable (Applied) in the month of asOf in SpendableIncluded, same currency and asOf: the main page is
    /// calculated with it, the numbers must be equal.
    /// </summary>
    Comparable,

    /// <summary>The plan does not cover the month of asOf.</summary>
    MonthNotCovered,

    /// <summary>The main page has no primary wallet (setup needed).</summary>
    NoPrimaryWallet,

    /// <summary>The plan scope is not SpendableIncluded.</summary>
    ScopeMismatch,

    /// <summary>The plan currency is not the display currency of the primary wallet.</summary>
    CurrencyMismatch,

    /// <summary>The main page does not apply this plan in the month of asOf: open plans of SpendableIncluded overlap there (legacy).</summary>
    Conflict,

    /// <summary>The plan is archived: the main page is calculated without it.</summary>
    Archived,
}

/// <summary>
/// «Свободно на конец месяца» of the matrix (closing free of the month of asOf) next to the main page's freeEnd and the rest for
/// life («Доступно до конца месяца», a separate metric) of the main page. <see cref="Matches"/> — only when comparable.
/// </summary>
public sealed record MatrixMainPage(
    MatrixMainPageStatus Status,
    DateOnly? Month,
    decimal? MatrixFreeEnd,
    decimal? FreeEnd,
    decimal? AvailableToMonthEnd,
    CurrencyId? CurrencyId,
    bool? Matches,
    string? Reason);

/// <summary>
/// The plan/fact matrix of a saved plan against its current version (#115): every month, the totals of the period, the editor
/// rows (#116), the global applicability of its months and the reconciliation with the main page. No baseline, no revision.
/// </summary>
public sealed record FinancialPlanMatrix(
    Guid PlanId,
    string Name,
    string Status,
    DateOnly AsOf,
    DateOnly From,
    DateOnly To,
    CurrencyId CurrencyId,
    FinancialPlanScopeKind Scope,
    DateOnly RatesAsOfDate,
    string RateSource,
    bool IsEmpty,
    PlanCoverageStatus CoverageStatus,
    IReadOnlyList<string> CoverageReasons,
    IReadOnlyList<MatrixMonth> Months,
    MatrixTotals Totals,
    IReadOnlyList<MatrixRow> Rows,
    IReadOnlyList<MatrixApplicability> Applicability,
    MatrixMainPage MainPage)
{
    /// <summary>#126: the debt queue with the coverage forecast over the plan period (read-only; empty without a debt repayment item).</summary>
    public IReadOnlyList<PlanDebtForecast> DebtQueue { get; init; } = [];

    /// <summary>#142: the structured reasons of <see cref="CoverageReasons"/> — the real gaps of the months, one per sentence.</summary>
    public IReadOnlyList<PlanCoverageReason> CoverageDetails { get; init; } = [];

    /// <summary>#142: the amounts the shared projection left out for a missing rate; the rate reasons refer to them by id.</summary>
    public IReadOnlyList<PlanExclusion> Exclusions { get; init; } = [];
}

/// <summary>A dated contribution line of a fund (a reserve movement or a pre-journal legacy execution) in the plan currency (null — no rate).</summary>
public sealed record MatrixFundFact(Guid FundId, DateOnly Date, decimal? Amount);

/// <summary>
/// #139: the actual contribution of a fund in a month (plan currency) — its lines netted, never below 0 (null — a line without a rate);
/// <paramref name="IsDebt"/> — the lines written while the fund was a Debt (the actual of «Погашение долгов»).
/// </summary>
public sealed record MatrixFundMonthFact(Guid FundId, DateOnly Month, bool IsDebt, decimal? Amount, IReadOnlyList<MatrixFundFact> Lines);

/// <summary>
/// A legacy execution record of a fund contribution of the plan scope (#115, ADR-0025 §2; read-only since #139): the key (<c>scheduleId:revision:date</c>),
/// the account currency amounts (planned — null for Surplus; executed) and the same in the plan currency (null — no rate), and
/// whether the rest of the occurrence was cancelled.
/// </summary>
public sealed record MatrixFundRecord(
    Guid FundId,
    Guid ScheduleId,
    string Key,
    DateOnly OriginalDate,
    CurrencyId CurrencyId,
    decimal? PlannedAmount,
    decimal ExecutedAmount,
    decimal? Planned,
    decimal? Executed,
    bool RemainderCancelled);

/// <summary>
/// A captured planned intent (ADR-0024 §5) valued in the plan currency by the Latest rate: <see cref="Amount"/> — of a Known row
/// (null — no rate); <see cref="State"/> — Known, Removed, NotApplicable, Captured (the marker), Unknown.
/// </summary>
public sealed record MatrixIntent(
    DateOnly Month, FinancialPlanEntryKind Kind, Guid SourceId, string Key, DateOnly? Date, decimal? Amount, string State, DateOnly CapturedAsOf);

/// <summary>
/// The main page numbers for the reconciliation: null <see cref="Daily"/> with <see cref="PrimaryWalletMissing"/> — no primary
/// wallet; null both — the plan does not cover the month of asOf (the main page was not read).
/// </summary>
public sealed record MatrixDailyInput(DailyFinanceResult? Daily, bool PrimaryWalletMissing);

/// <summary>
/// Everything the pure builder reads besides the projection: intents, the legacy fund records (planned history), the actual contributions
/// of the funds by month (#139), open plans, main page.
/// </summary>
public sealed record MatrixInputs(
    IReadOnlyList<MatrixIntent> Intents,
    IReadOnlyList<MatrixFundRecord> FundRecords,
    IReadOnlyList<MatrixFundMonthFact> FundFacts,
    IReadOnlyList<FinancialPlanDefinitionView> OpenPlans,
    MatrixDailyInput? Daily)
{
    public static readonly MatrixInputs Empty = new([], [], [], [], null);
}

/// <summary>
/// Pure builder of the plan/fact matrix against the current version of the plan (#115, ADR-0025 §1, §6) over one calculated
/// projection of the plan period with the plan's own assignments (<see cref="FinancialPlanResult"/>). No second formula of balances
/// (opening/closing, lowest balances and the cash gap are those of the projection months); the items read the schedule, the facts,
/// the forecast movements, the planned reserves and the assignments of the same result, the captured intents (closed months) and
/// the fund execution records. Every operation is attributed once (by OperationId): to its planned transaction / loan row, else
/// to the limit of its type, else to «Вне плана».
/// </summary>
public static class FinancialPlanMatrixBuilder
{
    private const string Income = "Income";
    private const string Expense = "Expense";

    public static FinancialPlanMatrix Build(FinancialPlanDefinitionView plan, FinancialPlanResult result, MatrixInputs inputs)
    {
        var asOf = result.AsOf;
        var assignments = result.AppliedPlans.FirstOrDefault(p => p.PlanId == plan.Id)?.Items ?? [];
        var scheduleDirections = result.Scheduled.Items
            .Where(i => i.PlannedTransactionId is not null)
            .GroupBy(i => i.PlannedTransactionId!.Value.Value)
            .ToDictionary(g => g.Key, g => g.First().Direction);
        var months = new List<MatrixMonth>();
        foreach (var month in plan.Months.OrderBy(m => m.Month))
        {
            var projected = result.Months.FirstOrDefault(m => m.From <= month.Month && m.To >= month.Month);
            months.Add(new MonthBuilder(month, result, assignments, scheduleDirections, inputs, projected).Build());
        }

        var details = new List<PlanCoverageReason>();
        foreach (var reason in months.SelectMany(m => m.CoverageDetails))
        {
            var index = details.FindIndex(r => r.Text == reason.Text);
            if (index < 0)
            {
                details.Add(reason);
            }
            else
            {
                details[index] = details[index].WithExclusions(reason.ExclusionIds);
            }
        }

        var reasons = details.Select(d => d.Text).ToList();

        var isEmpty = plan.Months.All(m => m.Entries.Count == 0 && m.Excluded.Count == 0);
        return new FinancialPlanMatrix(
            plan.Id, plan.Name, plan.Status, asOf, plan.From, plan.To, plan.CurrencyId, plan.Scope,
            result.LatestRatesAsOfDate, result.RateSource, isEmpty,
            reasons.Count > 0 ? PlanCoverageStatus.Partial : PlanCoverageStatus.Complete, reasons,
            months, Totals(months, asOf), Rows(plan, months, result), Applicability(plan, inputs.OpenPlans),
            MainPage(plan, asOf, months, inputs.Daily))
        {
            DebtQueue = result.DebtQueue,
            CoverageDetails = details,
            Exclusions = result.Exclusions,
        };
    }

    /// <summary>Direction of an entry: a planned transaction — its source, else the schedule, else the history of the plan; never an expense by default.</summary>
    internal static string Direction(FinancialPlanEntryView entry, IReadOnlyDictionary<Guid, PlanDirection> directions) => entry.Kind switch
    {
        FinancialPlanEntryKind.PlannedTransaction => entry.Direction is Income or Expense
            ? entry.Direction
            : directions.TryGetValue(entry.SourceId, out var d)
                ? d == PlanDirection.Income ? Income : Expense
                : FinancialPlanExpansionService.UnknownDirection,
        FinancialPlanEntryKind.Loan => Expense,
        FinancialPlanEntryKind.Fund or FinancialPlanEntryKind.DebtRepayment or FinancialPlanEntryKind.GoalSaving => "Reserve",
        _ => "Limit",
    };

    internal static string GroupOf(FinancialPlanEntryKind kind, string direction) => kind switch
    {
        FinancialPlanEntryKind.Fund or FinancialPlanEntryKind.DebtRepayment or FinancialPlanEntryKind.GoalSaving => MatrixGroup.Goals,
        FinancialPlanEntryKind.Everyday or FinancialPlanEntryKind.BudgetCategory => MatrixGroup.Everyday,
        FinancialPlanEntryKind.Loan => MatrixGroup.Payments,
        _ => direction switch
        {
            Income => MatrixGroup.Income,
            Expense => MatrixGroup.Payments,
            _ => MatrixGroup.Unknown,
        },
    };

    private sealed class MonthBuilder(
        FinancialPlanMonthView month,
        FinancialPlanResult result,
        IReadOnlyList<PlanAssignmentResult> assignments,
        IReadOnlyDictionary<Guid, PlanDirection> directions,
        MatrixInputs inputs,
        PlanMonth? projected)
    {
        private readonly DateOnly _end = month.Month.AddMonths(1).AddDays(-1);
        private readonly DateOnly _asOf = result.AsOf;
        private readonly List<string> _reasons = [];

        private PlanTimeframe Timeframe => _end < _asOf ? PlanTimeframe.Past : month.Month > _asOf ? PlanTimeframe.Future : PlanTimeframe.Current;

        private bool Closed => Timeframe == PlanTimeframe.Past;

        private bool InMonth(DateOnly? date) => date is { } d && d >= month.Month && d <= _end;

        private sealed record Row(FinancialPlanEntryView Entry, string Direction, string Group, FinancialPlanItemRef Ref)
        {
            public FinancialPlanItemRef? IncludedIn { get; set; }
            public PlanAssignmentResult? Assignment { get; init; }
            public IReadOnlySet<OperationTypeId> Types { get; init; } = new HashSet<OperationTypeId>();
            public List<PlanActualItem> Facts { get; } = [];
        }

        public MatrixMonth Build()
        {
            var rows = month.Entries.DistinctBy(e => (e.Kind, e.SourceId)).Select(e =>
            {
                var direction = Direction(e, directions);
                var assignment = e.Kind is FinancialPlanEntryKind.Everyday or FinancialPlanEntryKind.BudgetCategory
                    ? assignments.FirstOrDefault(a => a.Month == month.Month && a.SourceId == e.SourceId)
                    : null;
                return new Row(e, direction, GroupOf(e.Kind, direction), new FinancialPlanItemRef(e.Kind, e.SourceId))
                {
                    Assignment = assignment,
                    Types = (assignment?.OperationTypeIds ?? []).ToHashSet(),
                };
            }).ToList();

            // #98: a planned expense / loan payment of a limit type is inside that limit (the first limit of the month wins).
            var caps = rows.Where(r => r.Assignment is { Limit: not null } && r.Types.Count > 0).ToList();
            foreach (var row in rows.Where(r => r.Entry.Kind is FinancialPlanEntryKind.PlannedTransaction or FinancialPlanEntryKind.Loan
                                                && r.Direction == Expense && r.Entry.UnavailableReason is null))
            {
                if (SavedPlanLimitAttribution.TypeOf(row.Entry.Kind, row.Entry.SourceId, result) is { } type
                    && caps.FirstOrDefault(c => c.Types.Contains(type)) is { } cap)
                {
                    row.IncludedIn = cap.Ref;
                }
            }

            // Every operation once (#98, #115): its planned transaction / loan row, else the limit of its type, else «Вне плана».
            var offPlanIncome = new List<(PlanActualItem Fact, string? Label)>();
            var offPlanExpense = new List<(PlanActualItem Fact, string? Label)>();
            var excludedLabels = month.Excluded.ToDictionary(e => (e.Kind, e.SourceId), e => e.Name);
            var actualFacts = Timeframe == PlanTimeframe.Future
                ? []
                : result.Actual.Where(a => InMonth(a.OperationDate) && a.Kind is PlanDirection.Income or PlanDirection.Expense).ToList();
            foreach (var fact in actualFacts)
            {
                var owner = rows.FirstOrDefault(r =>
                    (r.Entry.Kind == FinancialPlanEntryKind.PlannedTransaction && fact.PlannedTransactionId?.Value == r.Entry.SourceId)
                    || (r.Entry.Kind == FinancialPlanEntryKind.Loan && fact.LoanId?.Value == r.Entry.SourceId));
                if (owner is null && fact.Kind == PlanDirection.Expense && fact.OperationTypeId is { } type)
                {
                    owner = caps.FirstOrDefault(c => c.Types.Contains(type));
                }

                if (owner is not null)
                {
                    owner.Facts.Add(fact);
                    continue;
                }

                var label = fact.PlannedTransactionId is { } pt && excludedLabels.TryGetValue((FinancialPlanEntryKind.PlannedTransaction, pt.Value), out var ptName)
                    ? $"Исключено в месяце: «{ptName}»"
                    : fact.LoanId is { } loan && excludedLabels.TryGetValue((FinancialPlanEntryKind.Loan, loan.Value), out var loanName)
                        ? $"Исключено в месяце: «{loanName}»"
                        : fact.PlannedTransactionId is not null || fact.LoanId is not null ? "Источник не в плане месяца" : null;
                (fact.Kind == PlanDirection.Income ? offPlanIncome : offPlanExpense).Add((fact, label));
            }

            var items = new List<MatrixItem>();
            foreach (var row in rows)
            {
                items.Add(Item(row, rows));
            }

            foreach (var excluded in month.Excluded.Where(e => rows.All(r => r.Entry.Kind != e.Kind || r.Entry.SourceId != e.SourceId)))
            {
                var direction = Direction(excluded, directions);
                items.Add(new MatrixItem(
                    excluded.Kind, excluded.SourceId, excluded.Name ?? string.Empty, direction, GroupOf(excluded.Kind, direction),
                    MatrixAmounts.Zero, null, "Excluded", "Исключено в месяце", [])
                {
                    HasOverride = true,
                    Excluded = true,
                    Closed = Closed,
                });
            }

            var offPlan = new MatrixOffPlan(
                OffPlanLine(offPlanIncome, rows, caps, PlanDirection.Income), OffPlanLine(offPlanExpense, rows, caps, PlanDirection.Expense));
            return Assemble(items, offPlan, rows);
        }

        // ---- planned ----

        private MatrixValue Planned(Row row)
        {
            var entry = row.Entry;
            if (entry.Kind == FinancialPlanEntryKind.Everyday)
            {
                return entry.Amount is { } amount ? MatrixValue.Of(amount) : MatrixValue.Unknown(MatrixReason.Partial);
            }

            if (entry.Kind == FinancialPlanEntryKind.Fund)
            {
                return FundPlanned(entry);
            }

            if (entry.Kind == FinancialPlanEntryKind.BudgetCategory)
            {
                // #143 (ADR-0030): the amount of the plan itself — the override of the month, then the template; closed months keep
                // theirs. No amount — «without a planned amount» (never 0, never a limit of a monthly budget).
                if (!Closed && entry.UnavailableReason is not null)
                {
                    return MatrixValue.Unknown(MatrixReason.SourceUnavailable);
                }

                return row.Assignment switch
                {
                    { Limit: { } limit } => MatrixValue.Of(limit),
                    { Status: PlanAssignmentStatus.RateMissing } => MatrixValue.Unknown(MatrixReason.RateMissing),
                    // A deleted category limits nothing in the projection; the amount a closed month had stays readable.
                    _ when Closed && entry is { Amount: { } stored, CurrencyId: null } => MatrixValue.Of(stored),
                    // The same, but the stored amount is still in the budget currency (the migration found no rate, ADR-0030): the
                    // month has an amount that cannot be shown in the plan currency — «no rate», not «without a planned amount».
                    _ when Closed && entry is { Amount: not null, CurrencyId: not null } => MatrixValue.Unknown(MatrixReason.RateMissing),
                    _ => MatrixValue.Unknown(MatrixReason.NoPlannedAmount),
                };
            }

            if (entry.Kind is FinancialPlanEntryKind.DebtRepayment or FinancialPlanEntryKind.GoalSaving)
            {
                // #126/#127: the amount of the item itself (the template version of the month — closed months keep theirs), by Latest.
                return Budget(entry) is { PlannedConverted: { } converted } ? MatrixValue.Of(converted) : MatrixValue.Unknown(MatrixReason.RateMissing);
            }

            if (Closed)
            {
                return FromIntents(entry.Kind, entry.SourceId);
            }

            if (entry.UnavailableReason is not null)
            {
                return MatrixValue.Unknown(MatrixReason.SourceUnavailable);
            }

            var scheduled = Scheduled(entry).ToList();
            if (scheduled.Count > 0 && scheduled.All(i => i.ScopeMembership != PlanScopeMembership.InScope))
            {
                return MatrixValue.Unknown(MatrixReason.SourceUnavailable);
            }

            var inScope = scheduled.Where(i => i.ScopeMembership == PlanScopeMembership.InScope).ToList();
            return inScope.Any(i => !i.IsValued)
                ? MatrixValue.Unknown(MatrixReason.RateMissing)
                : MatrixValue.Of(inScope.Sum(i => i.Status == PlanItemStatus.Skipped ? 0m : i.Assigned.ConvertedAmount!.Value));
        }

        private IEnumerable<PlanScheduleItemResult> Scheduled(FinancialPlanEntryView entry)
        {
            var loan = entry.Kind == FinancialPlanEntryKind.Loan;
            return result.Scheduled.Items.Where(i =>
                i.SourceType == (loan ? PlanScheduleSourceType.LoanScheduleItem : PlanScheduleSourceType.PlannedOccurrence)
                && (loan ? i.LoanId?.Value : i.PlannedTransactionId?.Value) == entry.SourceId
                && InMonth(i.EffectiveDate));
        }

        private List<MatrixIntent> Intents(FinancialPlanEntryKind kind, Guid sourceId) =>
            inputs.Intents.Where(i => i.Month == month.Month && i.Kind == kind && i.SourceId == sourceId).ToList();

        /// <summary>A closed month (ADR-0024 §5 «Чтение»): marker — Known sum, Removed 0, NotApplicable; no marker — IntentUnknown.</summary>
        private MatrixValue FromIntents(FinancialPlanEntryKind kind, Guid sourceId)
        {
            var intents = Intents(kind, sourceId);
            var marker = intents.FirstOrDefault(i => i.Key == "*");
            if (marker is null)
            {
                return MatrixValue.Unknown(MatrixReason.IntentUnknown);
            }

            if (marker.State == "NotApplicable")
            {
                return MatrixValue.Unknown(MatrixReason.NoPlannedAmount);
            }

            var total = MatrixValue.Of(0m);
            foreach (var intent in intents.Where(i => i.Key != "*"))
            {
                total += intent.State switch
                {
                    "Known" => intent.Amount is { } amount ? MatrixValue.Of(amount) : MatrixValue.Unknown(MatrixReason.RateMissing),
                    "Unknown" => MatrixValue.Unknown(MatrixReason.Partial),
                    _ => MatrixValue.Of(0m),
                };
            }

            return total;
        }

        /// <summary>
        /// A legacy «Fund» link (ADR-0024 §5, ADR-0025 §1 `Fund`; #139 — a fund has no contribution schedule any more): the captured
        /// intents (Known; Removed 0; Unknown — the planned amount of the legacy execution record, else Partial «взнос до начала
        /// фиксации») plus the legacy records of keys without an intent; marker NotApplicable — no planned amount of its own. Without a
        /// marker — the legacy records of the month (none: a closed month IntentUnknown, an open one NoPlannedAmount); nothing new is
        /// planned (an unexecuted remainder is not either).
        /// </summary>
        private MatrixValue FundPlanned(FinancialPlanEntryView entry)
        {
            var fundId = entry.SourceId;
            var intents = Intents(FinancialPlanEntryKind.Fund, fundId);
            var marker = intents.FirstOrDefault(i => i.Key == "*");
            var records = inputs.FundRecords.Where(r => r.FundId == fundId && InMonth(r.OriginalDate)).ToList();
            if (marker?.State == "NotApplicable")
            {
                return MatrixValue.Unknown(MatrixReason.NoPlannedAmount);
            }

            static (Guid, DateOnly)? Occurrence(string key, DateOnly? date)
            {
                var parts = key.Split(':');
                return parts.Length == 3 && Guid.TryParse(parts[0], out var scheduleId) && date is { } d ? (scheduleId, d) : null;
            }

            MatrixValue RecordPlanned(MatrixFundRecord record) => record.PlannedAmount is null
                ? MatrixValue.Unknown(MatrixReason.NoPlannedAmount)
                : record.Planned is { } planned ? MatrixValue.Of(planned) : MatrixValue.Unknown(MatrixReason.RateMissing);

            var total = MatrixValue.Of(0m);
            var covered = new HashSet<(Guid, DateOnly)>();
            if (marker is not null)
            {
                foreach (var intent in intents.Where(i => i.Key != "*"))
                {
                    var occurrence = Occurrence(intent.Key, intent.Date);
                    if (occurrence is { } o)
                    {
                        covered.Add(o);
                    }

                    var record = occurrence is { } key ? records.FirstOrDefault(r => (r.ScheduleId, r.OriginalDate) == key) : null;
                    total += intent.State switch
                    {
                        "Known" => intent.Amount is { } amount ? MatrixValue.Of(amount) : MatrixValue.Unknown(MatrixReason.RateMissing),
                        "Unknown" when record is not null => RecordPlanned(record),
                        "Unknown" => Unknown(intent, marker),
                        _ => MatrixValue.Of(0m),
                    };
                }

                foreach (var record in records.Where(r => r.PlannedAmount is not null && !covered.Contains((r.ScheduleId, r.OriginalDate))))
                {
                    total += RecordPlanned(record);
                }

                return total;
            }

            if (!Closed && entry.UnavailableReason is not null)
            {
                // Review S3/S4 (R3): a closed / deleted fund without a capture of this open month — the intent is unknown (never a 0).
                return MatrixValue.Unknown(MatrixReason.SourceUnavailable);
            }

            var planned = records.Where(r => r.PlannedAmount is not null).ToList();
            if (planned.Count == 0)
            {
                return MatrixValue.Unknown(Closed ? MatrixReason.IntentUnknown : MatrixReason.NoPlannedAmount);
            }

            foreach (var record in planned)
            {
                total += RecordPlanned(record);
            }

            return total;
        }

        private MatrixValue Unknown(MatrixIntent intent, MatrixIntent marker)
        {
            var reason = intent.Date is { } date && date < intent.CapturedAsOf && intent.CapturedAsOf <= marker.CapturedAsOf
                ? "взнос до начала фиксации"
                : "сумма взноса не вычислена";
            AddReason($"{month.Month:yyyy-MM}: {reason}");
            return MatrixValue.Unknown(MatrixReason.Partial);
        }

        // ---- the item ----

        private MatrixItem Item(Row row, IReadOnlyList<Row> rows)
        {
            var entry = row.Entry;
            var details = new List<MatrixDetail>();
            var planned = Planned(row);
            if (planned.Amount is null && planned.Reason == MatrixReason.IntentUnknown)
            {
                AddReason($"«{entry.Name}» {month.Month:yyyy-MM}: плановое намерение не зафиксировано (месяц закрыт до #114 или фиксация не выполнялась)");
            }

            if (Closed && entry.Kind is not (FinancialPlanEntryKind.Everyday or FinancialPlanEntryKind.BudgetCategory))
            {
                foreach (var intent in Intents(entry.Kind, entry.SourceId).Where(i => i.Key != "*"))
                {
                    details.Add(new MatrixDetail("Intent", intent.Date, intent.State == "Known" ? intent.Amount : intent.State == "Removed" ? 0m : null, intent.State, null));
                }
            }

            MatrixValue actual;
            MatrixValue expected;
            decimal? effective;
            switch (entry.Kind)
            {
                case FinancialPlanEntryKind.PlannedTransaction:
                case FinancialPlanEntryKind.Loan:
                {
                    var loan = entry.Kind == FinancialPlanEntryKind.Loan;
                    foreach (var scheduled in Scheduled(entry).Where(i => i.ScopeMembership == PlanScopeMembership.InScope))
                    {
                        details.Add(new MatrixDetail("Scheduled", scheduled.EffectiveDate, scheduled.Assigned.ConvertedAmount, scheduled.Status.ToString(), null));
                    }

                    actual = Facts(row.Facts, details);
                    expected = MatrixValue.Of(0m);
                    if (!Closed)
                    {
                        foreach (var movement in result.Forecast.Movements.Where(m =>
                                     m.SourceType == (loan ? PlanScheduleSourceType.LoanScheduleItem : PlanScheduleSourceType.PlannedOccurrence)
                                     && (loan ? m.LoanId?.Value : m.PlannedTransactionId?.Value) == entry.SourceId
                                     && InMonth(m.ProjectionDate) && m.ScopeMembership == PlanScopeMembership.InScope))
                        {
                            details.Add(new MatrixDetail("Forecast", movement.ProjectionDate, movement.Amount.ConvertedAmount, movement.IsOverdue ? "Overdue" : null, null));
                            expected += movement.Amount.ConvertedAmount is { } value ? MatrixValue.Of(value) : MatrixValue.Unknown(MatrixReason.RateMissing);
                        }

                        // Review of PR #106: a payment without a rate is left out of the movements — what is still expected is unknown.
                        if (result.Scheduled.Items.Any(i =>
                                i.SourceType == (loan ? PlanScheduleSourceType.LoanScheduleItem : PlanScheduleSourceType.PlannedOccurrence)
                                && (loan ? i.LoanId?.Value : i.PlannedTransactionId?.Value) == entry.SourceId
                                && InMonth(i.ProjectionDate) && i.ScopeMembership == PlanScopeMembership.InScope
                                && !i.IsValued && i.Remaining.Amount > 0m))
                        {
                            expected = MatrixValue.Unknown(MatrixReason.RateMissing);
                        }
                    }

                    effective = row.Direction == Expense && row.IncludedIn is null ? planned.Amount : null;
                    break;
                }

                case FinancialPlanEntryKind.Fund:
                {
                    // #139: the actual — the contributions of the fund in the month (reserve movements netted, pre-journal legacy
                    // executions); nothing is expected any more (a fund has no contribution schedule).
                    actual = MatrixValue.Of(0m);
                    foreach (var fact in inputs.FundFacts.Where(f => f.FundId == entry.SourceId && f.Month == month.Month))
                    {
                        details.AddRange(fact.Lines.Select(l => new MatrixDetail("Execution", l.Date, l.Amount, null, null)));
                        actual += fact.Amount is { } value ? MatrixValue.Of(value) : MatrixValue.Unknown(MatrixReason.RateMissing);
                    }

                    expected = MatrixValue.Of(0m);
                    effective = actual.Amount;
                    break;
                }

                case FinancialPlanEntryKind.DebtRepayment:
                case FinancialPlanEntryKind.GoalSaving:
                {
                    // #126/#127: actual — the contributions of the month to the item's funds (journal); expected — what is still
                    // distributed to them (capacity-limited, never the unallocated rest); returns are a separate fact.
                    var budget = Budget(entry);
                    actual = budget?.ActualConverted is { } a
                        ? MatrixValue.Of(a)
                        : MatrixValue.Unknown(budget is null ? MatrixReason.Partial : MatrixReason.RateMissing);
                    if (budget is { ActualIncomplete: true } && Timeframe != PlanTimeframe.Future)
                    {
                        actual = MatrixValue.Unknown(MatrixReason.Partial);
                        AddReason($"{month.Month:yyyy-MM}: взносы до начала журнала резервов не восстанавливаются");
                    }

                    expected = Closed || budget is null
                        ? MatrixValue.Of(0m)
                        : budget.AllocatedConverted is { } allocated ? MatrixValue.Of(allocated) : MatrixValue.Unknown(MatrixReason.RateMissing);
                    effective = Closed ? actual.Amount : (Timeframe == PlanTimeframe.Future ? expected : actual + expected).Amount;
                    break;
                }

                default:
                {
                    if (row.Assignment is { } assignment)
                    {
                        details.Add(new MatrixDetail("Limit", null, assignment.Limit, assignment.Status.ToString(), null));
                        if (assignment.Planned is { } p)
                        {
                            details.Add(new MatrixDetail("Planned", null, p, null, null));
                        }

                        if (assignment.Estimate is { } e)
                        {
                            details.Add(new MatrixDetail("Estimate", null, e, null, null));
                        }
                    }

                    // The fact of a limit: the operations of its types not owned by a row outside it, plus those of the rows inside it.
                    actual = Facts(row.Facts.Concat(rows.Where(r => r.IncludedIn == row.Ref).SelectMany(r => r.Facts)), null);
                    // The forecast of a limit (#98, ADR-0025 §1): max(limit, fact + the still expected planned expenses of its types).
                    var stillPlanned = Closed ? 0m : row.Assignment?.Planned ?? 0m;
                    var floor = planned.Amount ?? 0m;
                    expected = row.Assignment?.Status == PlanAssignmentStatus.RateMissing && !Closed
                        ? MatrixValue.Unknown(MatrixReason.RateMissing)
                        : MatrixValue.Of(stillPlanned);
                    if (!Closed && actual.Amount is { } spent && expected.Amount is { } rest)
                    {
                        expected = MatrixValue.Of(Math.Max(floor, spent + rest) - spent);
                    }
                    else if (!Closed && Timeframe == PlanTimeframe.Future && expected.Amount is { } future)
                    {
                        expected = MatrixValue.Of(Math.Max(floor, future));
                    }

                    // #98/#115: the effective assignment of a limit — max(limit, Σ planned of the items inside it).
                    var inside = rows.Where(r => r.IncludedIn == row.Ref).Select(Planned).Aggregate(MatrixValue.Of(0m), (a, b) => a + b);
                    effective = planned.Amount is { } limit && inside.Amount is { } sum ? Math.Max(limit, sum) : null;
                    break;
                }
            }

            if (Timeframe == PlanTimeframe.Future)
            {
                actual = MatrixValue.Unknown(MatrixReason.FutureMonth);
            }

            var forecast = Closed
                ? actual
                : Timeframe == PlanTimeframe.Future
                    ? expected
                    : actual + expected;
            if (!Closed && row.Assignment is { Status: PlanAssignmentStatus.Conflict, Limit: not null, InForecast: false })
            {
                // Review S3/S4 (R4): a limit in a budget conflict is not in the forecast of the projection — its forecast is not
                // counted as known.
                forecast = MatrixValue.Unknown(MatrixReason.Conflict);
            }
            var amounts = MatrixAmounts.From(planned, actual, forecast);
            var (status, reason) = Status(row, planned);
            MatrixFundBudget? fundBudget = null;
            if (entry.Kind is FinancialPlanEntryKind.DebtRepayment or FinancialPlanEntryKind.GoalSaving && Budget(entry) is { } b)
            {
                if (b.Status == "RateMissing")
                {
                    (status, reason) = ("RateMissing", "Нет курса для части распределения");
                }

                fundBudget = new MatrixFundBudget(
                    b.CurrencyId.Value, b.Planned, b.Actual, b.Distributed, b.Unallocated, b.Status, b.Allocations,
                    entry.Kind == FinancialPlanEntryKind.DebtRepayment && Timeframe != PlanTimeframe.Future ? Repaid() : null,
                    b.Warnings);
            }

            return new MatrixItem(
                entry.Kind, entry.SourceId,
                entry.Kind == FinancialPlanEntryKind.DebtRepayment ? "Погашение долгов" : entry.Name ?? string.Empty,
                row.Direction, row.Group, amounts, effective, status, reason, details)
            {
                IncludedIn = row.IncludedIn,
                HasOverride = entry.HasOverride,
                Closed = Closed,
                FundBudget = fundBudget,
            };
        }

        /// <summary>#126/#127: the budget item of this month in the projection.</summary>
        private PlanFundBudgetResult? Budget(FinancialPlanEntryView entry) =>
            result.FundBudgets.FirstOrDefault(b => b.EntryId == entry.SourceId && b.Month == month.Month);

        /// <summary>#126: the actual returns of the debts in the month (their spendings, plan currency) — never added to the contributions.</summary>
        private decimal? Repaid()
        {
            var facts = result.Actual.Where(a => InMonth(a.OperationDate) && a.Kind == PlanDirection.Expense && result.DebtReturnOperationIds.Contains(a.OperationId)).ToList();
            return facts.Any(f => f.Amount.ConvertedAmount is null) ? null : facts.Sum(f => f.Amount.ConvertedAmount!.Value);
        }

        private static MatrixValue Facts(IEnumerable<PlanActualItem> facts, List<MatrixDetail>? details)
        {
            var total = MatrixValue.Of(0m);
            foreach (var fact in facts)
            {
                details?.Add(new MatrixDetail("Execution", fact.OperationDate, fact.Amount.ConvertedAmount, null, fact.OperationId.Value));
                total += fact.Amount.ConvertedAmount is { } value ? MatrixValue.Of(value) : MatrixValue.Unknown(MatrixReason.RateMissing);
            }

            return total;
        }

        private (string Status, string? Reason) Status(Row row, MatrixValue planned)
        {
            if (row.Entry.UnavailableReason is { } unavailable)
            {
                return ("Unavailable", unavailable);
            }

            if (row.Entry.Kind is FinancialPlanEntryKind.Everyday or FinancialPlanEntryKind.BudgetCategory && row.Assignment is { } a)
            {
                // #143: a category limit without an amount is no error of the month — the row says «без суммы», the template is set once.
                return a.Status switch
                {
                    PlanAssignmentStatus.Conflict => ("Conflict", a.Reason),
                    PlanAssignmentStatus.RateMissing => ("RateMissing", a.Reason ?? "Нет курса"),
                    _ => ("Ok", null),
                };
            }

            return planned.Reason switch
            {
                MatrixReason.RateMissing => ("RateMissing", "Нет курса"),
                MatrixReason.SourceUnavailable => ("OutsideScope", "Источник вне области плана"),
                _ => ("Ok", null),
            };
        }

        // ---- «Вне плана» ----

        private MatrixOffPlanLine OffPlanLine(
            List<(PlanActualItem Fact, string? Label)> facts, IReadOnlyList<Row> rows, IReadOnlyList<Row> caps, PlanDirection direction)
        {
            var details = new List<MatrixDetail>();
            var actual = MatrixValue.Of(0m);
            foreach (var (fact, label) in facts)
            {
                details.Add(new MatrixDetail("Execution", fact.OperationDate, fact.Amount.ConvertedAmount, null, fact.OperationId.Value) { Label = label });
                actual += fact.Amount.ConvertedAmount is { } value ? MatrixValue.Of(value) : MatrixValue.Unknown(MatrixReason.RateMissing);
            }

            var expected = MatrixValue.Of(0m);
            if (!Closed)
            {
                // Review S3/S4 (C3): only the limits that own the movements of their types (the same choice as for the facts) —
                // a link in Conflict / RateMissing has no limit and owns nothing, its types stay here.
                var capTypes = caps.SelectMany(r => r.Types).ToHashSet();
                // A payment owned by a row of the month or by a limit of its type is not «Вне плана».
                bool OwnedByPlan(PlanScheduleSourceType source, PlannedTransactionId? planId, LoanId? loan, OperationTypeId? operationType)
                {
                    var owned = rows.Any(r =>
                        (r.Entry.Kind == FinancialPlanEntryKind.PlannedTransaction && planId?.Value == r.Entry.SourceId)
                        || (r.Entry.Kind == FinancialPlanEntryKind.Loan && loan?.Value == r.Entry.SourceId));
                    var type = source == PlanScheduleSourceType.LoanScheduleItem && loan is { } loanId
                        ? result.LoanExpenseTypes.TryGetValue(loanId, out var loanType) ? loanType : (OperationTypeId?)null
                        : operationType;
                    return owned || (direction == PlanDirection.Expense && type is { } t && capTypes.Contains(t));
                }

                foreach (var movement in result.Forecast.Movements.Where(m =>
                             m.Direction == direction && InMonth(m.ProjectionDate) && m.ScopeMembership == PlanScopeMembership.InScope
                             && m.SourceType is PlanScheduleSourceType.PlannedOccurrence or PlanScheduleSourceType.LoanScheduleItem))
                {
                    if (OwnedByPlan(movement.SourceType, movement.PlannedTransactionId, movement.LoanId, movement.OperationTypeId))
                    {
                        continue;
                    }

                    details.Add(new MatrixDetail("Forecast", movement.ProjectionDate, movement.Amount.ConvertedAmount, movement.IsOverdue ? "Overdue" : null, null));
                    expected += movement.Amount.ConvertedAmount is { } value ? MatrixValue.Of(value) : MatrixValue.Unknown(MatrixReason.RateMissing);
                }

                // Codex review of PR #119 (as the planned rows, review of PR #106): an off-plan payment without a rate is left out of
                // the forecast movements — what is still expected «Вне плана» is unknown, never a known 0.
                if (result.Scheduled.Items.Any(i =>
                        i.Direction == direction && InMonth(i.ProjectionDate) && i.ScopeMembership == PlanScopeMembership.InScope
                        && i.SourceType is PlanScheduleSourceType.PlannedOccurrence or PlanScheduleSourceType.LoanScheduleItem
                        && !i.IsValued && i.Remaining.Amount > 0m
                        && !OwnedByPlan(i.SourceType, i.PlannedTransactionId, i.LoanId, i.OperationTypeId)))
                {
                    expected = MatrixValue.Unknown(MatrixReason.RateMissing);
                }

                if (direction == PlanDirection.Expense && projected is not null)
                {
                    // Review S3/S4 (R4): the budget estimates in the forecast of the projection of the categories the plan does not
                    // limit in the month — exactly, per category (the projection rows «по бюджетам»). #143: a category the plan limits
                    // with its own amount carries its own estimate (the budget's is not in the forecast); a limit without an amount
                    // replaces nothing.
                    var linked = rows.Where(r => r.Entry is { Kind: FinancialPlanEntryKind.BudgetCategory, Amount: not null }).Select(r => r.Entry.SourceId).ToHashSet();
                    foreach (var budget in projected.Rows.Where(r => r.GroupKind == PlanRowGroupKind.Budget && r.ExpenseCategoryId is { } c
                                                                     && !linked.Contains(c.Value) && r.Forecast != 0m))
                    {
                        details.Add(new MatrixDetail("Estimate", null, budget.Forecast, null, null));
                        expected += MatrixValue.Of(budget.Forecast);
                    }

                    // An estimate of an unlinked category left out of the projection without a rate — what is expected is unknown.
                    var label = month.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
                    var budgetsOfMonth = result.Budgets.FirstOrDefault(b => b.Month == label)?.Budgets.Select(b => b.BudgetId).ToHashSet() ?? [];
                    if (result.Exclusions.Any(e => e.Item.SourceType == PlanExclusionSource.BudgetEstimate
                                                   && e.Item.BudgetId is { } budgetId && budgetsOfMonth.Contains(budgetId)
                                                   && e.Item.ExpenseCategoryId is { } category && !linked.Contains(category.Value)))
                    {
                        expected = MatrixValue.Unknown(MatrixReason.RateMissing);
                    }
                }
            }

            if (Timeframe == PlanTimeframe.Future)
            {
                actual = MatrixValue.Unknown(MatrixReason.FutureMonth);
            }

            var forecast = Closed ? actual : Timeframe == PlanTimeframe.Future ? expected : actual + expected;
            return new MatrixOffPlanLine(MatrixAmounts.From(MatrixValue.Of(0m), actual, forecast), details);
        }

        // ---- the month ----

        private MatrixMonth Assemble(List<MatrixItem> items, MatrixOffPlan offPlan, IReadOnlyList<Row> rows)
        {
            var topLevel = items.Where(i => i.IncludedIn is null && !i.Excluded).ToList();
            var names = new List<string> { MatrixGroup.Income, MatrixGroup.Payments, MatrixGroup.Everyday, MatrixGroup.Goals };
            if (topLevel.Any(i => i.Group == MatrixGroup.Unknown))
            {
                // R6 (review S3/S4): the rows of an unknown direction are a group of their own (planned, fact, the reason).
                names.Add(MatrixGroup.Unknown);
            }

            var groups = names
                .Select(g => new MatrixGroupAmounts(g, Sum(topLevel.Where(i => i.Group == g).Select(i => i.Amounts)), SumEffective(topLevel.Where(i => i.Group == g))))
                .ToList();
            MatrixAmounts G(string name) => groups.Single(g => g.Group == name).Amounts;

            // A row of an unknown direction (#98): its planned is neither income nor expense, its fact counts by the kind of the
            // operation. Review S3/S4 (C2): with a fact or a plan of its own it makes the planned-based values of the income and the
            // expense of the month unknown (Partial «направление неизвестно») — never a false overrun against a plan of 0.
            var unknownRows = rows.Where(r => r.Group == MatrixGroup.Unknown).ToList();
            var unknownMatters = items.Where(i => i.Group == MatrixGroup.Unknown && !i.Excluded).Any(i =>
                (i.Amounts.Actual is { } a ? a != 0m : i.Amounts.Unavailable.Actual != MatrixReason.FutureMonth)
                || (i.Amounts.Forecast is { } f ? f != 0m : true)
                || (i.Amounts.Planned is { } p ? p != 0m : i.Amounts.Unavailable.Planned != MatrixReason.SourceUnavailable));
            MatrixAmounts UnknownFacts(PlanDirection kind)
            {
                var actual = Timeframe == PlanTimeframe.Future
                    ? MatrixValue.Unknown(MatrixReason.FutureMonth)
                    : Facts(unknownRows.SelectMany(r => r.Facts).Where(f => f.Kind == kind), null);
                return MatrixAmounts.From(
                    unknownMatters ? MatrixValue.Unknown(MatrixReason.Partial) : MatrixValue.Of(0m),
                    actual,
                    Closed ? actual : Timeframe == PlanTimeframe.Future ? MatrixValue.Of(0m) : actual);
            }

            var income = Sum([G(MatrixGroup.Income), offPlan.Income.Amounts, UnknownFacts(PlanDirection.Income)]);
            var expense = Sum([G(MatrixGroup.Payments), G(MatrixGroup.Everyday), offPlan.Expense.Amounts, UnknownFacts(PlanDirection.Expense)]);
            var reserve = G(MatrixGroup.Goals);
            var effectiveAssigned = SumEffective(topLevel.Where(i => i.Group is MatrixGroup.Payments or MatrixGroup.Everyday or MatrixGroup.Goals));
            decimal? unallocated = income.Planned is { } plannedIncome && effectiveAssigned is { } assigned ? plannedIncome - assigned : null;

            var balances = projected?.Totals.Balances;
            // #142: only the real gaps make a month incomplete. A regular limit of the model (no reserve history of a past month,
            // the unknown reserve at the start of the current one) is told at the value it leaves empty (ClosingFreeCoverage).
            var reasons = new List<PlanCoverageReason>();
            void Add(PlanCoverageReason reason)
            {
                var index = reasons.FindIndex(r => r.Text == reason.Text);
                if (index < 0)
                {
                    reasons.Add(reason);
                }
                else
                {
                    reasons[index] = reasons[index].WithExclusions(reason.ExclusionIds);
                }
            }

            foreach (var coverage in projected?.Totals.Coverage ?? [])
            {
                if (coverage.Metric is PlanMetric.Reconciliation or PlanMetric.ActualHistorical or PlanMetric.Schedule)
                {
                    continue;
                }

                foreach (var detail in coverage.Details.Where(d => d.Kind != PlanReasonKind.Limitation))
                {
                    Add(detail);
                }
            }

            foreach (var item in items.Where(i => i.Status is "RateMissing" or "Unavailable" || i.Group == MatrixGroup.Unknown))
            {
                if (item.Status is "RateMissing" or "Unavailable" && item.Reason is not null)
                {
                    Add(new PlanCoverageReason(PlanReasonCodes.ItemUnavailable, $"«{item.Name}»: {item.Reason}", PlanReasonKind.Problem)
                    {
                        EntryId = item.SourceId,
                    });
                }

                if (item.Group == MatrixGroup.Unknown)
                {
                    Add(new PlanCoverageReason(PlanReasonCodes.DirectionUnknown, $"«{item.Name}»: направление неизвестно", PlanReasonKind.Problem)
                    {
                        EntryId = item.SourceId,
                    });
                }
            }

            foreach (var reason in _reasons)
            {
                Add(reason);
            }

            // Reconciliation with the full fact of the projection (#115).
            var factIncome = projected?.Totals.Actual.Income ?? 0m;
            var factExpense = projected?.Totals.Actual.Expense ?? 0m;
            var reconciliationReasons = new List<string>();
            if (Timeframe != PlanTimeframe.Future)
            {
                if (income.Actual != factIncome)
                {
                    reconciliationReasons.Add(income.Actual is null ? "Факт доходов по строкам неполон (нет курса)" : "Факт доходов по строкам не сходится с фактом проекции");
                }

                if (expense.Actual != factExpense)
                {
                    reconciliationReasons.Add(expense.Actual is null ? "Факт расходов по строкам неполон (нет курса)" : "Факт расходов по строкам не сходится с фактом проекции");
                }
            }

            foreach (var reason in reconciliationReasons)
            {
                Add(new PlanCoverageReason(PlanReasonCodes.RowsNotReconciled, reason, PlanReasonKind.Problem));
            }

            // #139: the contributions of the month of the funds outside the plan of the month — not linked («Fund»), not the goal of a
            // «Накопление на цель», not a debt line of a month with «Погашение долгов».
            var inPlan = month.Entries.Where(e => e.Kind is FinancialPlanEntryKind.Fund or FinancialPlanEntryKind.GoalSaving).Select(e => e.SourceId).ToHashSet();
            var debtItem = month.Entries.Any(e => e.Kind == FinancialPlanEntryKind.DebtRepayment);
            var outside = inputs.FundFacts
                .Where(f => f.Month == month.Month && !inPlan.Contains(f.FundId) && !(debtItem && f.IsDebt) && f.Amount is not 0m)
                .ToList();
            var outsideAmount = outside.Aggregate(MatrixValue.Of(0m), (sum, f) => sum + (f.Amount is { } v ? MatrixValue.Of(v) : MatrixValue.Unknown(MatrixReason.RateMissing)));
            var reconciliation = new MatrixReconciliation(
                income.Actual, expense.Actual,
                reconciliationReasons.Count > 0 ? PlanCoverageStatus.Partial : PlanCoverageStatus.Complete, reconciliationReasons,
                new MatrixReserveOutsidePlan(
                    outsideAmount.Amount, outside.SelectMany(f => f.Lines).OrderBy(l => l.Date).Select(l => new MatrixDetail("Execution", l.Date, l.Amount, null, null)).ToList()));

            var minFree = balances?.MinFree ?? new PlanDatedAmount(null, null);
            decimal? deficit = Closed || minFree.Amount is not { } lowest ? null : Math.Max(0m, -lowest);
            return new MatrixMonth(
                month.Month,
                Timeframe,
                Closed,
                Timeframe switch { PlanTimeframe.Past => _end, PlanTimeframe.Current => _asOf, _ => null },
                new MatrixBalance(balances?.CashStart, balances?.ReservedStart, balances?.FreeStart),
                new MatrixBalance(balances?.CashEnd, balances?.ReservedEnd, balances?.FreeEnd),
                income,
                expense,
                reserve,
                groups,
                offPlan,
                effectiveAssigned,
                unallocated,
                factIncome,
                factExpense,
                reconciliation,
                balances?.MinCash ?? new PlanDatedAmount(null, null),
                minFree,
                balances?.FirstNegativeCashDate,
                balances?.FirstNegativeFreeDate,
                deficit,
                Closed ? 0m : projected?.Totals.Forecast.PlannedReserveShortfall ?? 0m,
                reasons.Count > 0 ? PlanCoverageStatus.Partial : PlanCoverageStatus.Complete,
                reasons.Select(r => r.Text).ToList(),
                items)
            {
                PlanFactIncomplete = reconciliationReasons.Count > 0 || _reasons.Count > 0 || unknownMatters,
                CoverageDetails = reasons,
                ClosingFreeCoverage = projected?.Totals.Coverage.FirstOrDefault(c => c.Metric == PlanMetric.FreeBalance) is { } free
                    ? new MatrixValueCoverage(free.Status, free.Details)
                    : MatrixValueCoverage.Complete,
            };
        }

        private void AddReason(string reason)
        {
            if (!_reasons.Contains(reason))
            {
                _reasons.Add(reason);
            }
        }
    }

    /// <summary>
    /// The amounts of a group of items, of a month or of the period (ADR-0025 §1, review S3/S4 C1): actual and forecast — of every
    /// item; planned, remaining, deviation and forecast deviation — over the comparable items only (planned known or unknown, not
    /// «without a plan», <see cref="MatrixReason.WithoutPlan"/>); the actual and forecast of the items without a plan are
    /// <see cref="MatrixAmounts.WithoutPlan"/>. No comparable item but items without a plan — the planned-based values are null with
    /// the reason of the first of them (not a false 0). An unknown value of an item makes the value of the sum unknown (Partial;
    /// FutureMonth and RateMissing keep their reason).
    /// </summary>
    internal static MatrixAmounts Sum(IEnumerable<MatrixAmounts> source)
    {
        var planned = MatrixValue.Of(0m);
        var actual = MatrixValue.Of(0m);
        var remaining = MatrixValue.Of(0m);
        var deviation = MatrixValue.Of(0m);
        var forecast = MatrixValue.Of(0m);
        var forecastDeviation = MatrixValue.Of(0m);
        var withoutActual = MatrixValue.Of(0m);
        var withoutForecast = MatrixValue.Of(0m);
        var comparable = false;
        string? withoutPlanReason = null;
        foreach (var a in source)
        {
            actual += a.ActualValue;
            forecast += a.ForecastValue;
            if (MatrixReason.WithoutPlan(a))
            {
                withoutPlanReason ??= a.Unavailable.Planned;
                withoutActual += a.ActualValue;
                withoutForecast += a.ForecastValue;
                continue;
            }

            // An unavailable source with a fact or a forecast: its planned is unknown — Partial, not «a plan of 0».
            static MatrixValue Known(MatrixValue value) =>
                value.Amount is null && value.Reason == MatrixReason.SourceUnavailable ? MatrixValue.Unknown(MatrixReason.Partial) : value;
            comparable = true;
            planned += Known(a.PlannedValue);
            remaining += Known(a.RemainingValue);
            deviation += Known(a.DeviationValue);
            forecastDeviation += Known(a.ForecastDeviationValue);
            if (a.WithoutPlan is { } without)
            {
                withoutActual += without.Actual;
                withoutForecast += without.Forecast;
            }
        }

        // An unknown part of a sum is Partial; by time or by a missing rate it keeps its own reason.
        static MatrixValue Agg(MatrixValue value) =>
            value.Amount is null && value.Reason is not (MatrixReason.FutureMonth or MatrixReason.RateMissing)
                ? MatrixValue.Unknown(MatrixReason.Partial)
                : value;

        // A future month: fact, remaining and deviation are not applicable by time, not partial.
        static MatrixValue Time(MatrixValue value, MatrixValue actual) =>
            value.Amount is null && actual.Reason == MatrixReason.FutureMonth ? MatrixValue.Unknown(MatrixReason.FutureMonth) : value;

        planned = Agg(planned);
        remaining = Agg(Time(remaining, actual));
        deviation = Agg(Time(deviation, actual));
        forecastDeviation = Agg(forecastDeviation);
        if (!comparable && withoutPlanReason is not null)
        {
            // Only rows without a plan: no planned amount to deviate from, by design — not a false 0.
            planned = forecastDeviation = MatrixValue.Unknown(withoutPlanReason);
            remaining = deviation = Time(MatrixValue.Unknown(withoutPlanReason), actual);
        }

        return MatrixAmounts.Build(planned, Agg(actual), remaining, deviation, Agg(forecast), forecastDeviation) with
        {
            WithoutPlan = new MatrixWithoutPlan(Agg(withoutActual), Agg(withoutForecast)),
        };
    }

    /// <summary>An empty group of a future month: no fact by time.</summary>
    private static readonly MatrixAmounts FutureZero = MatrixAmounts.From(
        MatrixValue.Of(0m), MatrixValue.Unknown(MatrixReason.FutureMonth), MatrixValue.Of(0m));

    private static decimal? SumEffective(IEnumerable<MatrixItem> items)
    {
        decimal total = 0m;
        foreach (var item in items)
        {
            if (item.EffectiveAssigned is { } value)
            {
                total += value;
            }
            else if (item.Direction is "Limit" or "Reserve" or Expense && !MatrixReason.WithoutPlan(item.Amounts))
            {
                return null;
            }
        }

        return total;
    }

    // ---- period ----

    private static MatrixTotals Totals(IReadOnlyList<MatrixMonth> months, DateOnly asOf)
    {
        decimal? Total(Func<MatrixMonth, decimal?> pick)
        {
            decimal total = 0m;
            foreach (var month in months)
            {
                if (pick(month) is not { } value)
                {
                    return null;
                }

                total += value;
            }

            return total;
        }

        // Planned, forecast and the forecast deviation of every month; the fact up to asOf; remaining and deviation do not apply.
        MatrixAmounts Period(Func<MatrixMonth, MatrixAmounts> pick)
        {
            var all = Sum(months.Select(pick));
            var past = months.Where(m => m.Timeframe != PlanTimeframe.Future).ToList();
            var actual = past.Count == 0 ? MatrixAmounts.Zero : Sum(past.Select(pick));
            return MatrixAmounts.Build(
                all.PlannedValue, actual.ActualValue, MatrixValue.Unknown(MatrixReason.Period), MatrixValue.Unknown(MatrixReason.Period),
                all.ForecastValue, all.ForecastDeviationValue) with
            {
                WithoutPlan = new MatrixWithoutPlan((actual.WithoutPlan ?? MatrixWithoutPlan.Zero).Actual, (all.WithoutPlan ?? MatrixWithoutPlan.Zero).Forecast),
            };
        }

        var closed = months.Where(m => m.Timeframe == PlanTimeframe.Past).ToList();
        MatrixClosedMonths closedMonths;
        if (closed.Count == 0)
        {
            closedMonths = new MatrixClosedMonths(
                0, null, null, null, "NotApplicable", [],
                new MatrixClosedMonthsUnavailable(MatrixReason.NoClosedMonths, MatrixReason.NoClosedMonths, MatrixReason.NoClosedMonths));
        }
        else
        {
            // Review S3/S4 (C1, C2): a closed month is incomplete when its plan or fact is (not by the coverage of the balances), or
            // a deviation is unknown other than «without a plan by design»; a metric without a plan in every closed month is null
            // with that reason, not 0.
            static bool ByDesign(MatrixAmounts a) => a.Deviation is null && MatrixReason.WithoutPlan(a);
            var incomplete = closed
                .Where(m => m.PlanFactIncomplete || new[] { m.Income, m.Expense, m.Reserve }.Any(a => a.Deviation is null && !ByDesign(a)))
                .Select(m => m.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture)).ToList();
            if (incomplete.Count > 0)
            {
                closedMonths = new MatrixClosedMonths(
                    closed.Count, null, null, null, "Partial", incomplete.Select(m => $"Неполный закрытый месяц {m}").ToList(),
                    new MatrixClosedMonthsUnavailable(MatrixReason.Partial, MatrixReason.Partial, MatrixReason.Partial));
            }
            else
            {
                (decimal? Value, string? Reason) Metric(Func<MatrixMonth, MatrixAmounts> pick)
                {
                    var applicable = closed.Where(m => !ByDesign(pick(m))).ToList();
                    return applicable.Count == 0
                        ? (null, pick(closed[0]).Unavailable.Planned)
                        : (applicable.Sum(m => pick(m).Deviation!.Value), null);
                }

                var income = Metric(m => m.Income);
                var expense = Metric(m => m.Expense);
                var reserve = Metric(m => m.Reserve);
                closedMonths = new MatrixClosedMonths(
                    closed.Count, income.Value, expense.Value, reserve.Value, "Complete", [],
                    new MatrixClosedMonthsUnavailable(income.Reason, expense.Reason, reserve.Reason));
            }
        }

        var current = months.FirstOrDefault(m => m.Timeframe == PlanTimeframe.Current);
        var open = months.Where(m => m.MinFree.Amount is not null).ToList();
        var lowest = open.Count == 0 ? null : open.MinBy(m => m.MinFree.Amount!.Value);
        var deficits = months.Where(m => m.Deficit is not null).ToList();
        // The group Unknown (R6) — only when a month has rows of an unknown direction; a month without it adds nothing.
        var names = new List<string> { MatrixGroup.Income, MatrixGroup.Payments, MatrixGroup.Everyday, MatrixGroup.Goals };
        if (months.Any(m => m.Groups.Any(g => g.Group == MatrixGroup.Unknown)))
        {
            names.Add(MatrixGroup.Unknown);
        }

        MatrixGroupAmounts? GroupOf(MatrixMonth month, string name) => month.Groups.FirstOrDefault(x => x.Group == name);
        var groups = names
            .Select(g => new MatrixGroupAmounts(
                g,
                Period(m => GroupOf(m, g)?.Amounts ?? (m.Timeframe == PlanTimeframe.Future ? FutureZero : MatrixAmounts.Zero)),
                Total(m => GroupOf(m, g) is { } x ? x.EffectiveAssigned : 0m)))
            .ToList();
        return new MatrixTotals(
            Period(m => m.Income),
            Period(m => m.Expense),
            Period(m => m.Reserve),
            groups,
            Total(m => m.EffectiveAssigned),
            Total(m => m.Unallocated),
            months.Sum(m => m.FactIncome),
            months.Sum(m => m.FactExpense),
            closedMonths,
            current is null ? null : new MatrixCurrentMonth(current.Month, asOf),
            months.Count > 0 ? months[0].Opening : new MatrixBalance(null, null, null),
            months.Count > 0 ? months[^1].Closing : new MatrixBalance(null, null, null),
            lowest?.MinFree ?? new PlanDatedAmount(null, null),
            months.Select(m => m.FirstNegativeCashDate).FirstOrDefault(d => d is not null),
            months.Select(m => m.FirstNegativeFreeDate).FirstOrDefault(d => d is not null),
            deficits.Count == 0 ? null : deficits.Max(m => m.Deficit),
            months.Sum(m => m.ReserveShortfall));
    }

    // ---- editor rows (#116) ----

    private static IReadOnlyList<MatrixRow> Rows(FinancialPlanDefinitionView plan, IReadOnlyList<MatrixMonth> months, FinancialPlanResult result)
    {
        // #143: whether a category is necessary is the category's own — known with or without a monthly budget.
        var necessaryCategories = (result.AppliedPlans.FirstOrDefault(p => p.PlanId == plan.Id)?.Items ?? [])
            .Where(a => a.Kind == PlanAssignmentKind.BudgetCategory && a.IsNecessary).Select(a => a.SourceId).ToHashSet();
        var rows = new List<MatrixRow>();
        foreach (var (kind, sourceId) in plan.Months.OrderBy(m => m.Month).SelectMany(m => m.Entries).Select(e => (e.Kind, e.SourceId)).Distinct())
        {
            var entries = plan.Months.SelectMany(m => m.Entries).Where(e => e.Kind == kind && e.SourceId == sourceId).ToList();
            var cells = months.Select(m => m.Items.FirstOrDefault(i => i.Kind == kind && i.SourceId == sourceId && !i.Excluded)).Where(i => i is not null).Select(i => i!).ToList();
            var last = cells.Count > 0 ? cells[^1] : null;
            var name = entries.Select(e => e.Name).LastOrDefault(n => !string.IsNullOrEmpty(n)) ?? last?.Name ?? string.Empty;
            var direction = last?.Direction ?? "Unknown";
            var group = last?.Group ?? MatrixGroup.Unknown;
            var unavailable = entries.Select(e => e.UnavailableReason).LastOrDefault(r => r is not null);
            var openCells = cells.Where(c => !c.Closed).ToList();
            // Review S5 (C1): an override of a month (its own amount) is not the schedule of the source — the template reads the
            // open months that follow the template; without them, the open months, then every month.
            var followTemplate = openCells.Where(c => !c.HasOverride).ToList();
            var templateCells = followTemplate.Count > 0 ? followTemplate : openCells.Count > 0 ? openCells : cells;

            MatrixRowTemplate template;
            if (templateCells.Any(c => c.Amounts.Unavailable.Planned == MatrixReason.NoPlannedAmount))
            {
                template = new MatrixRowTemplate("NoAmount", null);
            }
            else if (templateCells.Count > 0 && templateCells.All(c => c.Amounts.Planned is not null))
            {
                var amounts = templateCells.Select(c => c.Amounts.Planned!.Value).Distinct().ToList();
                template = amounts.Count == 1 ? new MatrixRowTemplate("Amount", amounts[0]) : new MatrixRowTemplate("BySchedule", null);
            }
            else
            {
                template = new MatrixRowTemplate("Unknown", null);
            }

            // #126/#127: a budget item edits its own amount in its own currency (not the plan-currency planned of the cells).
            CurrencyId? budgetCurrency = null;
            if (kind is FinancialPlanEntryKind.DebtRepayment or FinancialPlanEntryKind.GoalSaving)
            {
                var closedMonths = months.Where(m => m.Closed).Select(m => m.Month).ToHashSet();
                var open = plan.Months.Where(m => !closedMonths.Contains(m.Month))
                    .SelectMany(m => m.Entries.Where(e => e.Kind == kind && e.SourceId == sourceId)).ToList();
                var templateEntries = open.Where(e => !e.HasOverride).ToList();
                var source = templateEntries.Count > 0 ? templateEntries : open.Count > 0 ? open : entries;
                var amounts = source.Select(e => e.Amount).Distinct().ToList();
                template = amounts is [{ } single] ? new MatrixRowTemplate("Amount", single) : new MatrixRowTemplate("Unknown", null);
                budgetCurrency = source.Select(e => e.CurrencyId).LastOrDefault(c => c is not null) is { } c ? new CurrencyId(c) : plan.CurrencyId;
            }

            // #143 (ADR-0030): the template of a category limit is the plan's own amount — «NoAmount» while it was never set (a
            // link made before #143), whatever the months hold: their overrides are not multiplied into a template.
            if (kind == FinancialPlanEntryKind.BudgetCategory
                && plan.Template.FirstOrDefault(e => e.Kind == kind && e.SourceId == sourceId) is { } templateEntry)
            {
                template = templateEntry.Amount is { } amount ? new MatrixRowTemplate("Amount", amount) : new MatrixRowTemplate("NoAmount", null);
            }

            MatrixEditAction templateAction;
            MatrixEditAction monthAction;
            if (unavailable is not null)
            {
                templateAction = monthAction = new MatrixEditAction("None", unavailable);
            }
            else if (openCells.Count == 0)
            {
                templateAction = monthAction = new MatrixEditAction("None", "Месяцы плана закрыты");
            }
            else
            {
                var openMonths = months.Where(m => !m.Closed && m.Items.Any(i => i.Kind == kind && i.SourceId == sourceId && !i.Excluded))
                    .Select(m => m.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture)).ToHashSet();
                var sourceCurrency = SourceCurrency(kind, sourceId, openMonths, result);
                switch (kind)
                {
                    case FinancialPlanEntryKind.PlannedTransaction when sourceCurrency.Foreign is { } foreign:
                        // Review S5 (C3): the amount of the source is in its own currency — a number in the plan currency is not taken.
                        templateAction = monthAction = new MatrixEditAction("OpenSource", ForeignCurrencyReason, foreign);
                        break;
                    case FinancialPlanEntryKind.Everyday:
                        templateAction = monthAction = new MatrixEditAction("EditEverydayAmount");
                        break;
                    case FinancialPlanEntryKind.DebtRepayment or FinancialPlanEntryKind.GoalSaving:
                        templateAction = monthAction = new MatrixEditAction("EditItemAmount", null, budgetCurrency);
                        break;
                    case FinancialPlanEntryKind.PlannedTransaction:
                        templateAction = new MatrixEditAction("EditAmountFrom", null, sourceCurrency.Own);
                        monthAction = openCells.All(c => c.Details.Count(d => d.Type == "Scheduled") <= 1)
                            ? new MatrixEditAction("EditOccurrenceAmount", null, sourceCurrency.Own)
                            : new MatrixEditAction("OpenSource");
                        break;
                    case FinancialPlanEntryKind.BudgetCategory:
                        // #143: the amount of the plan (template or one month), in the plan currency — never a limit of a budget.
                        templateAction = monthAction = new MatrixEditAction("EditLimitAmount", null, plan.CurrencyId);
                        break;
                    case FinancialPlanEntryKind.Fund when template.State == "NoAmount":
                        templateAction = monthAction = new MatrixEditAction("None", "Без плановой суммы");
                        break;
                    default:
                        templateAction = monthAction = new MatrixEditAction("OpenSource");
                        break;
                }
            }

            rows.Add(new MatrixRow(
                kind, sourceId, name, group, direction,
                kind == FinancialPlanEntryKind.Loan || (kind == FinancialPlanEntryKind.BudgetCategory && necessaryCategories.Contains(sourceId)),
                SecondaryLabel(kind, sourceId, plan, result), unavailable, template, new MatrixRowEditActions(templateAction, monthAction)));
        }

        return rows;
    }

    /// <summary>The reason of an amount of a linked source in another currency (review S5, C3); the UI names the currency by its code.</summary>
    public const string ForeignCurrencyReason = "Сумма источника в другой валюте — изменить в источнике";

    /// <summary>
    /// The currency of the source's own amount (review S5, C3): a planned transaction — of its occurrences in the period.
    /// <c>Foreign</c> — a currency other than the plan's (the
    /// first one met); <c>Own</c> — the plan currency when every known source amount is in it; both null when unknown.
    /// </summary>
    private static (CurrencyId? Own, CurrencyId? Foreign) SourceCurrency(
        FinancialPlanEntryKind kind, Guid sourceId, IReadOnlySet<string> openMonths, FinancialPlanResult result)
    {
        var currencies = kind switch
        {
            FinancialPlanEntryKind.PlannedTransaction => result.Scheduled.Items
                .Where(i => i.SourceType == PlanScheduleSourceType.PlannedOccurrence && i.PlannedTransactionId?.Value == sourceId)
                .Select(i => i.CurrencyId).Distinct().ToList(),
            _ => [],
        };
        if (currencies.Count == 0)
        {
            return (null, null);
        }

        var foreign = currencies.Where(c => c != result.CurrencyId).Select(c => (CurrencyId?)c).FirstOrDefault();
        return foreign is null ? (result.CurrencyId, null) : (null, foreign);
    }

    /// <summary>
    /// The second line of a row (#116 §1, ADR-0025 §1): a fund linked to a loan is a repayment, not a saving — «Погашение кредита «…»».
    /// The name of the loan comes from its schedule or from the plan; unknown — without the name.
    /// </summary>
    private static string? SecondaryLabel(FinancialPlanEntryKind kind, Guid sourceId, FinancialPlanDefinitionView plan, FinancialPlanResult result)
    {
        if (kind != FinancialPlanEntryKind.Fund
            || result.Reserves.Funds.FirstOrDefault(f => f.FundId.Value == sourceId)?.LinkedLoanId is not { } loanId)
        {
            return null;
        }

        var name = result.Scheduled.Items.Where(i => i.LoanId == loanId).Select(i => i.LoanName).FirstOrDefault(n => !string.IsNullOrEmpty(n))
                   ?? plan.Months.SelectMany(m => m.Entries)
                       .Where(e => e.Kind == FinancialPlanEntryKind.Loan && e.SourceId == loanId.Value)
                       .Select(e => e.Name).FirstOrDefault(n => !string.IsNullOrEmpty(n));
        return name is null ? "Погашение кредита" : $"Погашение кредита «{name}»";
    }

    private static IReadOnlyList<MatrixApplicability> Applicability(FinancialPlanDefinitionView plan, IReadOnlyList<FinancialPlanDefinitionView> openPlans) =>
        plan.Months.OrderBy(m => m.Month).Select(m =>
        {
            if (plan.Status == "Archived")
            {
                return new MatrixApplicability(m.Month, "Archived", []);
            }

            var others = openPlans.Where(p => p.Id != plan.Id && p.Scope == plan.Scope && p.From <= m.Month && p.To >= m.Month)
                .Select(p => new MatrixPlanRef(p.Id, p.Name)).ToList();
            return new MatrixApplicability(m.Month, others.Count > 0 ? "Conflict" : "Applied", others);
        }).ToList();

    private static MatrixMainPage MainPage(FinancialPlanDefinitionView plan, DateOnly asOf, IReadOnlyList<MatrixMonth> months, MatrixDailyInput? daily)
    {
        var month = new DateOnly(asOf.Year, asOf.Month, 1);
        var current = months.FirstOrDefault(m => m.Month == month);
        if (current is null || daily is null)
        {
            return new MatrixMainPage(MatrixMainPageStatus.MonthNotCovered, null, null, null, null, null, null, "План не охватывает текущий месяц");
        }

        if (daily.Daily is not { } main)
        {
            return new MatrixMainPage(MatrixMainPageStatus.NoPrimaryWallet, month, current.Closing.Free, null, null, null, null, "Нет основного кошелька");
        }

        // #114: comparable only when the main page applies this very plan in the month of asOf (applicability, not a status).
        var (status, reason) = plan.Status == "Archived"
            ? (MatrixMainPageStatus.Archived, "План в архиве — главная считает без него")
            : plan.Scope != FinancialPlanScopeKind.SpendableIncluded
                ? (MatrixMainPageStatus.ScopeMismatch, "Область плана — весь баланс, главная считает доступные счета")
                : plan.CurrencyId != main.CurrencyId
                    ? (MatrixMainPageStatus.CurrencyMismatch, "Валюта плана отличается от валюты главной")
                    : main.AssignedBudget.Status == DailyAssignedBudgetStatus.Conflict
                        ? (MatrixMainPageStatus.Conflict, main.AssignedBudget.Reasons.FirstOrDefault() ?? "Пересекаются планы — главная считает без них")
                        : main.AssignedBudget.PlanId != plan.Id
                            ? (MatrixMainPageStatus.Conflict, "Главная считает без этого плана")
                            : (MatrixMainPageStatus.Comparable, (string?)null);
        return new MatrixMainPage(
            status, month, current.Closing.Free, main.FreeEnd, main.AvailableToMonthEnd, main.CurrencyId,
            status == MatrixMainPageStatus.Comparable ? current.Closing.Free == main.FreeEnd : null, reason);
    }
}
