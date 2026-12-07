using LupexWallet.SharedKernel;

namespace LupexWallet.Budgeting.Application;

/// <summary>
/// Read-only порт Budgeting для Reporting (ADR-0017 §8, §13; ADR-0001 §2, способ 3 — порт объявляет владелец данных):
/// исполнение бюджетов месяцев периода в форме GET /budgets/{id}/execution (общая политика
/// <see cref="BudgetExecutionPolicy"/>) и членство типов операций в категориях расходов — для оценки ещё ожидаемых
/// расходов по бюджетам в финансовом плане. Пакетное чтение: число запросов не зависит от числа бюджетов и операций.
/// </summary>
public interface IBudgetAnalyticsSource
{
    /// <summary>
    /// Исполнение каждого бюджета месяцев [<paramref name="fromMonth"/>; <paramref name="toMonth"/>] (берутся месяцы
    /// дат, день не важен), по месяцу, затем по времени создания бюджета. Значения — те же, что у
    /// GET /budgets/{id}/execution на момент чтения.
    /// </summary>
    Task<IReadOnlyList<BudgetMonthExecution>> ListMonthExecutionsAsync(
        DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken);

    /// <summary>Все категории расходов (активные и неактивные) с их типами операций.</summary>
    Task<IReadOnlyList<ExpenseCategoryMembership>> ListCategoryMembershipAsync(CancellationToken cancellationToken);
}

/// <param name="Month">Первый день месяца бюджета.</param>
/// <param name="Execution">Исполнение — как ответ GET /budgets/{id}/execution (лимит, факт по историческому курсу в
/// валюте бюджета, остаток, без бюджета, исключённые операции без курса).</param>
public sealed record BudgetMonthExecution(BudgetId BudgetId, DateOnly Month, CurrencyId CurrencyId, BudgetExecutionDto Execution);

/// <summary>Категория расходов и её типы операций (ExpenseCategory → OperationTypeId).</summary>
public sealed record ExpenseCategoryMembership(
    ExpenseCategoryId ExpenseCategoryId, string Name, bool IsActive, IReadOnlyList<OperationTypeId> OperationTypeIds);
