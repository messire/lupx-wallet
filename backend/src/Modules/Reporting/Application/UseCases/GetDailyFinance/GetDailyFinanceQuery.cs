using LupexWallet.ExchangeRates.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// GET /reporting/daily-finance (ADR-0020 §3, R2): the main page in the display currency of the primary wallet, scope
/// SpendableIncluded, asOf = business date. Read in one consistent snapshot (<see cref="ISnapshotQuery{TResponse}"/>): the
/// nested projection, the week tail and the total balance join it.
/// #138: <paramref name="CurrencyId"/> — the currency the whole read model is calculated in (the card «Финансовое положение»
/// shows its balances in USD/EUR/RSD); null — the report currency (display currency of the primary wallet), as before.
/// </summary>
public sealed record GetDailyFinanceQuery(Guid? CurrencyId = null)
    : IRequest<DailyFinanceQueryResult>, ISnapshotQuery<DailyFinanceQueryResult>;

/// <summary>
/// Outcome of <see cref="GetDailyFinanceQuery"/>: the read model, no primary wallet (setup needed, 404) or a validation error
/// of the parameters (400).
/// </summary>
public sealed record DailyFinanceQueryResult(DailyFinanceResult? Result, bool PrimaryWalletMissing, string? ValidationError = null)
{
    public static readonly DailyFinanceQueryResult NoPrimaryWallet = new(null, true);

    public static DailyFinanceQueryResult Invalid(string detail) => new(null, false, detail);
}

