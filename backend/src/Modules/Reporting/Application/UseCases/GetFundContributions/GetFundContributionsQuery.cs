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
    PlanMetricCoverage Coverage);

public sealed class GetFundContributionsQueryHandler(IBusinessDateProvider businessDateProvider, ISender sender)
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
        return new FundContributionsQueryResult(new FundContributionsResult(asOf, to, items, coverage), null, false);
    }
}
