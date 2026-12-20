using LupexWallet.Budgeting.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Budgeting.Application;

/// <summary>
/// Курс от валюты операции к валюте бюджета на дату операции (или ближайший более ранний); null — курса нет.
/// </summary>
public delegate Task<AppliedRateDto?> BudgetRateResolver(CurrencyId from, CurrencyId to, DateOnly date, CancellationToken cancellationToken);

/// <summary>Причина исключения операции без курса (текст для пользователя).</summary>
public delegate Task<string> BudgetNoRateReason(CurrencyId from, CurrencyId to, DateOnly date, CancellationToken cancellationToken);

/// <summary>
/// Общая политика исполнения бюджета (ADR-0010 §5, B8; ADR-0017 §8): одна и та же для
/// <see cref="GetBudgetExecutionQuery"/> и порта <see cref="IBudgetAnalyticsSource"/>. По каждой категории с лимитом —
/// сумма неудалённых расходов её типов операций с датой в месяце бюджета, во всех кошельках. Категория расхода
/// определяется единым разрешением по веткам дерева (<see cref="ExpenseCategoryMembershipMap.CategoryOf"/>, ADR-0010 §5, #141)
/// <b>до</b> проверки лимита: тип категории без лимита в этом бюджете — «Без бюджета», даже если у родительской ветки
/// лимит есть. Расход — транзакция вида
/// <see cref="OperationKind.Expense"/> (ADR-0014 §4); считается сумма транзакции в её валюте (добор на других счетах
/// не добавляется), другая валюта — по историческому курсу на дату операции или ближайшему более раннему (ADR-0004 §8);
/// без курса операция исключается с причиной (ADR-0004 §9). Факты вне месяца бюджета пропускаются, поэтому можно
/// передать факты нескольких месяцев сразу. Курсы запрашиваются один раз на пару (валюта, дата) в порядке дат операций.
/// </summary>
public static class BudgetExecutionPolicy
{
    public static async Task<BudgetExecutionDto> EvaluateAsync(
        Budget budget,
        ExpenseCategoryMembershipMap membership,
        IEnumerable<OperationFact> facts,
        BudgetRateResolver findRate,
        BudgetNoRateReason noRateReason,
        string rateSource,
        CancellationToken cancellationToken)
    {
        var month = budget.BudgetMonth;
        var limitedCategoryIds = budget.Limits.Select(l => l.ExpenseCategoryId).ToHashSet();

        var rates = new Dictionary<(CurrencyId, DateOnly), AppliedRateDto?>();
        var actualByCategory = limitedCategoryIds.ToDictionary(id => id, _ => 0m);
        var unbudgeted = 0m;
        var excluded = new List<ExcludedOperationDto>();

        foreach (var fact in facts
                     .Where(f => f.OperationDate >= month.FirstDay && f.OperationDate <= month.LastDay)
                     .OrderBy(f => f.OperationDate))
        {
            if (fact.IsDeleted || fact.Kind != OperationKind.Expense || fact.OperationTypeId is not { } typeId)
            {
                continue;
            }

            decimal amount;
            if (fact.CurrencyId == budget.CurrencyId)
            {
                amount = fact.Amount;
            }
            else
            {
                var key = (fact.CurrencyId, fact.OperationDate);
                if (!rates.TryGetValue(key, out var rate))
                {
                    rate = await findRate(fact.CurrencyId, budget.CurrencyId, fact.OperationDate, cancellationToken);
                    rates[key] = rate;
                }

                if (rate is null)
                {
                    excluded.Add(new ExcludedOperationDto(
                        fact.OperationId.Value, fact.CurrencyId.Value, fact.OperationDate, fact.Amount,
                        await noRateReason(fact.CurrencyId, budget.CurrencyId, fact.OperationDate, cancellationToken)));
                    continue;
                }

                amount = fact.Amount * rate.Rate;
            }

            if (membership.CategoryOf(typeId) is { } categoryId && limitedCategoryIds.Contains(categoryId))
            {
                actualByCategory[categoryId] += amount;
            }
            else
            {
                unbudgeted += amount;
            }
        }

        var categoryById = membership.Categories.ToDictionary(c => c.Id);
        var rows = budget.Limits
            .Select(limit =>
            {
                var category = categoryById.GetValueOrDefault(limit.ExpenseCategoryId);
                var actual = actualByCategory[limit.ExpenseCategoryId];
                var remaining = limit.Limit - actual;
                return new CategoryExecutionDto(
                    limit.ExpenseCategoryId.Value,
                    category?.Name ?? string.Empty,
                    category?.IsActive ?? false,
                    limit.Limit,
                    actual,
                    remaining,
                    remaining < 0);
            })
            .OrderBy(r => r.Name, StringComparer.CurrentCulture)
            .ToList();

        var totalLimit = rows.Sum(r => r.Limit);
        var totalBudgetedActual = rows.Sum(r => r.Actual);

        return new BudgetExecutionDto(
            budget.Id.Value,
            month.ToString(),
            budget.CurrencyId.Value,
            rows,
            unbudgeted,
            totalLimit,
            totalBudgetedActual,
            totalLimit - totalBudgetedActual,
            totalBudgetedActual + unbudgeted,
            rateSource,
            rates.Values.OfType<AppliedRateDto>().OrderBy(r => r.OperationDate).ThenBy(r => r.FromCurrencyId).ToList(),
            excluded);
    }
}
