using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

/// <summary>Completeness of a daily-finance metric: status and the reasons of a partial value.</summary>
public sealed record DailyFinanceCoverage(PlanCoverageStatus Status, IReadOnlyList<string> Reasons)
{
    public static readonly DailyFinanceCoverage Complete = new(PlanCoverageStatus.Complete, []);

    public static DailyFinanceCoverage Of(IEnumerable<string> reasons)
    {
        var list = reasons.Distinct().ToList();
        return list.Count == 0 ? Complete : new DailyFinanceCoverage(PlanCoverageStatus.Partial, list);
    }
}

/// <summary>
/// The total balance of the main page (ADR-0020 §3: «По умолчанию баланс IncludedInTotal»): cash of the legacy
/// <see cref="PlanScopeKind.IncludedInTotal"/> scope as GET /reporting/total-amount gives it (actualAmount), with the reasons
/// of a partial sum (accounts without a rate).
/// </summary>
public sealed record DailyFinanceTotalBalance(decimal Cash, IReadOnlyList<string> PartialReasons);

/// <summary>
/// Input of <see cref="DailyFinanceCalculator"/> — the single extension point of the daily-finance read model for R3/R4
/// (ADR-0020 §3): everything except <see cref="AssignedDailyBudget"/> comes from the shared projection
/// (<see cref="IFinancialProjectionService"/>, SpendableIncluded, asOf … end of the month) and its actual facts, so R3 (fund
/// contributions, executed reserves) changes the numbers by changing the projection, not by a second formula here.
/// </summary>
/// <param name="Projection">The shared projection of SpendableIncluded from asOf to the end of the month of asOf.</param>
/// <param name="Facts">
/// Actual income/expense facts of the scope (<see cref="FinancialPlanResult.Actual"/>) covering at least
/// [min(Monday of the ISO week, first day of the month), asOf]; a fact is one OperationId.
/// </param>
/// <param name="Total">The total balance (IncludedInTotal cash).</param>
public sealed record DailyFinanceInput(FinancialProjection Projection, IReadOnlyList<PlanActualItem> Facts, DailyFinanceTotalBalance Total)
{
    /// <summary>
    /// R4 (ADR-0020 §3, §5): B — the remaining assigned everyday limit of the applicable plan for the month of asOf, in the
    /// calculation currency, only when the plan covers the month and its scope is SpendableIncluded with the same currency.
    /// Null — no such plan: B is absent and does not constrain (always null before R4).
    /// </summary>
    public decimal? AssignedDailyBudget { get; init; }

    /// <summary>R4: whether B applies and why not (shown on the main page); null — as <see cref="DailyAssignedBudget.None"/>.</summary>
    public DailyAssignedBudget? AssignedBudget { get; init; }
}

/// <summary>
/// Why B (the assigned everyday limit of the plan applicable in the month of asOf) applies to the daily limit or not (R4,
/// ADR-0020 §3; #114, ADR-0024 §4: applicability by period/scope/currency, not a manual status).
/// </summary>
public enum DailyAssignedBudgetStatus
{
    /// <summary>B applies: the single open plan of SpendableIncluded covers the month and its currency is the calculation currency.</summary>
    Applied,

    /// <summary>No open plan covers the month of asOf: B is absent (the behaviour before R4). Replaces NoActivePlan/MonthNotCovered.</summary>
    NoPlan,

    /// <summary>Only a plan of IncludedInTotal covers the month of asOf.</summary>
    ScopeMismatch,

    /// <summary>The currency of the applicable plan is not the calculation currency of the main page.</summary>
    CurrencyMismatch,

    /// <summary>The applicable plan has no everyday assignment or budget link in the month: nothing bounds the everyday spending.</summary>
    NoAssignments,

    /// <summary>
    /// Open plans of SpendableIncluded overlap in the month of asOf (legacy data): no exact plan-dependent limit — B is unknown,
    /// the daily limit and the rest for life are null (Partial with the reason naming the plans).
    /// </summary>
    Conflict,
}

