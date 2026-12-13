using LupexWallet.SharedKernel;

namespace LupexWallet.Budgeting.Domain;

/// <summary>
/// The explicit choice of the budgets a calendar month uses in the forecast (ADR-0020 §2, R1b): one global set for the month,
/// applied to every scope. Without a selection the month is automatic (<see cref="BudgetSelectionPolicy"/>). The ids are the
/// user's choice as stored: a budget deleted later stays in the set and is reported as missing, never silently replaced.
/// Validation against the budgets of the month (they exist, belong to the month, do not overlap) is done by the caller.
/// </summary>
public sealed class BudgetMonthSelection : AggregateRoot<Guid>
{
    /// <summary>The most budgets one month may select (a month has one budget per currency).</summary>
    public const int MaxBudgets = 100;

    private List<Guid> _budgetIds = [];

    /// <summary>First day of the month.</summary>
    public DateOnly Month { get; private set; }

    public IReadOnlyList<BudgetId> BudgetIds => _budgetIds.Select(id => new BudgetId(id)).ToList();

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private BudgetMonthSelection()
    {
        // EF Core only.
    }

    public static BudgetMonthSelection Create(BudgetMonth month, IReadOnlyCollection<BudgetId> budgetIds)
    {
        var now = DateTimeOffset.UtcNow;
        var selection = new BudgetMonthSelection
        {
            Id = IdFor(month),
            Month = month.FirstDay,
            _budgetIds = Normalize(budgetIds),
            CreatedAt = now,
            UpdatedAt = now,
        };

        selection.Raise(new BudgetMonthSelectionChanged(selection.Id, selection.Month, null, selection.BudgetIds));
        return selection;
    }

    /// <summary>
    /// The id of the choice of a month is derived from the month, so the audit history of a month (entityType
    /// BudgetMonthSelection, entityId = this id) stays one across clearing and choosing again.
    /// </summary>
    public static Guid IdFor(BudgetMonth month)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"lupex:budget-month-selection:{month.Year:D4}-{month.Month:D2}"));
        return new Guid(bytes.AsSpan(0, 16));
    }

    /// <summary>Replaces the set; a no-op raises nothing.</summary>
    public void Replace(IReadOnlyCollection<BudgetId> budgetIds)
    {
        var next = Normalize(budgetIds);
        if (next.SequenceEqual(_budgetIds))
        {
            return;
        }

        var old = BudgetIds;
        _budgetIds = next;
        UpdatedAt = DateTimeOffset.UtcNow;
        Raise(new BudgetMonthSelectionChanged(Id, Month, old, BudgetIds));
    }

    /// <summary>Back to the automatic mode: the row is deleted by the caller.</summary>
    public void MarkAsCleared() => Raise(new BudgetMonthSelectionChanged(Id, Month, BudgetIds, null));

    private static List<Guid> Normalize(IReadOnlyCollection<BudgetId> budgetIds)
    {
        if (budgetIds.Count == 0)
        {
            throw new BudgetSelectionEmptyException();
        }

        if (budgetIds.Count > MaxBudgets)
        {
            throw new BudgetSelectionTooLargeException(MaxBudgets);
        }

        return budgetIds.Select(b => b.Value).Distinct().Order().ToList();
    }
}

/// <summary>How the budgets of a month are chosen for the forecast (ADR-0020 §2).</summary>
public enum BudgetSelectionMode
{
    /// <summary>No explicit choice: every budget of the month.</summary>
    Automatic,

    /// <summary>The user's explicit set.</summary>
    Explicit,
}

/// <summary>Result of the choice for a month.</summary>
public enum BudgetSelectionStatus
{
    /// <summary>No budgets in the month.</summary>
    Empty,

    /// <summary>The chosen budgets limit disjoint categories: all their limits are used.</summary>
    Consistent,

    /// <summary>Two chosen budgets limit the same category: its limits are not summed and not used (partial).</summary>
    Conflict,
}

/// <summary>A budget of the month with the categories it limits.</summary>
public sealed record BudgetSelectionCandidate(BudgetId BudgetId, CurrencyId CurrencyId, IReadOnlyCollection<ExpenseCategoryId> CategoryIds);

/// <summary>
/// The budgets a month uses (ADR-0020 §2): <see cref="EffectiveBudgetIds"/> — chosen and existing; <see cref="ConflictCategoryIds"/>
/// — categories limited by two or more of them (excluded, not summed); <see cref="MissingBudgetIds"/> — explicitly chosen
/// budgets that no longer exist (excluded with a warning); <see cref="NotSelectedBudgetIds"/> — budgets of the month outside
/// an explicit choice.
/// </summary>
public sealed record BudgetSelectionResolution(
    DateOnly Month,
    BudgetSelectionMode Mode,
    BudgetSelectionStatus Status,
    IReadOnlyList<BudgetId> SelectedBudgetIds,
    IReadOnlyList<BudgetId> EffectiveBudgetIds,
    IReadOnlyList<ExpenseCategoryId> ConflictCategoryIds,
    IReadOnlyList<BudgetId> MissingBudgetIds,
    IReadOnlyList<BudgetId> NotSelectedBudgetIds)
{
    /// <summary>Whether the limit of the budget for the category is used by the forecast.</summary>
    public bool Uses(BudgetId budgetId, ExpenseCategoryId categoryId) =>
        EffectiveBudgetIds.Contains(budgetId) && !ConflictCategoryIds.Contains(categoryId);
}

/// <summary>
/// The single rule of budget choice (ADR-0020 §2): one consistent set is used automatically; with overlapping categories the user
/// chooses an explicit consistent set, otherwise the overlapping categories are a conflict (not summed, partial). Pure.
/// </summary>
public static class BudgetSelectionPolicy
{
    public static BudgetSelectionResolution Resolve(
        DateOnly month, IReadOnlyCollection<BudgetSelectionCandidate> budgets, IReadOnlyCollection<BudgetId>? selection)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        var known = budgets.ToDictionary(b => b.BudgetId);
        var mode = selection is null ? BudgetSelectionMode.Automatic : BudgetSelectionMode.Explicit;
        var selected = selection?.Distinct().ToList() ?? [];
        var effective = mode == BudgetSelectionMode.Automatic
            ? budgets.Select(b => b.BudgetId).ToList()
            : selected.Where(known.ContainsKey).ToList();
        var missing = selected.Where(id => !known.ContainsKey(id)).ToList();
        var notSelected = mode == BudgetSelectionMode.Automatic
            ? []
            : budgets.Select(b => b.BudgetId).Where(id => !selected.Contains(id)).ToList();
        var conflicts = Overlaps(effective.Select(id => known[id]));
        var status = budgets.Count == 0 && missing.Count == 0
            ? BudgetSelectionStatus.Empty
            : conflicts.Count > 0 ? BudgetSelectionStatus.Conflict : BudgetSelectionStatus.Consistent;
        return new BudgetSelectionResolution(first, mode, status, selected, effective, conflicts, missing, notSelected);
    }

    /// <summary>Categories limited by two or more of the budgets.</summary>
    public static IReadOnlyList<ExpenseCategoryId> Overlaps(IEnumerable<BudgetSelectionCandidate> budgets) =>
        budgets
            .SelectMany(b => b.CategoryIds.Distinct())
            .GroupBy(c => c)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .OrderBy(c => c.Value)
            .ToList();
}
