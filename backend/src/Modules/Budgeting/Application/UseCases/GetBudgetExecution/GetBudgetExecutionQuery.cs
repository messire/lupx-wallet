using LupexWallet.Budgeting.Domain;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Operations.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Budgeting.Application;

public sealed record CategoryExecutionDto(
    Guid ExpenseCategoryId, string Name, bool IsActive, decimal Limit, decimal Actual, decimal Remaining, bool IsOverspent);

/// <param name="Rate">Applied multiplier from <paramref name="FromCurrencyId"/> to the budget currency.</param>
/// <param name="IsFallback">No rate on the operation date; the closest earlier one was used.</param>
public sealed record AppliedRateDto(Guid FromCurrencyId, DateOnly OperationDate, DateOnly RateDate, decimal Rate, bool IsFallback);

/// <summary>An expense left out of the execution because no rate to the budget currency is known on or before its date.</summary>
public sealed record ExcludedOperationDto(Guid OperationId, Guid CurrencyId, DateOnly OperationDate, decimal Amount, string Reason);

/// <param name="UnbudgetedActual">"Без бюджета": expenses whose type is in no category with a limit in this budget.</param>
/// <param name="TotalBudgetedActual">Sum of <see cref="CategoryExecutionDto.Actual"/>.</param>
/// <param name="TotalActual">All counted expenses of the month: budgeted plus unbudgeted.</param>
public sealed record BudgetExecutionDto(
    Guid BudgetId,
    string Month,
    Guid CurrencyId,
    IReadOnlyList<CategoryExecutionDto> Categories,
    decimal UnbudgetedActual,
    decimal TotalLimit,
    decimal TotalBudgetedActual,
    decimal TotalRemaining,
    decimal TotalActual,
    string RateSource,
    IReadOnlyList<AppliedRateDto> AppliedRates,
    IReadOnlyList<ExcludedOperationDto> ExcludedOperations);

/// <summary>
/// Budget execution (ADR-0010 §5, B8): per limited category the sum of non-deleted expenses of its
/// operation types (resolved by branches of the tree, ADR-0010 §5, #141) dated within the month, across all wallets. An expense is a transaction of kind
/// <see cref="OperationKind.Expense"/> (ADR-0014 §4): transfers, delta adjustments and stated-balance corrections
/// are never expenses, whatever the sign of their postings. The amount counted is the transaction amount in its
/// own currency (spill postings on other accounts are not added again). Another currency is converted by the
/// historical rate on the operation date, or the closest earlier one (ADR-0004 §8). Without any such
/// rate the operation is excluded and listed with a reason — the same rule as the total amount
/// (ADR-0004 §9). Null when the budget does not exist.
/// </summary>
public sealed record GetBudgetExecutionQuery(Guid BudgetId) : IRequest<BudgetExecutionDto?>, IQuery<BudgetExecutionDto?>;

public sealed class GetBudgetExecutionQueryHandler(
    IBudgetRepository budgetRepository,
    ExpenseCategoryMembershipReader membershipReader,
    IOperationFactsLookup operationFacts,
    IExchangeRateLookup exchangeRateLookup,
    ICurrencyLookup currencyLookup) : IRequestHandler<GetBudgetExecutionQuery, BudgetExecutionDto?>
{
    /// <summary>The only rate source of the application (ADR-0004 §1).</summary>
    public const string RateSourceName = "Frankfurter";

    public async Task<BudgetExecutionDto?> Handle(GetBudgetExecutionQuery request, CancellationToken cancellationToken)
    {
        var budget = await budgetRepository.GetByIdAsync(new BudgetId(request.BudgetId), cancellationToken);
        if (budget is null)
        {
            return null;
        }

        var membership = await membershipReader.ReadAsync(cancellationToken);
        var month = budget.BudgetMonth;
        var facts = await operationFacts.ListInRangeAsync(month.FirstDay, month.LastDay, cancellationToken);

        // Общая политика исполнения (ADR-0017 §8) — та же, что у порта IBudgetAnalyticsSource.
        return await BudgetExecutionPolicy.EvaluateAsync(
            budget, membership, facts, FindRateAsync, NoRateReasonAsync, RateSourceName, cancellationToken);
    }

    /// <summary>
    /// The rate history holds pairs "currency → primary currency" (ADR-0004 §9), so a budget in a
    /// non-primary currency finds an expense in the primary one only through the inverse pair.
    /// </summary>
    private async Task<AppliedRateDto?> FindRateAsync(CurrencyId from, CurrencyId to, DateOnly date, CancellationToken cancellationToken)
    {
        var direct = await exchangeRateLookup.GetHistoricalRateAsync(from, to, date, cancellationToken);
        if (direct is { } d && d.Rate > 0)
        {
            return new AppliedRateDto(from.Value, date, d.RatesAsOfDate, d.Rate, d.RatesAsOfDate < date);
        }

        var inverse = await exchangeRateLookup.GetHistoricalRateAsync(to, from, date, cancellationToken);
        if (inverse is { } i && i.Rate > 0)
        {
            return new AppliedRateDto(from.Value, date, i.RatesAsOfDate, 1m / i.Rate, i.RatesAsOfDate < date);
        }

        return null;
    }

    private async Task<string> NoRateReasonAsync(CurrencyId from, CurrencyId to, DateOnly date, CancellationToken cancellationToken)
    {
        var fromCode = (await currencyLookup.GetAsync(from, cancellationToken))?.Code ?? from.Value.ToString();
        var toCode = (await currencyLookup.GetAsync(to, cancellationToken))?.Code ?? to.Value.ToString();
        return $"Курс валюты {fromCode} к {toCode} на дату {date:yyyy-MM-dd} недоступен.";
    }
}
