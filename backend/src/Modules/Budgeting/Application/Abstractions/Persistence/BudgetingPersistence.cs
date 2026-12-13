using LupexWallet.Budgeting.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Budgeting.Application;

public sealed record PageResult<T>(IReadOnlyList<T> Items, bool HasMore);

public interface IExpenseCategoryRepository
{
    void Add(ExpenseCategory category);
    void Remove(ExpenseCategory category);
    Task<ExpenseCategory?> GetByIdAsync(ExpenseCategoryId id, CancellationToken cancellationToken);

    /// <summary>All categories (active and inactive) with members — the dictionary is small.</summary>
    Task<IReadOnlyList<ExpenseCategory>> GetAllAsync(CancellationToken cancellationToken);

    Task<bool> ActiveNameExistsAsync(string name, ExpenseCategoryId? exceptId, CancellationToken cancellationToken);

    Task<PageResult<ExpenseCategory>> ListAsync(bool includeInactive, CategoryCursor? afterCursor, int limit, CancellationToken cancellationToken);
}

public interface IBudgetRepository
{
    void Add(Budget budget);
    void Remove(Budget budget);
    Task<Budget?> GetByIdAsync(BudgetId id, CancellationToken cancellationToken);
    Task<bool> ExistsAsync(DateOnly month, CurrencyId currencyId, CancellationToken cancellationToken);
    Task<bool> AnyUsesCategoryAsync(ExpenseCategoryId categoryId, CancellationToken cancellationToken);

    /// <summary>Ordered by month descending, then creation time.</summary>
    Task<PageResult<Budget>> ListAsync(DateOnly? month, BudgetCursor? afterCursor, int limit, CancellationToken cancellationToken);

    /// <summary>Бюджеты месяцев [fromMonth; toMonth] (первые дни месяцев) с лимитами, по месяцу и времени создания; только чтение.</summary>
    Task<IReadOnlyList<Budget>> ListByMonthRangeAsync(DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken);
}

/// <summary>Explicit budget choices of months (ADR-0020 §2, R1b): at most one per month.</summary>
public interface IBudgetMonthSelectionRepository
{
    void Add(BudgetMonthSelection selection);
    void Remove(BudgetMonthSelection selection);

    /// <summary>The selection of the month, locked until the transaction ends; null — automatic mode.</summary>
    Task<BudgetMonthSelection?> GetForUpdateAsync(DateOnly month, CancellationToken cancellationToken);

    /// <summary>Selections of the months [fromMonth; toMonth] (first days), read only.</summary>
    Task<IReadOnlyList<BudgetMonthSelection>> ListByMonthRangeAsync(DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken);
}

public interface IBudgetingUnitOfWork
{
    /// <summary>Translates unique-index violations into domain conflicts.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
