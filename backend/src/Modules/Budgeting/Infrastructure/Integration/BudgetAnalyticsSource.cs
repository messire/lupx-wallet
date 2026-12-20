using LupexWallet.Budgeting.Application;
using LupexWallet.Budgeting.Domain;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Operations.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Budgeting.Infrastructure;

/// <summary>
/// Реализация порта <see cref="IBudgetAnalyticsSource"/> (ADR-0017 §8): фиксированное число запросов — бюджеты
/// диапазона, категории, факты всего диапазона одним запросом и пакет исторических курсов на каждую пару валют
/// (прямую и обратную, как <see cref="GetBudgetExecutionQueryHandler"/>). Исполнение считает общая
/// <see cref="BudgetExecutionPolicy"/>, поэтому значения совпадают с GET /budgets/{id}/execution.
/// Чтения строго последовательны (снимок запроса — одно соединение, ADR-0017 §9).
/// </summary>
public sealed class BudgetAnalyticsSource(
    IBudgetRepository budgetRepository,
    IBudgetMonthSelectionRepository selectionRepository,
    ExpenseCategoryMembershipReader membershipReader,
    IOperationFactsLookup operationFacts,
    IExchangeRateLookup exchangeRateLookup,
    ICurrencyLookup currencyLookup) : IBudgetAnalyticsSource
{
    public async Task<IReadOnlyList<BudgetMonthExecution>> ListMonthExecutionsAsync(
        DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken)
    {
        var first = new DateOnly(fromMonth.Year, fromMonth.Month, 1);
        var last = new DateOnly(toMonth.Year, toMonth.Month, 1);
        if (first > last)
        {
            return [];
        }

        var budgets = await budgetRepository.ListByMonthRangeAsync(first, last, cancellationToken);
        if (budgets.Count == 0)
        {
            return [];
        }

        var membership = await membershipReader.ReadAsync(cancellationToken);
        var facts = await operationFacts.ListInRangeAsync(first, last.AddMonths(1).AddDays(-1), cancellationToken);
        var factsByMonth = facts.ToLookup(f => new DateOnly(f.OperationDate.Year, f.OperationDate.Month, 1));

        // Пары (валюта операции → валюта бюджета) с диапазоном дат. Нужны прямой и обратный курс, поэтому диапазоны
        // объединяются по паре в обоих направлениях: один пакет курсов на направление.
        var needed = budgets
            .SelectMany(b => factsByMonth[b.Month]
                .Where(f => !f.IsDeleted && f.Kind == OperationKind.Expense && f.OperationTypeId is not null && f.CurrencyId != b.CurrencyId)
                .SelectMany(f => new[] { (From: f.CurrencyId, To: b.CurrencyId, f.OperationDate), (From: b.CurrencyId, To: f.CurrencyId, f.OperationDate) }))
            .GroupBy(x => (x.From, x.To))
            .ToDictionary(g => g.Key, g => (Min: g.Min(x => x.OperationDate), Max: g.Max(x => x.OperationDate)));
        var history = new Dictionary<(CurrencyId, CurrencyId), IReadOnlyDictionary<DateOnly, (decimal Rate, DateOnly RatesAsOfDate)>>();
        foreach (var ((from, to), range) in needed)
        {
            history[(from, to)] = await exchangeRateLookup.GetHistoricalRatesAsync(from, to, range.Min, range.Max, cancellationToken);
        }

        Task<AppliedRateDto?> FindRate(CurrencyId from, CurrencyId to, DateOnly date, CancellationToken _)
        {
            // То же правило, что у обработчика: прямой курс, иначе обратный (история хранит пары «валюта → основная»).
            if (history[(from, to)].TryGetValue(date, out var d) && d.Rate > 0)
            {
                return Task.FromResult<AppliedRateDto?>(new AppliedRateDto(from.Value, date, d.RatesAsOfDate, d.Rate, d.RatesAsOfDate < date));
            }

            if (history[(to, from)].TryGetValue(date, out var i) && i.Rate > 0)
            {
                return Task.FromResult<AppliedRateDto?>(new AppliedRateDto(from.Value, date, i.RatesAsOfDate, 1m / i.Rate, i.RatesAsOfDate < date));
            }

            return Task.FromResult<AppliedRateDto?>(null);
        }

        var codes = new Dictionary<CurrencyId, string>();

        async Task<string> CodeAsync(CurrencyId id, CancellationToken ct)
        {
            if (!codes.TryGetValue(id, out var code))
            {
                code = (await currencyLookup.GetAsync(id, ct))?.Code ?? id.Value.ToString();
                codes[id] = code;
            }

            return code;
        }

        async Task<string> NoRateReason(CurrencyId from, CurrencyId to, DateOnly date, CancellationToken ct) =>
            $"Курс валюты {await CodeAsync(from, ct)} к {await CodeAsync(to, ct)} на дату {date:yyyy-MM-dd} недоступен.";

        var result = new List<BudgetMonthExecution>(budgets.Count);
        foreach (var budget in budgets)
        {
            var execution = await BudgetExecutionPolicy.EvaluateAsync(
                budget, membership, factsByMonth[budget.Month], FindRate, NoRateReason,
                GetBudgetExecutionQueryHandler.RateSourceName, cancellationToken);
            result.Add(new BudgetMonthExecution(budget.Id, budget.Month, budget.CurrencyId, execution));
        }

        return result;
    }

    public async Task<IReadOnlyList<ExpenseCategoryMembership>> ListCategoryMembershipAsync(CancellationToken cancellationToken)
    {
        // ADR-0010 §5, #141: the coverage by branches of the current tree, the same resolution as the budget execution.
        var membership = await membershipReader.ReadAsync(cancellationToken);
        return membership.Categories
            .OrderBy(c => c.Name, StringComparer.CurrentCulture)
            .Select(c => new ExpenseCategoryMembership(c.Id, c.Name, c.IsActive, membership.CoveredTypesOf(c.Id).ToList())
            {
                IsNecessary = c.IsNecessary,
                SelectedOperationTypeIds = membership.SelectedNodesOf(c.Id),
            })
            .ToList();
    }

    public async Task<IReadOnlyList<BudgetMonthSelectionView>> ListMonthSelectionsAsync(
        DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken)
    {
        var first = new DateOnly(fromMonth.Year, fromMonth.Month, 1);
        var last = new DateOnly(toMonth.Year, toMonth.Month, 1);
        if (first > last)
        {
            return [];
        }

        // Always two queries, whatever the data (the number of queries of the financial plan does not depend on it).
        var budgets = (await budgetRepository.ListByMonthRangeAsync(first, last, cancellationToken)).ToLookup(b => b.Month);
        var selections = (await selectionRepository.ListByMonthRangeAsync(first, last, cancellationToken)).ToDictionary(s => s.Month);
        return budgets.Select(g => g.Key)
            .Concat(selections.Keys)
            .Distinct()
            .Order()
            .Select(month => BudgetSelectionPolicy.Resolve(
                month,
                budgets[month].Select(BudgetSelectionReader.ToCandidate).ToList(),
                selections.TryGetValue(month, out var selection) ? selection.BudgetIds : null))
            .Select(r => new BudgetMonthSelectionView(
                r.Month, r.Mode == BudgetSelectionMode.Explicit, r.EffectiveBudgetIds, r.ConflictCategoryIds, r.MissingBudgetIds))
            .ToList();
    }
}