/// <summary>
/// B of the daily limit (R4): status, the plan, the amount (remaining assigned everyday limit of the month of asOf, in the
/// calculation currency; null when it does not apply or is unknown) and the reasons of a partial value.
/// <see cref="Blocking"/> — B applies but is unknown (no rate): the daily limit is null.
/// </summary>
public sealed record DailyAssignedBudget(
    DailyAssignedBudgetStatus Status, Guid? PlanId, string? PlanName, decimal? Amount, IReadOnlyList<string> Reasons, bool Blocking = false)
{
    public static readonly DailyAssignedBudget None = new(DailyAssignedBudgetStatus.NoPlan, null, null, null, []);
}

/// <summary>Which bound of the daily limit is the lowest (ADR-0020 §3).</summary>
public enum DailyLimitFactor
{
    /// <summary>F(d)/k(d) of a day of the mandatory trajectory (see <see cref="DailyLimitResult.LimitingDate"/>).</summary>
    Trajectory,

    /// <summary>The free balance now.</summary>
    FreeNow,

    /// <summary>B/N — the assigned everyday limit of the applicable plan (R4, #114).</summary>
    AssignedBudget,
}

/// <summary>
/// The daily limit L (ADR-0020 §3): null when the projection is significantly incomplete (see
/// <see cref="DailyFinanceCalculator"/>); <see cref="Deficit"/> — how much the lowest bound is below zero (L is then 0).
/// </summary>
public sealed record DailyLimitResult(
    decimal? Amount, DailyFinanceCoverage Coverage, DailyLimitFactor? LimitingFactor, DateOnly? LimitingDate, decimal Deficit);

/// <summary>Spending (Kind = Expense) of today, of the ISO week (Monday … today) and of the month (1st … today).</summary>
public sealed record DailyFinanceSpending(
    DateOnly WeekStart, DateOnly MonthStart, decimal Today, decimal Week, decimal Month, DailyFinanceCoverage Coverage);

/// <summary>
/// Balances now: the total balance (IncludedInTotal) and cash/reserved/free of the operational scope SpendableIncluded.
/// </summary>
/// <param name="Deficit">Σ account deficits of the scope: reserves above the account balance (ADR-0012 М3).</param>
public sealed record DailyFinanceBalances(
    decimal Total, DailyFinanceCoverage TotalCoverage, decimal Cash, decimal Reserved, decimal Free, decimal Deficit,
    DailyFinanceCoverage FreeCoverage);

/// <summary>Output of <see cref="DailyFinanceCalculator"/> — the model of DailyFinance in docs/api/openapi.yaml.</summary>
/// <param name="DaysLeft">N — days from asOf to the end of the month inclusive.</param>
/// <param name="FreeEnd">«Свободно на конец месяца»: closing free of the shared projection at the end of the month.</param>
/// <param name="AvailableToMonthEnd">
/// «Доступно до конца месяца» (остаток для жизни): max(0, min(closing mandatory free, B)); without B max(0, closing mandatory
/// free). Null — B applies but is unknown (an amount without a rate): unknown B is not absent B (release blocker #99).
/// </param>
public sealed record DailyFinanceResult(
    DateOnly AsOf,
    DateOnly MonthEnd,
    int DaysLeft,
    CurrencyId CurrencyId,
    PlanScopeKind Scope,
    DailyFinanceBalances Balances,
    DailyFinanceSpending Spending,
    decimal FreeEnd,
    DailyFinanceCoverage FreeEndCoverage,
    decimal? AvailableToMonthEnd,
    DailyFinanceCoverage AvailableCoverage,
    DailyLimitResult DailyLimit)
{
    /// <summary>The newest rate date applied by the projection (Latest basis: not after asOf) and its source.</summary>
    public DateOnly RatesAsOfDate { get; init; }

    public string RateSource { get; init; } = "";

    /// <summary>R4 (#114): B of the applicable plan — applied or why not.</summary>
    public DailyAssignedBudget AssignedBudget { get; init; } = DailyAssignedBudget.None;

    /// <summary>#138: the report currency and whether the calculation currency could be valued (set by the query handler).</summary>
    public DailyFinanceConversion? Conversion { get; init; }
}

/// <summary>
/// #138: Native — calculated in the report currency (display currency of the primary wallet); Converted — in another currency
/// with every amount the report currency counts; RateMissing — some of them have no rate to the calculation currency.
/// </summary>
public enum DailyFinanceConversionStatus
{
    Native,
    Converted,
    RateMissing,
}

