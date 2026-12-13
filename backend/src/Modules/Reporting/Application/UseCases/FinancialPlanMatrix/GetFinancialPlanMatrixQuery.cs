using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Planning.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// GET /reporting/financial-plans/{id}/matrix (R5, ADR-0020 §5–6): the plan/fact matrix of a saved plan. <see cref="Revision"/> —
/// the approved revision used as the baseline; null — the latest one (none when the plan was never approved). One snapshot.
/// </summary>
public sealed record GetFinancialPlanMatrixQuery(Guid Id, int? Revision)
    : IRequest<FinancialPlanMatrixQueryResult>, ISnapshotQuery<FinancialPlanMatrixQueryResult>;

/// <summary>Outcome: the matrix, or not found (plan / requested revision), or the projection could not be calculated.</summary>
public sealed record FinancialPlanMatrixQueryResult(FinancialPlanMatrix? Matrix, bool PlanNotFound, bool RevisionNotFound, string? Error, bool PrimaryWalletMissing);

/// <summary>
/// Adapter of the ports to <see cref="FinancialPlanMatrixBuilder"/>: the plan with its sources (Planning), the baseline revision
/// (Planning), one projection of the plan period with the plan's own assignments (the same <see cref="GetFinancialPlanQuery"/> as
/// the rolling forecast), the executed fund contributions of the period (Funds) valued by the Latest rates, and — when the plan
/// covers the month of asOf — the main page (<see cref="GetDailyFinanceQuery"/>) for the reconciliation of freeEnd.
/// </summary>
public sealed class GetFinancialPlanMatrixQueryHandler(
    IFinancialPlansSource plans,
    SavedPlanFundFacts fundFactsReader,
    IBusinessDateProvider businessDate,
    ISender sender) : IRequestHandler<GetFinancialPlanMatrixQuery, FinancialPlanMatrixQueryResult>
{
    public async Task<FinancialPlanMatrixQueryResult> Handle(GetFinancialPlanMatrixQuery request, CancellationToken cancellationToken)
    {
        if (await plans.GetWithSourcesAsync(request.Id, cancellationToken) is not { } plan)
        {
            return new FinancialPlanMatrixQueryResult(null, true, false, null, false);
        }

        var baseline = await plans.GetRevisionAsync(plan.Id, request.Revision, cancellationToken);
        if (request.Revision is not null && baseline is null)
        {
            return new FinancialPlanMatrixQueryResult(null, false, true, null, false);
        }

        var asOf = (await businessDate.GetAsync(cancellationToken)).Today;
        var scope = plan.Scope == FinancialPlanScopeKind.IncludedInTotal ? PlanScopeKind.IncludedInTotal : PlanScopeKind.SpendableIncluded;
        var projection = await sender.Send(
            new GetFinancialPlanQuery(plan.From, plan.To, plan.CurrencyId.Value, scope, []) { SavedPlan = plan }, cancellationToken);
        if (projection.View is not { } view)
        {
            return new FinancialPlanMatrixQueryResult(
                null, false, false, projection.ValidationError ?? "Прогноз недоступен", projection.PrimaryWalletMissing);
        }

        // Funds of the working plan and of the baseline: a fund only in the approved revision keeps its row (NotInPlan) with its
        // fact (review of PR #91).
        var fundFacts = await fundFactsReader.ListAsync(
            plan,
            baseline?.Expansion.Months.SelectMany(m => m.Items).Where(i => i.Kind == FinancialPlanEntryKind.Fund).Select(i => i.SourceId) ?? [],
            asOf,
            cancellationToken);

        MatrixDailyInput? daily = null;
        if (asOf >= plan.From && asOf <= plan.To)
        {
            var main = await sender.Send(new GetDailyFinanceQuery(), cancellationToken);
            daily = new MatrixDailyInput(main.Result, main.PrimaryWalletMissing);
        }

        return new FinancialPlanMatrixQueryResult(
            FinancialPlanMatrixBuilder.Build(plan, view.Plan, baseline, fundFacts, daily), false, false, null, false);
    }
}
