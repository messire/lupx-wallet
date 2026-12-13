using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// GET /reporting/daily-finance (ADR-0020 §3, R2): the main page in the display currency of the primary wallet, scope
/// SpendableIncluded, asOf = business date. Read in one consistent snapshot (<see cref="ISnapshotQuery{TResponse}"/>): the
/// nested projection, the week tail and the total balance join it.
/// </summary>
public sealed record GetDailyFinanceQuery : IRequest<DailyFinanceQueryResult>, ISnapshotQuery<DailyFinanceQueryResult>;

/// <summary>Outcome of <see cref="GetDailyFinanceQuery"/>: the read model or no primary wallet (setup needed, 404).</summary>
public sealed record DailyFinanceQueryResult(DailyFinanceResult? Result, bool PrimaryWalletMissing)
{
    public static readonly DailyFinanceQueryResult NoPrimaryWallet = new(null, true);
}

/// <summary>
/// Adapter of the shared projection to <see cref="DailyFinanceCalculator"/>: the projection of the month (exactly the request of
/// the financial plan with scope=SpendableIncluded and the default period, so freeEnd is the same number), the actual facts of
/// the days of the ISO week before the 1st (same calculator, a past period), the total balance (GET /reporting/total-amount).
/// </summary>
public sealed class GetDailyFinanceQueryHandler(IFinancialProjectionService projectionService, ISender sender)
    : IRequestHandler<GetDailyFinanceQuery, DailyFinanceQueryResult>
{
    public async Task<DailyFinanceQueryResult> Handle(GetDailyFinanceQuery request, CancellationToken cancellationToken)
    {
        var outcome = await projectionService.ProjectAsync(new ProjectionRequest(PlanScopeKind.SpendableIncluded), cancellationToken);
        if (outcome.PrimaryWalletMissing)
        {
            return DailyFinanceQueryResult.NoPrimaryWallet;
        }

        var projection = outcome.Projection
            ?? throw new InvalidOperationException($"The projection of the month failed: {outcome.ValidationError}");

        var facts = projection.Plan.Actual.ToList();
        var monthStart = new DateOnly(projection.AsOf.Year, projection.AsOf.Month, 1);
        var weekStart = DailyFinanceCalculator.WeekStart(projection.AsOf);
        if (weekStart < monthStart)
        {
            // The ISO week started in the previous month (or year): its facts by the same calculator, scope and currency.
            var tail = await sender.Send(
                new GetFinancialPlanQuery(weekStart, monthStart.AddDays(-1), projection.CurrencyId.Value, PlanScopeKind.SpendableIncluded, []),
                cancellationToken);
            facts.AddRange(tail.View?.Plan.Actual ?? []);
        }

        var total = await sender.Send(new GetTotalAmountQuery(null), cancellationToken);
        if (total is null)
        {
            return DailyFinanceQueryResult.NoPrimaryWallet;
        }

        var totalReasons = total.ExcludedAccounts.Count > 0 ? new[] { "Счета без курса не учтены" } : [];
        var result = DailyFinanceCalculator.Calculate(
            new DailyFinanceInput(projection, facts, new DailyFinanceTotalBalance(total.ActualAmount, totalReasons)));
        return new DailyFinanceQueryResult(result, false);
    }
}
