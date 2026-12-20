using LupexWallet.Budgeting.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Budgeting.Application;

/// <summary>
/// Единое разрешение принадлежности типов расхода бюджетным категориям по веткам дерева (ADR-0010 §5, issue #141).
/// Категория хранит <b>выбранные узлы</b> (<see cref="ExpenseCategory.OperationTypeIds"/>); тип принадлежит категории
/// ближайшего явно назначенного узла среди самого типа и его предков по <b>актуальному</b> дереву: выбор узла охватывает
/// его и всех потомков любой глубины, а более конкретное назначение другой категории побеждает для всей своей подветки.
/// Каждый тип принадлежит не более чем одной категории, поэтому каждый расход засчитывается ровно один раз. Лимит месяца
/// здесь не участвует: принадлежность определяется до проверки лимита (исключение без лимита уходит в «Без бюджета», а не
/// родителю). Учитываются все категории — активные и деактивированные — и все узлы дерева, включая архивные.
/// <para>
/// Это единственное место расчёта: исполнение бюджета (<see cref="BudgetExecutionPolicy"/>), порт аналитики
/// (<see cref="IBudgetAnalyticsSource.ListCategoryMembershipAsync"/> — для Reporting и Planning), бюджетная принадлежность
/// типа для ReferenceData и нормализация выбора (<see cref="NormalizeSelection"/>) читают его через
/// <see cref="ExpenseCategoryMembershipReader"/>.
/// </para>
/// </summary>
public static class ExpenseCategoryMembershipResolver
{
    /// <summary>Разрешает принадлежность всех типов дерева <paramref name="tree"/> категориям <paramref name="categories"/>.</summary>
    public static ExpenseCategoryMembershipMap Resolve(
        IReadOnlyList<ExpenseCategory> categories, IReadOnlyCollection<OperationTypeTreeNode> tree)
    {
        var explicitOwners = new Dictionary<OperationTypeId, ExpenseCategoryId>();
        foreach (var category in categories)
        {
            foreach (var typeId in category.OperationTypeIds)
            {
                // A node is assigned to one category at most (unique index); a broken duplicate keeps the first owner.
                explicitOwners.TryAdd(typeId, category.Id);
            }
        }

        return new ExpenseCategoryMembershipMap(categories, explicitOwners, ParentsOf(tree));
    }

    /// <summary>
    /// Минимальный набор выбранных узлов категории <paramref name="categoryId"/> (входные данные API, ADR-0010 §5, #141): узел
    /// отбрасывается, если ближайший явно назначенный строгий предок — узел этой же категории (выбран родитель — потомок
    /// не нужен). Назначения других категорий (<paramref name="otherOwners"/>) учитываются: выбор подветки внутри чужого
    /// исключения остаётся. Повторы убираются; порядок — порядок первого появления.
    /// </summary>
    public static IReadOnlyList<OperationTypeId> NormalizeSelection(
        ExpenseCategoryId categoryId,
        IReadOnlyCollection<OperationTypeId> selection,
        IReadOnlyDictionary<OperationTypeId, ExpenseCategoryId> otherOwners,
        IReadOnlyCollection<OperationTypeTreeNode> tree)
    {
        var owners = new Dictionary<OperationTypeId, ExpenseCategoryId>(otherOwners);
        var distinct = selection.Distinct().ToList();
        foreach (var typeId in distinct)
        {
            owners[typeId] = categoryId;
        }

        var parents = ParentsOf(tree);
        return distinct.Where(typeId => NearestOwner(parents, owners, typeId, includeSelf: false) != categoryId).ToList();
    }

    private static Dictionary<OperationTypeId, OperationTypeId?> ParentsOf(IReadOnlyCollection<OperationTypeTreeNode> tree)
    {
        var parents = new Dictionary<OperationTypeId, OperationTypeId?>(tree.Count);
        foreach (var node in tree)
        {
            parents[node.Id] = node.ParentId;
        }

        return parents;
    }

    /// <summary>Category of the nearest explicitly assigned node among the type (optionally) and its ancestors.</summary>
    internal static ExpenseCategoryId? NearestOwner(
        IReadOnlyDictionary<OperationTypeId, OperationTypeId?> parents,
        IReadOnlyDictionary<OperationTypeId, ExpenseCategoryId> owners,
        OperationTypeId typeId,
        bool includeSelf)
    {
        if (includeSelf && owners.TryGetValue(typeId, out var own))
        {
            return own;
        }

        var seen = new HashSet<OperationTypeId> { typeId };
        var current = parents.GetValueOrDefault(typeId);
        while (current is { } node && seen.Add(node))
        {
            if (owners.TryGetValue(node, out var owner))
            {
                return owner;
            }

            current = parents.GetValueOrDefault(node);
        }

        return null;
    }
}

