using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// Request of the shared projection (ADR-0020 §2–§3): scope (explicit; default the operational
/// <see cref="PlanScopeKind.SpendableIncluded"/>), calculation currency (null — display currency of the primary wallet),
/// last day (null — the end of the month of asOf) and the wallets of <see cref="PlanScopeKind.Wallets"/>.
/// </summary>
public sealed record ProjectionRequest(
    PlanScopeKind Scope = PlanScopeKind.SpendableIncluded,
    Guid? CurrencyId = null,
    DateOnly? To = null,
    IReadOnlyList<Guid>? WalletIds = null);

/// <summary>
/// One day of the projection in the calculation currency: balances at the end of the day and the lowest free balance within
/// the day when obligations are paid before incomes arrive (<see cref="IntradayMinFree"/>, ADR-0020 §3 control points).
/// </summary>
public sealed record ProjectionDay(
    DateOnly Date, decimal Inflow, decimal Outflow, decimal Cash, decimal Reserved, decimal Free, decimal IntradayMinFree)
{
    /// <summary>R1b (ADR-0020 §2): reserves released by the payments of the day with a known account (reserved ↓, free ↑).</summary>
    public decimal ReserveRelease { get; init; }

    /// <summary>R1b: the daily shares of the discretionary (not necessary) budget estimates in <see cref="Outflow"/>.</summary>
    public decimal DiscretionaryBudgetOutflow { get; init; }

    /// <summary>
    /// R1b (ADR-0020 §2–§3): free at the end of the day on the mandatory trajectory — without the discretionary budget estimates
    /// from asOf (necessary budget estimates, obligations, incomes, planned reserves and releases stay).
    /// </summary>
    public decimal MandatoryFree { get; init; }

    /// <summary>
    /// R2 (ADR-0020 §3): the lowest free of the day on the mandatory trajectory — obligations, necessary budget estimates,
    /// planned reserves (less the releases) before the incomes of the day, not above <see cref="MandatoryFree"/>. It is
    /// <see cref="IntradayMinFree"/> without the discretionary budget estimates from asOf up to this day. F(d) of the daily limit.
    /// </summary>
    public decimal MandatoryIntradayMinFree { get; init; }
}

/// <summary>
/// The projection of one scope/currency/asOf (ADR-0020 §2): the position now, every day from asOf to <see cref="To"/>, the
/// coverage of the cash/free trajectory over [asOf, To] (Partial — some amounts of the position or of the forecast have no
/// rate or are outside the forecast; they are in <see cref="Exclusions"/>) and the full financial plan it was taken from (same snapshot, same numbers as
/// GET /reporting/financial-plan for the same parameters).
/// </summary>
public sealed record FinancialProjection(
    DateOnly AsOf,
    DateOnly To,
    CurrencyId CurrencyId,
    PlanScopeInput Scope,
    PlanPosition Now,
    IReadOnlyList<ProjectionDay> Days,
    PlanMetricCoverage CashCoverage,
    PlanMetricCoverage FreeCoverage,
    IReadOnlyList<PlanExclusion> Exclusions,
    FinancialPlanResult Plan);

/// <summary>Outcome of <see cref="IFinancialProjectionService.ProjectAsync"/>: a projection, a validation error or no primary wallet.</summary>
public sealed record FinancialProjectionOutcome(FinancialProjection? Projection, string? ValidationError, bool PrimaryWalletMissing);

/// <summary>
/// The single projection entry point for R1b/R2 consumers (daily limit, «Свободно на конец месяца», reserve release): one
/// calculator (<see cref="FinancialPlanCalculator"/> over the shared primitives), one snapshot, no second calculation.
/// </summary>
public interface IFinancialProjectionService
{
    Task<FinancialProjectionOutcome> ProjectAsync(ProjectionRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Runs <see cref="GetFinancialPlanQuery"/> (through MediatR, so the snapshot pipeline applies) for the month of asOf up to
/// <see cref="ProjectionRequest.To"/> and expands its trajectory into a daily series.
/// </summary>
public sealed class FinancialProjectionService(ISender sender, IBusinessDateProvider businessDateProvider) : IFinancialProjectionService
{
    public async Task<FinancialProjectionOutcome> ProjectAsync(ProjectionRequest request, CancellationToken cancellationToken)
    {
        var asOf = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        var from = new DateOnly(asOf.Year, asOf.Month, 1);
        var to = request.To ?? from.AddMonths(1).AddDays(-1);
        if (to < asOf)
        {
            return new FinancialProjectionOutcome(null, "Последний день проекции не может быть раньше сегодняшнего.", false);
        }

        var result = await sender.Send(
            new GetFinancialPlanQuery(from, to, request.CurrencyId, request.Scope, request.WalletIds ?? []), cancellationToken);
        if (result.View is not { } view)
        {
            return new FinancialProjectionOutcome(null, result.ValidationError, result.PrimaryWalletMissing);
        }

        return new FinancialProjectionOutcome(Project(view), null, false);
    }

    /// <summary>Pure part: the daily series of a calculated plan (unit-testable without I/O).</summary>
    public static FinancialProjection Project(FinancialPlanView view)
    {
        var plan = view.Plan;
        var trajectory = plan.Trajectory
            ?? throw new ArgumentException("The plan has no trajectory (the period ends before asOf).", nameof(view));
        var breakdown = plan.Forecast.Days.ToDictionary(d => d.Date);
        var days = new List<ProjectionDay>();
        var previousFree = trajectory.FreeAt(plan.AsOf.AddDays(-1));
        var discretionarySoFar = 0m;
        foreach (var point in trajectory.Daily(plan.AsOf, plan.To))
        {
            breakdown.TryGetValue(point.Date, out var day);
            var inflow = day?.Inflow ?? 0m;
            var outflow = (day?.Outflow ?? 0m) + (day?.BudgetOutflow ?? 0m);
            var reserving = day?.PlannedReserve ?? 0m;
            var released = day?.ReserveRelease ?? 0m;
            var discretionary = (day?.BudgetOutflow ?? 0m) - (day?.NecessaryBudgetOutflow ?? 0m);
            discretionarySoFar += discretionary;
            // Obligations and reserves of the day before its incomes: the lowest free of the day. A payment that releases its
            // reserve costs free only its uncovered part (ADR-0020 §2).
            var beforeIncome = previousFree - outflow - reserving + released;
            days.Add(new ProjectionDay(point.Date, inflow, outflow, point.Cash, point.Reserved, point.Free, Math.Min(beforeIncome, point.Free))
            {
                ReserveRelease = released,
                DiscretionaryBudgetOutflow = discretionary,
                MandatoryFree = point.Free + discretionarySoFar,
                // min(a, b) + c = min(a + c, b + c): the discretionary estimates of the day are no outflow of the mandatory day.
                MandatoryIntradayMinFree = Math.Min(beforeIncome, point.Free) + discretionarySoFar,
            });
            previousFree = point.Free;
        }

        var coverage = plan.TrajectoryCoverage;
        return new FinancialProjection(
            plan.AsOf,
            plan.To,
            plan.CurrencyId,
            view.Scope,
            plan.Position,
            days,
            coverage.Single(c => c.Metric == PlanMetric.CashBalance),
            coverage.Single(c => c.Metric == PlanMetric.FreeBalance),
            plan.Exclusions,
            plan);
    }
}