/// <summary>#138: the report currency of the read model and the status of the requested calculation currency.</summary>
public sealed record DailyFinanceConversion(CurrencyId ReportCurrencyId, DailyFinanceConversionStatus Status, IReadOnlyList<string> Reasons)
{
    public static DailyFinanceConversion Native(CurrencyId reportCurrencyId) => new(reportCurrencyId, DailyFinanceConversionStatus.Native, []);
}

/// <summary>
/// The daily-finance read model of the main page (ADR-0020 §3, R2) over the shared projection — no second formula of balances
/// or trajectory:
/// <list type="bullet">
/// <item>N = days from asOf to the end of the month inclusive; k(d) = days from asOf to d inclusive.</item>
/// <item>F(d) = <see cref="ProjectionDay.MandatoryIntradayMinFree"/>: the lowest free of the day on the mandatory trajectory
/// (obligations before incomes, then the end of the day; discretionary budget estimates are not obligations).</item>
/// <item>L = max(0, min(F(d)/k(d) for every d, B/N when B exists, free now)). Today's facts are already in the balance and are
/// not subtracted again. Rounded down to 8 decimals so that L never exceeds a bound.</item>
/// <item>«Свободно на конец месяца» = closing free of the projection at the end of the month (all accepted forecast expenses,
/// the same number as the financial plan of the same scope/asOf/currency); «Доступно до конца месяца» =
/// max(0, min(closing mandatory free at the end of the month, B)) — a separate metric; B applies but is unknown → null and
/// partial (the closing mandatory free alone would overstate it), freeEnd is not affected.</item>
/// <item>Significant incompleteness — any partial reason of the free trajectory except a not released reserve (that one is a
/// conservative lower bound): L is null (a possible loan duplicate, an amount without a rate).</item>
/// </list>
/// </summary>
public static class DailyFinanceCalculator
{
    /// <summary>Digits of the daily limit (rounded toward zero, like the daily shares of budgets).</summary>
    public const int LimitDecimals = 8;

