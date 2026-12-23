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

    /// <summary>
    /// Все категории расходов (активные и неактивные) с их типами операций и признаком «необходимая». Типы — охват
    /// категории по веткам актуального дерева (ADR-0010 §5, #141, <see cref="ExpenseCategoryMembershipResolver"/>): выбранные узлы
    /// и все их потомки, кроме подветок, явно назначенных другим категориям; не зависит от лимитов бюджетов. Каждый тип —
    /// не более чем в одной категории, поэтому наборы категорий не пересекаются.
    /// </summary>
    Task<IReadOnlyList<ExpenseCategoryMembership>> ListCategoryMembershipAsync(CancellationToken cancellationToken);

    /// <summary>
    /// R1b (ADR-0020 §2): выбор бюджетов каждого месяца [<paramref name="fromMonth"/>; <paramref name="toMonth"/>], у которого
    /// есть бюджеты или явный выбор — по общей политике <see cref="Domain.BudgetSelectionPolicy"/>, как GET /budget-selections/{month}.
    /// </summary>
    Task<IReadOnlyList<BudgetMonthSelectionView>> ListMonthSelectionsAsync(
        DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken);
}

/// <summary>
/// Выбор бюджетов месяца (R1b, ADR-0020 §2): используемые бюджеты, категории с пересечением (не суммируются, partial) и
/// явно выбранные, но удалённые бюджеты (исключаются с предупреждением).
/// </summary>
/// <param name="Month">Первый день месяца.</param>
/// <param name="IsExplicit">Набор выбран пользователем; иначе — все бюджеты месяца.</param>
public sealed record BudgetMonthSelectionView(
    DateOnly Month,
    bool IsExplicit,
    IReadOnlyList<BudgetId> EffectiveBudgetIds,
    IReadOnlyList<ExpenseCategoryId> ConflictCategoryIds,
    IReadOnlyList<BudgetId> MissingBudgetIds);

/// <param name="Month">Первый день месяца бюджета.</param>
/// <param name="Execution">Исполнение — как ответ GET /budgets/{id}/execution (лимит, факт по историческому курсу в
/// валюте бюджета, остаток, без бюджета, исключённые операции без курса).</param>
public sealed record BudgetMonthExecution(BudgetId BudgetId, DateOnly Month, CurrencyId CurrencyId, BudgetExecutionDto Execution);

/// <summary>Категория расходов и её типы операций (ExpenseCategory → OperationTypeId).</summary>
/// <param name="OperationTypeIds">Охват категории по дереву (ADR-0010 §5, #141): все типы, которые ей принадлежат, в порядке ID.</param>
public sealed record ExpenseCategoryMembership(
    ExpenseCategoryId ExpenseCategoryId, string Name, bool IsActive, IReadOnlyList<OperationTypeId> OperationTypeIds)
{
    /// <summary>ADR-0010 §5, #141: минимальный набор выбранных узлов дерева (то, что показывает редактор категории).</summary>
    public IReadOnlyList<OperationTypeId> SelectedOperationTypeIds { get; init; } = [];

    /// <summary>R1b (ADR-0020 §2): необходимая категория — остаточная оценка её лимитов входит в обязательную траекторию.</summary>
    public bool IsNecessary { get; init; }
}
