using LupexWallet.ExchangeRates.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Planning.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// GET /reporting/financial-plans/{id}/matrix (#115, ADR-0025 §1): the plan/fact matrix of a saved plan (archived too) against its
/// current version — no baseline and no revision (#114: the old <c>?revision=</c> is accepted and ignored by the endpoint). One snapshot.
/// </summary>
public sealed record GetFinancialPlanMatrixQuery(Guid Id)
    : IRequest<FinancialPlanMatrixQueryResult>, ISnapshotQuery<FinancialPlanMatrixQueryResult>;

/// <summary>Outcome: the matrix, or the plan was not found, or the projection could not be calculated.</summary>
public sealed record FinancialPlanMatrixQueryResult(FinancialPlanMatrix? Matrix, bool PlanNotFound, string? Error, bool PrimaryWalletMissing);

/// <summary>
/// Adapter of the ports to <see cref="FinancialPlanMatrixBuilder"/>: the plan with its sources and the direction of deleted planned
/// transactions from its history (Planning), its captured intents (Planning, valued by the Latest rate in the plan currency), one
/// projection of the plan period with the plan's own assignments (the same <see cref="GetFinancialPlanQuery"/> as the rolling
/// forecast), the fund execution records and schedules of the period (Funds), the other open plans of the period (global
/// applicability) and — when the plan covers the month of asOf — the main page (<see cref="GetDailyFinanceQuery"/>).
/// </summary>
public sealed class GetFinancialPlanMatrixQueryHandler(
    IFinancialPlansSource plans,
    SavedPlanFundFacts fundFactsReader,
    IFundReservePlansSource fundPlans,
    IExchangeRateLookup rates,
    IBusinessDateProvider businessDate,
    ISender sender) : IRequestHandler<GetFinancialPlanMatrixQuery, FinancialPlanMatrixQueryResult>
{
    public async Task<FinancialPlanMatrixQueryResult> Handle(GetFinancialPlanMatrixQuery request, CancellationToken cancellationToken)
    {
        if (await plans.GetWithSourcesAsync(request.Id, cancellationToken) is not { } plan)
        {
            return new FinancialPlanMatrixQueryResult(null, true, null, false);
        }

        var asOf = (await businessDate.GetAsync(cancellationToken)).Today;
        var scope = plan.Scope == FinancialPlanScopeKind.IncludedInTotal ? PlanScopeKind.IncludedInTotal : PlanScopeKind.SpendableIncluded;
        var projection = await sender.Send(
            new GetFinancialPlanQuery(plan.From, plan.To, plan.CurrencyId.Value, scope, []) { SavedPlan = plan }, cancellationToken);
        if (projection.View is not { } view)
        {
            return new FinancialPlanMatrixQueryResult(null, false, projection.ValidationError ?? "Прогноз недоступен", projection.PrimaryWalletMissing);
        }

        var currencyRates = new Dictionary<CurrencyId, decimal?>();
        var intents = new List<MatrixIntent>();
        foreach (var intent in await plans.ListIntentsAsync(plan.Id, cancellationToken))
        {
            decimal? amount = null;
            if (intent is { State: "Known", Amount: { } nominal, CurrencyId: { } currency })
            {
                if (!currencyRates.TryGetValue(currency, out var rate))
                {
                    rate = currency == plan.CurrencyId ? 1m : await rates.GetRateAsync(currency, plan.CurrencyId, cancellationToken);
                    currencyRates[currency] = rate;
                }

                amount = rate is { } r ? nominal * r : null;
            }

            intents.Add(new MatrixIntent(intent.Month, intent.Kind, intent.SourceId, intent.OccurrenceKey, intent.OccurrenceDate, amount, intent.State, intent.CapturedAsOf));
        }

        var hasFunds = plan.Months.Any(m => m.Entries.Concat(m.Excluded).Any(e => e.Kind == FinancialPlanEntryKind.Fund));
        var records = await fundFactsReader.ListRecordsAsync(plan, cancellationToken);
        var schedules = hasFunds ? await fundPlans.ListSchedulesAsync(plan.From, plan.To, cancellationToken) : [];
        var openPlans = await plans.ListOpenAsync(plan.From, plan.To, cancellationToken);

        MatrixDailyInput? daily = null;
        if (asOf >= plan.From && asOf <= plan.To)
        {
            var main = await sender.Send(new GetDailyFinanceQuery(), cancellationToken);
            daily = new MatrixDailyInput(main.Result, main.PrimaryWalletMissing);
        }

        return new FinancialPlanMatrixQueryResult(
            FinancialPlanMatrixBuilder.Build(plan, view.Plan, new MatrixInputs(intents, records, schedules, openPlans, daily)), false, null, false);
    }
}