    public static DailyFinanceResult Calculate(DailyFinanceInput input)
    {
        var projection = input.Projection;
        var asOf = projection.AsOf;
        var monthStart = new DateOnly(asOf.Year, asOf.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        if (projection.To != monthEnd)
        {
            throw new ArgumentException("The projection must end on the last day of the month of asOf.", nameof(input));
        }

        var days = projection.Days.Where(d => d.Date >= asOf && d.Date <= monthEnd).OrderBy(d => d.Date).ToList();
        var daysLeft = monthEnd.DayNumber - asOf.DayNumber + 1;
        var last = days[^1];

        var balances = Balances(input);
        var spending = Spending(input.Facts, asOf, monthStart);
        var freeCoverage = DailyFinanceCoverage.Of(projection.FreeCoverage.Reasons);
        var limit = Limit(input, days, daysLeft, freeCoverage);

        var mandatoryEnd = input.AssignedDailyBudget is { } budget ? Math.Min(last.MandatoryFree, budget) : last.MandatoryFree;
        // Release blocker #99: B applies but is unknown — the rest for life is unknown too, never the mandatory free alone.
        var unknownBudget = input.AssignedBudget is { Blocking: true };
        var available = unknownBudget ? (decimal?)null : Math.Max(0m, mandatoryEnd);
        var availableCoverage = unknownBudget
            ? new DailyFinanceCoverage(PlanCoverageStatus.Partial, freeCoverage.Reasons.Concat(input.AssignedBudget!.Reasons).Distinct().ToList())
            : freeCoverage;
        return new DailyFinanceResult(
            asOf,
            monthEnd,
            daysLeft,
            projection.CurrencyId,
            projection.Scope.Kind,
            balances,
            spending,
            last.Free,
            freeCoverage,
            available,
            availableCoverage,
            limit)
        {
            RatesAsOfDate = projection.Plan.LatestRatesAsOfDate,
            RateSource = projection.Plan.RateSource,
            AssignedBudget = input.AssignedBudget ?? DailyAssignedBudget.None,
        };
    }

    /// <summary>Monday of the ISO week of <paramref name="date"/>.</summary>
    public static DateOnly WeekStart(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    private static DailyFinanceBalances Balances(DailyFinanceInput input)
    {
        var projection = input.Projection;
        // Position of SpendableIncluded: partial only for its own amounts without a rate (accounts, fund allocations), not for the
        // forecast.
        var positionReasons = projection.Plan.Exclusions
            .Where(e => e.Basis == PlanRateBasis.Latest)
            .Select(e => e.Item.SourceType switch
            {
                PlanExclusionSource.Account => "Счета без курса не учтены",
                PlanExclusionSource.FundAllocation => "Аллокации фондов без курса не учтены",
                _ => null,
            })
            .OfType<string>()
            // #160 (ADR-0032 §3): a reserve pair without a rate — the pair and the amount, the reserve is not shown as zero.
            .Concat(projection.Plan.ReserveRateReasons.Select(r => r.Text));
        return new DailyFinanceBalances(
            input.Total.Cash,
            DailyFinanceCoverage.Of(input.Total.PartialReasons),
            projection.Now.Cash,
            projection.Now.Reserved,
            projection.Now.Free,
            projection.Now.Deficit,
            DailyFinanceCoverage.Of(positionReasons));
    }

    private static DailyFinanceSpending Spending(IReadOnlyList<PlanActualItem> facts, DateOnly asOf, DateOnly monthStart)
    {
        var weekStart = WeekStart(asOf);
        var from = weekStart < monthStart ? weekStart : monthStart;
        // Kind = Expense only (loan payments and fund spendings included; reservations, transfers and corrections are no facts
        // of this list), one OperationId once, by the historical rate of the operation date.
        var expenses = facts
            .Where(f => f.Kind == PlanDirection.Expense && f.OperationDate >= from && f.OperationDate <= asOf)
            .DistinctBy(f => f.OperationId)
            .ToList();
        var unvalued = expenses.Where(f => f.AmountHistorical.ConvertedAmount is null).ToList();

        decimal Sum(DateOnly start) => expenses
            .Where(f => f.OperationDate >= start && f.AmountHistorical.ConvertedAmount is not null)
            .Sum(f => f.AmountHistorical.ConvertedAmount!.Value);

        return new DailyFinanceSpending(
            weekStart,
            monthStart,
            Sum(asOf),
            Sum(weekStart),
            Sum(monthStart),
            DailyFinanceCoverage.Of(unvalued.Count > 0 ? [$"Расходы без курса не учтены: {unvalued.Count}"] : []));
    }

    private static DailyLimitResult Limit(
        DailyFinanceInput input, IReadOnlyList<ProjectionDay> days, int daysLeft, DailyFinanceCoverage freeCoverage)
    {
        var asOf = input.Projection.AsOf;
        var freeNow = input.Projection.Now.Free;

        // Bounds in the order of preference on a tie: the trajectory (earliest day first), free now, B.
        decimal lowestRaw = freeNow;
        decimal? bound = null;
        DailyLimitFactor? factor = null;
        DateOnly? date = null;

        void Consider(decimal value, DailyLimitFactor source, DateOnly? on)
        {
            if (bound is null || value < bound)
            {
                bound = value;
                factor = source;
                date = on;
            }
        }

        foreach (var day in days)
        {
            var k = day.Date.DayNumber - asOf.DayNumber + 1;
            Consider(day.MandatoryIntradayMinFree / k, DailyLimitFactor.Trajectory, day.Date);
            lowestRaw = Math.Min(lowestRaw, day.MandatoryIntradayMinFree);
        }

        Consider(freeNow, DailyLimitFactor.FreeNow, null);
        if (input.AssignedDailyBudget is { } budget)
        {
            Consider(budget / daysLeft, DailyLimitFactor.AssignedBudget, null);
        }

        var deficit = Math.Max(0m, -lowestRaw);
        var significant = freeCoverage.Reasons.Where(r => r != FinancialPlanCalculator.UnknownReleaseReason).ToList();
        if (significant.Count > 0)
        {
            return new DailyLimitResult(null, freeCoverage, null, null, deficit);
        }

        // R4: B applies but is unknown (an amount without a rate) — no limit rather than a limit without B.
        if (input.AssignedBudget is { Blocking: true } blocking)
        {
            return new DailyLimitResult(null, DailyFinanceCoverage.Of(freeCoverage.Reasons.Concat(blocking.Reasons)), null, null, deficit);
        }

        var amount = Math.Max(0m, Math.Round(bound!.Value, LimitDecimals, MidpointRounding.ToZero));
        return new DailyLimitResult(amount, freeCoverage, factor, factor == DailyLimitFactor.Trajectory ? date : null, deficit);
    }
}
