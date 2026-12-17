using LupexWallet.Funds.Application;
using LupexWallet.Planning.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// GET /reporting/fund-contributions (ADR-0020 §4, R3): the open contributions of the funds from asOf (business date) up to
/// <see cref="To"/> (default — the end of the month two months after asOf) with what is needed and what the account's free
/// money really covers. The same calculator and snapshot as GET /reporting/financial-plan (from = asOf, scope AllWallets —
/// a contribution may go to any account, a piggy bank too): a second formula does not exist.
/// </summary>
public sealed record GetFundContributionsQuery(Guid? FundId, DateOnly? To)
    : IRequest<FundContributionsQueryResult>, ISnapshotQuery<FundContributionsQueryResult>;

/// <summary>Outcome: the read model, a validation error (400) or no primary wallet (404).</summary>
public sealed record FundContributionsQueryResult(FundContributionsResult? Result, string? ValidationError, bool PrimaryWalletMissing);

/// <summary>
/// One open contribution. Amounts in the account currency (<see cref="CurrencyId"/>): <see cref="Required"/> — what is
/// needed (Surplus — what the free money allows; null — no rate), <see cref="Covered"/>/<see cref="Shortfall"/> — what the
/// account's free money covers and lacks (null — unknown), <see cref="Executed"/> — already executed part.
/// </summary>
public sealed record FundContributionItem(
    FundId FundId,
    string FundName,
    Guid ScheduleId,
    bool IsStrategy,
    int Revision,
    DateOnly OriginalDate,
    DateOnly Date,
    string Strategy,
    int Priority,
    AccountId? AccountId,
    WalletId? WalletId,
    CurrencyId CurrencyId,
    decimal? Required,
    decimal Executed,
    decimal? Covered,
    decimal? Shortfall,
    PlanPlannedReserveStatus Coverage,
    string OccurrenceStatus,
    bool NeedsReconciliation);

public sealed record FundContributionsResult(
    DateOnly AsOf,
    DateOnly To,
    IReadOnlyList<FundContributionItem> Items,
    PlanMetricCoverage Coverage)
{
    /// <summary>
    /// #126/#127 (critic M7): the (fund, month) pairs of [asOf month, To] where an open saved plan has a «Погашение долгов» /
    /// «Накопление на цель» item for the fund — its amount is authoritative there, the fund's own occurrences of that month are
    /// superseded (not offered for execution); a 0 item skips the month and supersedes them too.
    /// </summary>
    public IReadOnlyList<FundPlanBudgetMonth> PlanBudgetMonths { get; init; } = [];
}

/// <summary>A month of a fund governed by a budget item of a saved plan (critic M7).</summary>
public sealed record FundPlanBudgetMonth(FundId FundId, DateOnly Month, Guid PlanId, string PlanName, PlanFundBudgetKind Kind);

public sealed class GetFundContributionsQueryHandler(
    IBusinessDateProvider businessDateProvider,
    ISender sender,
    IFinancialPlansSource? financialPlansSource = null,
    IFundReservesSource? fundReservesSource = null)
    : IRequestHandler<GetFundContributionsQuery, FundContributionsQueryResult>
{
    public async Task<FundContributionsQueryResult> Handle(GetFundContributionsQuery request, CancellationToken cancellationToken)
    {
        var asOf = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        var to = request.To ?? new DateOnly(asOf.Year, asOf.Month, 1).AddMonths(3).AddDays(-1);
        if (to < asOf)
        {
            return new FundContributionsQueryResult(null, "Параметр to не может быть раньше сегодняшнего дня.", false);
        }

        var plan = await sender.Send(new GetFinancialPlanQuery(asOf, to, null, PlanScopeKind.AllWallets, []), cancellationToken);
        if (plan.View is not { } view)
        {
            return new FundContributionsQueryResult(null, plan.ValidationError, plan.PrimaryWalletMissing);
        }

        var items = view.Plan.Reserves.PlannedReserves
            .Where(p => request.FundId is not { } id || p.FundId.Value == id)
            .Select(p => new FundContributionItem(
                p.FundId,
                p.FundName,
                p.ReservePlanId,
                p.IsStrategy,
                p.Revision,
                p.OriginalDate,
                p.Date,
                p.Strategy,
                p.Priority,
                p.AccountId,
                p.WalletId,
                p.CurrencyId,
                p.Required,
                p.ExecutedAmount,
                p.CoveredInAccountCurrency,
                p.ShortfallInAccountCurrency,
                p.Status,
                p.OccurrenceStatus,
                p.NeedsReconciliation))
            .ToList();
        // Coverage of the trajectory itself (no "reserve at the start of the period" limit of the totals): partial when a
        // contribution waits for a reconciliation, its account is unavailable or an amount has no rate.
        var coverage = view.Plan.TrajectoryCoverage.Single(c => c.Metric == PlanMetric.FreeBalance);
        var budgetMonths = await PlanBudgetMonthsAsync(asOf, to, request.FundId, cancellationToken);
        return new FundContributionsQueryResult(
            new FundContributionsResult(asOf, to, items, coverage) { PlanBudgetMonths = budgetMonths }, null, false);
    }

    /// <summary>
    /// Critic M7: the months where a budget item of an open saved plan (any scope — one item per goal / one debt queue per month over all
    /// open plans, ADR-0027 §5) is authoritative for a fund, by the same rule as the projection: the debt queue (active Debt without a
    /// loan link) or the Goal of a saving; the months from the month of asOf.
    /// </summary>
    private async Task<IReadOnlyList<FundPlanBudgetMonth>> PlanBudgetMonthsAsync(
        DateOnly asOf, DateOnly to, Guid? fundId, CancellationToken cancellationToken)
    {
        if (financialPlansSource is null || fundReservesSource is null)
        {
            return [];
        }

        var monthFrom = new DateOnly(asOf.Year, asOf.Month, 1);
        var plans = await financialPlansSource.ListOpenAsync(monthFrom, to, cancellationToken);
        var budgets = plans
            .SelectMany(p => GetFinancialPlanQueryHandler.FundBudgetsOf(p).Select(b => (Plan: p, Budget: b)))
            .Where(x => x.Budget.Month >= monthFrom && x.Budget.Month <= to)
            .ToList();
        if (budgets.Count == 0)
        {
            return [];
        }

        var funds = await fundReservesSource.ListActiveFundReservesAsync(cancellationToken);
        var queue = funds.Where(f => f.InDebtQueue).Select(f => f.FundId).ToList();
        var goals = funds.Where(f => f.Kind == "Goal").Select(f => f.FundId).ToHashSet();
        return budgets
            .SelectMany(x => (x.Budget.Kind == PlanFundBudgetKind.DebtRepayment
                    ? queue
                    : x.Budget.GoalFundId is { } goal && goals.Contains(goal) ? [goal] : [])
                .Select(f => new FundPlanBudgetMonth(f, x.Budget.Month, x.Plan.Id, x.Plan.Name, x.Budget.Kind)))
            .Where(m => fundId is not { } only || m.FundId.Value == only)
            .DistinctBy(m => (m.FundId, m.Month))
            .OrderBy(m => m.Month).ThenBy(m => m.FundId.Value)
            .ToList();
    }
}