/// <summary>
/// Adapter of the shared projection to <see cref="DailyFinanceCalculator"/>: the projection of the month (exactly the request of
/// the financial plan with scope=SpendableIncluded and the default period, so freeEnd is the same number), the actual facts of
/// the days of the ISO week before the 1st (same calculator, a past period), the total balance (GET /reporting/total-amount).
/// </summary>
public sealed class GetDailyFinanceQueryHandler(
    IFinancialProjectionService projectionService,
    ISender sender,
    IWalletScopeSource walletScopeSource,
    IExchangeRateLookup exchangeRateLookup,
    ICurrencyLookup currencyLookup)
    : IRequestHandler<GetDailyFinanceQuery, DailyFinanceQueryResult>
{
    public async Task<DailyFinanceQueryResult> Handle(GetDailyFinanceQuery request, CancellationToken cancellationToken)
    {
        var outcome = await projectionService.ProjectAsync(
            new ProjectionRequest(PlanScopeKind.SpendableIncluded, request.CurrencyId), cancellationToken);
        if (outcome.PrimaryWalletMissing)
        {
            return DailyFinanceQueryResult.NoPrimaryWallet;
        }

        if (request.CurrencyId is not null && outcome.Projection is null && outcome.ValidationError is { } invalid)
        {
            // An unknown or inactive calculation currency (the same rule as GET /reporting/financial-plan?currencyId=).
            return DailyFinanceQueryResult.Invalid(invalid);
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

        var total = await sender.Send(new GetTotalAmountQuery(null) { CurrencyId = projection.CurrencyId.Value }, cancellationToken);
        if (total is null)
        {
            return DailyFinanceQueryResult.NoPrimaryWallet;
        }

        var totalReasons = total.ExcludedAccounts.Count > 0 ? new[] { "Счета без курса не учтены" } : [];
        var assigned = AssignedBudget(projection);
        var result = DailyFinanceCalculator.Calculate(
            new DailyFinanceInput(projection, facts, new DailyFinanceTotalBalance(total.ActualAmount, totalReasons))
            {
                AssignedDailyBudget = assigned.Status == DailyAssignedBudgetStatus.Applied && !assigned.Blocking ? assigned.Amount : null,
                AssignedBudget = assigned,
            });
        // Without the parameter the read model is in the report currency: nothing more to read.
        var conversion = request.CurrencyId is null
            ? DailyFinanceConversion.Native(projection.CurrencyId)
            : await ConversionAsync(projection, total, cancellationToken);
        return new DailyFinanceQueryResult(result with { Conversion = conversion }, false);
    }

    /// <summary>
    /// #138: whether the requested currency loses amounts that the report currency counts. Every rate goes through the report
    /// currency P (ADR-0013 §6), so an amount of currency C left out in the calculation currency T although C is P or has a rate
    /// to P is left out only for the missing rate to T: the currency is unavailable (RateMissing) and the card shows no numbers.
    /// Amounts without a rate to P are partial in both currencies — the usual partial sum (coverage reasons), not this status.
    /// </summary>
    private async Task<DailyFinanceConversion> ConversionAsync(
        FinancialProjection projection, TotalAmountDto total, CancellationToken cancellationToken)
    {
        var wallets = await walletScopeSource.GetWalletsWithAccountsAsync(cancellationToken);
        var reportCurrency = wallets.Primary()?.DisplayCurrencyId ?? projection.CurrencyId;
        var target = projection.CurrencyId;
        if (target == reportCurrency)
        {
            return DailyFinanceConversion.Native(reportCurrency);
        }

        // The position amounts of the card: accounts and fund allocations of SpendableIncluded now, accounts of IncludedInTotal.
        var excludedCurrencies = projection.Plan.Exclusions
            .Where(e => e.Basis == PlanRateBasis.Latest && e.Item.SourceType is PlanExclusionSource.Account or PlanExclusionSource.FundAllocation)
            .Select(e => e.CurrencyId)
            .Concat(total.ExcludedAccounts.Select(a => new CurrencyId(a.CurrencyId)))
            .Distinct()
            .ToList();
        var lost = new List<CurrencyId>();
        foreach (var currency in excludedCurrencies)
        {
            if (currency == reportCurrency
                || await exchangeRateLookup.GetLatestRateWithDateAsync(currency, reportCurrency, cancellationToken) is not null)
            {
                lost.Add(currency);
            }
        }

        if (lost.Count == 0)
        {
            return new DailyFinanceConversion(reportCurrency, DailyFinanceConversionStatus.Converted, []);
        }

        var targetCode = await CodeAsync(target, cancellationToken);
        var reasons = new List<string>();
        foreach (var currency in lost)
        {
            reasons.Add($"Нет курса {await CodeAsync(currency, cancellationToken)} → {targetCode}");
        }

        return new DailyFinanceConversion(reportCurrency, DailyFinanceConversionStatus.RateMissing, reasons);
    }

    private async Task<string> CodeAsync(CurrencyId currencyId, CancellationToken cancellationToken) =>
        (await currencyLookup.GetAsync(currencyId, cancellationToken))?.Code ?? currencyId.Value.ToString();

    /// <summary>
    /// B (R4, ADR-0020 §3; #114, ADR-0024 §4): the remaining assigned everyday limit of the plan applicable in the month of asOf —
    /// the sum of the residual estimates of its everyday assignments and budget links of the month (each max(0, limit − actual −
    /// planned); the actual includes today, so today's spending is not subtracted again). Only when exactly one open plan of
    /// SpendableIncluded covers the month (Applied) and its currency is the calculation currency; otherwise B is absent and the
    /// reason is shown. A legacy overlap of the month (Conflict) gives no exact plan-dependent limit: B is unknown (the limit
    /// and the rest for life are null, Partial). An overlapping or missing budget link adds nothing and is named; an amount
    /// without a rate makes B unknown (the limit is null).
    /// </summary>
    public static DailyAssignedBudget AssignedBudget(FinancialProjection projection)
    {
        var plan = projection.Plan;
        var month = new DateOnly(projection.AsOf.Year, projection.AsOf.Month, 1);
        var applicability = plan.PlanApplicability.FirstOrDefault(a => a.Month == month);
        switch (applicability?.Status)
        {
            case null or PlanApplicabilityStatus.NoPlan:
                return DailyAssignedBudget.None;
            case PlanApplicabilityStatus.ScopeMismatch:
                return new DailyAssignedBudget(
                    DailyAssignedBudgetStatus.ScopeMismatch, applicability.Plans[0].PlanId, applicability.Plans[0].Name, null,
                    applicability.Reason is { } reason ? [reason] : []);
            case PlanApplicabilityStatus.Conflict:
                return new DailyAssignedBudget(
                    DailyAssignedBudgetStatus.Conflict, null, null, null,
                    [applicability.Reason ?? PlanApplicabilityPolicy.ConflictReason(applicability.Plans.Select(p => p.Name), month)],
                    Blocking: true);
        }

        var assignments = plan.AppliedPlans.First(p => p.PlanId == applicability.Plans[0].PlanId);
        if (assignments.CurrencyId != projection.CurrencyId)
        {
            return new DailyAssignedBudget(
                DailyAssignedBudgetStatus.CurrencyMismatch, assignments.PlanId, assignments.PlanName, null, ["Валюта плана другая"]);
        }

        var items = assignments.Items.Where(i => i.Month == month).ToList();
        if (items.Count == 0)
        {
            return new DailyAssignedBudget(DailyAssignedBudgetStatus.NoAssignments, assignments.PlanId, assignments.PlanName, null, []);
        }

        var reasons = items.Where(i => i.Status is PlanAssignmentStatus.Conflict or PlanAssignmentStatus.NoBudget or PlanAssignmentStatus.RateMissing)
            .Select(i => $"«{i.Name}»: {i.Reason}")
            .ToList();
        // What bounds the everyday spending: valued assignments, and everyday ones overlapping a budget (their own assigned limit
        // still stands; only the forecast takes the budget). A budget link without a limit in the month bounds nothing.
        var bounding = items.Where(i => i.Status == PlanAssignmentStatus.RateMissing
                                        || (i.Status is PlanAssignmentStatus.Ok or PlanAssignmentStatus.Conflict && i.Estimate is not null))
            .ToList();
        if (bounding.Count == 0)
        {
            return new DailyAssignedBudget(DailyAssignedBudgetStatus.NoAssignments, assignments.PlanId, assignments.PlanName, null, reasons);
        }

        var blocking = bounding.Any(i => i.Status == PlanAssignmentStatus.RateMissing);
        var amount = blocking ? (decimal?)null : bounding.Sum(i => i.Estimate!.Value);
        return new DailyAssignedBudget(DailyAssignedBudgetStatus.Applied, assignments.PlanId, assignments.PlanName, amount, reasons, blocking);
    }
}