/// <summary>
/// Результат <see cref="ExpenseCategoryMembershipResolver.Resolve"/>: категории, принадлежность каждого типа и охват
/// каждой категории по актуальному дереву (ADR-0010 §5, #141). Неизменяемый снимок на момент чтения.
/// </summary>
public sealed class ExpenseCategoryMembershipMap
{
    private readonly IReadOnlyDictionary<OperationTypeId, ExpenseCategoryId> _explicitOwners;
    private readonly IReadOnlyDictionary<OperationTypeId, OperationTypeId?> _parents;
    private readonly Dictionary<OperationTypeId, ExpenseCategoryId?> _resolved = new();
    private readonly Dictionary<ExpenseCategoryId, IReadOnlySet<OperationTypeId>> _covered;
    private readonly Dictionary<ExpenseCategoryId, IReadOnlyList<OperationTypeId>> _selected;

    internal ExpenseCategoryMembershipMap(
        IReadOnlyList<ExpenseCategory> categories,
        IReadOnlyDictionary<OperationTypeId, ExpenseCategoryId> explicitOwners,
        IReadOnlyDictionary<OperationTypeId, OperationTypeId?> parents)
    {
        Categories = categories;
        _explicitOwners = explicitOwners;
        _parents = parents;

        var covered = categories.ToDictionary(c => c.Id, _ => new SortedSet<OperationTypeId>(IdComparer));
        foreach (var typeId in parents.Keys.Concat(explicitOwners.Keys).Distinct())
        {
            if (CategoryOf(typeId) is { } owner && covered.TryGetValue(owner, out var set))
            {
                set.Add(typeId);
            }
        }

        _covered = covered.ToDictionary(x => x.Key, x => (IReadOnlySet<OperationTypeId>)x.Value);
        _selected = categories.ToDictionary(
            c => c.Id,
            c => (IReadOnlyList<OperationTypeId>)c.OperationTypeIds
                .Where(t => ExpenseCategoryMembershipResolver.NearestOwner(_parents, _explicitOwners, t, includeSelf: false) != c.Id)
                .ToList());
    }

    /// <summary>Все категории (активные и деактивированные), как прочитаны.</summary>
    public IReadOnlyList<ExpenseCategory> Categories { get; }

    /// <summary>Явные назначения узлов: узел → категория (узел явно выбран в ней).</summary>
    public IReadOnlyDictionary<OperationTypeId, ExpenseCategoryId> ExplicitOwners => _explicitOwners;

    /// <summary>Категория типа — ближайшее явное назначение среди самого типа и его предков; null — тип вне категорий.</summary>
    public ExpenseCategoryId? CategoryOf(OperationTypeId typeId)
    {
        if (!_resolved.TryGetValue(typeId, out var owner))
        {
            owner = ExpenseCategoryMembershipResolver.NearestOwner(_parents, _explicitOwners, typeId, includeSelf: true);
            _resolved[typeId] = owner;
        }

        return owner;
    }

    /// <summary>
    /// Охват категории: все типы, принадлежащие ей по дереву (выбранные узлы и их потомки без подветок, явно назначенных
    /// другим категориям), в порядке ID. Не зависит от лимитов бюджетов. Пусто для неизвестной категории.
    /// </summary>
    public IReadOnlySet<OperationTypeId> CoveredTypesOf(ExpenseCategoryId categoryId) =>
        _covered.TryGetValue(categoryId, out var set) ? set : new HashSet<OperationTypeId>();

    /// <summary>
    /// Минимальный набор выбранных узлов категории (без потомков, уже охваченных выбранным предком этой же категории), в
    /// порядке ID — то, что показывается в таблице, сводке и при повторном открытии.
    /// </summary>
    public IReadOnlyList<OperationTypeId> SelectedNodesOf(ExpenseCategoryId categoryId) =>
        _selected.TryGetValue(categoryId, out var list) ? list : [];

    private static readonly IComparer<OperationTypeId> IdComparer =
        Comparer<OperationTypeId>.Create((x, y) => x.Value.CompareTo(y.Value));
}

/// <summary>
/// Читает категории и актуальное дерево типов операций (порт ReferenceData <see cref="IOperationTypeTreeLookup"/>) и
/// разрешает принадлежность (<see cref="ExpenseCategoryMembershipResolver"/>). Два запроса, не зависят от объёма данных.
/// </summary>
public sealed class ExpenseCategoryMembershipReader(IExpenseCategoryRepository categoryRepository, IOperationTypeTreeLookup typeTree)
{
    public async Task<ExpenseCategoryMembershipMap> ReadAsync(CancellationToken cancellationToken)
    {
        // Sequentially: different DbContexts (ADR-0001, no parallel commands on one connection).
        var categories = await categoryRepository.GetAllAsync(cancellationToken);
        var tree = await typeTree.ListAsync(cancellationToken);
        return ExpenseCategoryMembershipResolver.Resolve(categories, tree);
    }
}
