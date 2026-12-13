using LupexWallet.SharedKernel;

namespace LupexWallet.Budgeting.Domain;

/// <summary>
/// User dictionary of expense categories (ADR-0010 §5, decision B1): a name plus the operation
/// types with Expense behavior that belong to it. A type belongs to at most one category — a
/// collection invariant checked by the application layer and a unique index. Lifecycle follows
/// ADR-0002 §4: deactivate anytime, delete only when no budget uses it.
/// <para>
/// The member set is a plain collection of <see cref="OperationTypeId"/> in the domain (issue #46, Р10).
/// <see cref="ExpenseCategoryMember"/> is only how the set is stored (rows of
/// <c>budgeting.expense_category_operation_types</c>, key (category, type)); it is not part of the public model.
/// </para>
/// </summary>
public sealed class ExpenseCategory : AggregateRoot<ExpenseCategoryId>
{
    public const int NameMaxLength = 200;

    /// <summary>Name of the field that stores the member rows (for the EF Core mapping and queries).</summary>
    public const string MembersField = nameof(_members);

    /// <summary>Storage of the member set (EF Core field-only navigation); kept as rows so the set is changed by diff.</summary>
    private readonly List<ExpenseCategoryMember> _members = [];

    public string Name { get; private set; } = null!;
    public bool IsActive { get; private set; }

    /// <summary>
    /// The category is a necessary expense (ADR-0020 §2, §4, R1b): the residual estimate of its limits joins the mandatory
    /// trajectory of the forecast; otherwise (default) the limits are discretionary and only in the ordinary expense forecast.
    /// Applies to every month — a budget references the category, the flag is not copied into budgets.
    /// </summary>
    public bool IsNecessary { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Operation types of the category, enumerated in a stable order (by id).</summary>
    public IReadOnlySet<OperationTypeId> OperationTypeIds =>
        new SortedSet<OperationTypeId>(_members.Select(m => m.OperationTypeId), OperationTypeIdComparer);

    private static readonly IComparer<OperationTypeId> OperationTypeIdComparer =
        Comparer<OperationTypeId>.Create((x, y) => x.Value.CompareTo(y.Value));

    public bool Contains(OperationTypeId operationTypeId) => _members.Exists(m => m.OperationTypeId == operationTypeId);

    private ExpenseCategory()
    {
        // EF Core only.
    }

    public static ExpenseCategory Create(
        ExpenseCategoryId id, string name, IEnumerable<OperationTypeId> operationTypeIds, bool isNecessary = false)
    {
        var now = DateTimeOffset.UtcNow;
        var category = new ExpenseCategory
        {
            Id = id,
            Name = NormalizeName(name),
            IsActive = true,
            IsNecessary = isNecessary,
            CreatedAt = now,
            UpdatedAt = now,
        };

        foreach (var typeId in operationTypeIds.Distinct())
        {
            category._members.Add(new ExpenseCategoryMember(typeId));
        }

        category.Raise(new ExpenseCategoryCreated(id, category.OperationTypeIds.ToList()));
        return category;
    }

    /// <summary>Renames, replaces the member set and/or changes the necessary flag; null leaves the part unchanged. No-op raises nothing.</summary>
    public void Update(string? name, IEnumerable<OperationTypeId>? operationTypeIds, bool? isNecessary = null)
    {
        var necessaryChanged = isNecessary is { } necessary && necessary != IsNecessary;
        if (necessaryChanged)
        {
            IsNecessary = isNecessary!.Value;
        }

        var nameChanged = false;
        if (name is not null)
        {
            var normalized = NormalizeName(name);
            nameChanged = normalized != Name;
            Name = normalized;
        }

        IReadOnlyList<OperationTypeId>? oldIds = null;
        IReadOnlyList<OperationTypeId>? newIds = null;
        if (operationTypeIds is not null)
        {
            var target = operationTypeIds.ToHashSet();
            var current = _members.Select(m => m.OperationTypeId).ToHashSet();
            if (!target.SetEquals(current))
            {
                oldIds = OperationTypeIds.ToList();
                // Diff instead of clear+add: re-adding the same key would collide in the ChangeTracker.
                _members.RemoveAll(m => !target.Contains(m.OperationTypeId));
                foreach (var typeId in target.Where(t => !current.Contains(t)))
                {
                    _members.Add(new ExpenseCategoryMember(typeId));
                }

                newIds = OperationTypeIds.ToList();
            }
        }

        if (!nameChanged && oldIds is null && !necessaryChanged)
        {
            return;
        }

        UpdatedAt = DateTimeOffset.UtcNow;
        Raise(new ExpenseCategoryUpdated(Id, oldIds, newIds));
    }

    public void Deactivate()
    {
        if (!IsActive)
        {
            return;
        }

        IsActive = false;
        UpdatedAt = DateTimeOffset.UtcNow;
        Raise(new ExpenseCategoryDeactivated(Id));
    }

    public void EnsureCanBeDeleted(bool isUsedByBudget)
    {
        if (isUsedByBudget)
        {
            throw new ExpenseCategoryInUseException(Name);
        }
    }

    public void MarkAsDeleted() => Raise(new ExpenseCategoryDeleted(Id, OperationTypeIds.ToList()));

    private static string NormalizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ExpenseCategoryNameRequiredException();
        }

        var trimmed = name.Trim();
        if (trimmed.Length > NameMaxLength)
        {
            throw new ExpenseCategoryNameTooLongException(NameMaxLength);
        }

        return trimmed;
    }
}

/// <summary>
/// Persistence detail of <see cref="ExpenseCategory"/>: one row of its member set (issue #46, Р10). Has no identity of
/// its own — the key is (category, operation type); the domain works with <see cref="ExpenseCategory.OperationTypeIds"/>.
/// </summary>
public sealed class ExpenseCategoryMember
{
    public OperationTypeId OperationTypeId { get; private set; }

    private ExpenseCategoryMember()
    {
        // EF Core only.
    }

    internal ExpenseCategoryMember(OperationTypeId operationTypeId) => OperationTypeId = operationTypeId;
}
