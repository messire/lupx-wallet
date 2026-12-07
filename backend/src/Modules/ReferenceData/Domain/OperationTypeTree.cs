using LupexWallet.SharedKernel;

namespace LupexWallet.ReferenceData.Domain;

/// <summary>
/// The tree of operation types of one <see cref="OperationKind"/> (ADR-0018 §1) — the consistency boundary of the
/// hierarchy invariants: the parent exists, has the same behavior and is active for a new child; DeltaAdjustment types
/// are roots only; no node is its own ancestor (no cycles); names are unique (trimmed, case ignored) among the active
/// siblings; siblings keep a manual order. Built from the current, locked state of the tree (the caller takes the tree
/// lock first, <c>IReferenceDataUnitOfWork.LockOperationTypeTreeAsync</c>) so concurrent changes are re-validated.
/// </summary>
public sealed class OperationTypeTree
{
    private readonly Dictionary<OperationTypeId, OperationType> _nodes;

    public OperationTypeTree(OperationKind behavior, IEnumerable<OperationType> nodes)
    {
        Behavior = behavior;
        _nodes = nodes.Where(n => n.Behavior == behavior).ToDictionary(n => n.Id);
    }

    public OperationKind Behavior { get; }

    public IReadOnlyCollection<OperationType> Nodes => _nodes.Values;

    /// <summary>Whether the behavior has a hierarchy: DeltaAdjustment (the flat manual-adjustment list) does not.</summary>
    public static bool SupportsHierarchy(OperationKind behavior) =>
        behavior is OperationKind.Income or OperationKind.Expense;

    public OperationType? Find(OperationTypeId id) => _nodes.GetValueOrDefault(id);

    /// <summary>Children of the parent (null — the roots), in the manual order.</summary>
    public IReadOnlyList<OperationType> ChildrenOf(OperationTypeId? parentId) =>
        Ordered(_nodes.Values.Where(n => n.ParentId == parentId));

    /// <summary>All descendants of the node (breadth first), without the node itself.</summary>
    public IReadOnlyList<OperationType> DescendantsOf(OperationTypeId id)
    {
        var result = new List<OperationType>();
        var visited = new HashSet<OperationTypeId> { id };
        var queue = new Queue<OperationTypeId>();
        queue.Enqueue(id);
        while (queue.Count > 0)
        {
            foreach (var child in ChildrenOf(queue.Dequeue()))
            {
                if (visited.Add(child.Id))
                {
                    result.Add(child);
                    queue.Enqueue(child.Id);
                }
            }
        }

        return result;
    }

    /// <summary>Ancestors of the node, nearest first. Stops on a missing parent or a (corrupt) loop.</summary>
    public IReadOnlyList<OperationType> AncestorsOf(OperationTypeId id)
    {
        var result = new List<OperationType>();
        var visited = new HashSet<OperationTypeId> { id };
        var current = Find(id);
        while (current?.ParentId is { } parentId && visited.Add(parentId) && Find(parentId) is { } parent)
        {
            result.Add(parent);
            current = parent;
        }

        return result;
    }

    /// <summary>Full path from the root: "Еда / Сладкое / К чаю".</summary>
    public string PathOf(OperationTypeId id)
    {
        var node = Find(id);
        if (node is null)
        {
            return string.Empty;
        }

        return string.Join(" / ", AncestorsOf(id).Reverse().Select(a => a.Name).Append(node.Name));
    }

    /// <summary>True when <paramref name="candidateId"/> is <paramref name="nodeId"/> or one of its descendants.</summary>
    public bool IsSelfOrDescendant(OperationTypeId candidateId, OperationTypeId nodeId) =>
        candidateId == nodeId || AncestorsOf(candidateId).Any(a => a.Id == nodeId);

    /// <summary>Creates a node as the last child of <paramref name="parentId"/> (null — the last root).</summary>
    public OperationType AddNew(OperationTypeId id, string name, OperationTypeId? parentId, string? icon, string? color)
    {
        if (!Behavior.IsOperationTypeBehavior())
        {
            throw new OperationTypeBehaviorNotAllowedException(Behavior);
        }

        var normalizedName = OperationType.NormalizeName(name);
        if (parentId is { } pid)
        {
            EnsureValidNewParent(pid, movingNodeId: null);
        }

        EnsureNameFree(parentId, normalizedName, exceptId: null);
        var node = OperationType.Create(id, normalizedName, Behavior, parentId, NextSortOrder(parentId), icon, color);
        _nodes.Add(node.Id, node);
        return node;
    }

    public void Rename(OperationType node, string name)
    {
        EnsureMember(node);
        var normalizedName = OperationType.NormalizeName(name);
        if (node.IsActive)
        {
            EnsureNameFree(node.ParentId, normalizedName, node.Id);
        }

        node.Rename(normalizedName);
    }

    /// <summary>
    /// Moves the node with its whole branch under <paramref name="parentId"/> (null — the root level) at position
    /// <paramref name="index"/>. The index counts the siblings visible next to the node: the active siblings for an active
    /// node, all siblings for an archived one (the moved node itself excluded); a larger index puts it last. IDs and the
    /// references of the branch do not change.
    /// </summary>
    /// <param name="renameTo">
    /// Optional new name applied together with the move (PATCH with <c>name</c> and <c>parentId</c>): uniqueness is
    /// checked once, for the final state — the new name among the new siblings — so neither «rename, then move» nor
    /// «move, then rename» can fail on an intermediate state (review #65 M4).
    /// </param>
    public void Move(OperationType node, OperationTypeId? parentId, int index, string? renameTo = null)
    {
        EnsureMember(node);
        EnsureHierarchyOperation(node);
        if (index < 0)
        {
            throw new OperationTypeAppearanceInvalidException("Позиция среди соседей не может быть отрицательной.");
        }

        if (parentId is { } pid)
        {
            if (!SupportsHierarchy(Behavior))
            {
                throw new OperationTypeDirectionMismatchException("Ручные корректировки — плоский список: подкатегорий у них нет.");
            }

            if (Find(pid) is not null && IsSelfOrDescendant(pid, node.Id))
            {
                throw new OperationTypeCycleException("Нельзя переместить тип внутрь самого себя или своей подкатегории.");
            }

            EnsureValidNewParent(pid, node.Id);
        }

        var finalName = renameTo is null ? node.Name : OperationType.NormalizeName(renameTo);
        if (node.IsActive && (parentId != node.ParentId || !string.Equals(finalName, node.Name, StringComparison.Ordinal)))
        {
            EnsureNameFree(parentId, finalName, node.Id);
        }

        var oldParentId = node.ParentId;
        var oldIndex = ChildrenOf(oldParentId).ToList().FindIndex(s => s.Id == node.Id);
        var siblings = ChildrenOf(parentId).Where(s => s.Id != node.Id).ToList();
        var visible = node.IsActive ? siblings.Where(s => s.IsActive).ToList() : siblings;
        var insertAt = index >= visible.Count ? siblings.Count : siblings.IndexOf(visible[index]);
        siblings.Insert(insertAt, node);

        var parentChanged = oldParentId != parentId;
        for (var i = 0; i < siblings.Count; i++)
        {
            if (siblings[i].Id != node.Id)
            {
                siblings[i].SetSortOrder(i);
            }
            else if (parentChanged || oldIndex != i)
            {
                node.MoveTo(parentId, i);
            }
            else
            {
                node.SetSortOrder(i);
            }
        }

        if (parentChanged)
        {
            Renumber(oldParentId);
        }

        node.Rename(finalName);
    }

    /// <summary>Archives the node and every active descendant (ADR-0018 §5 п. 1); returns the archived nodes.</summary>
    public IReadOnlyList<OperationType> ArchiveBranch(OperationType node)
    {
        EnsureMember(node);
        var archived = new[] { node }.Concat(DescendantsOf(node.Id)).Where(n => n.IsActive).ToList();
        foreach (var item in archived)
        {
            item.Archive();
        }

        return archived;
    }

    /// <summary>
    /// Restores the node and all its archived ancestors; the archived descendants only with
    /// <paramref name="includeDescendants"/> (ADR-0018 §5 п. 2). A name conflict among the active siblings rejects the
    /// whole restore. Returns the restored nodes, ancestors first.
    /// </summary>
    public IReadOnlyList<OperationType> Restore(OperationType node, bool includeDescendants)
    {
        EnsureMember(node);
        EnsureHierarchyOperation(node);

        var toRestore = AncestorsOf(node.Id).Reverse().Append(node)
            .Concat(includeDescendants ? DescendantsOf(node.Id) : [])
            .Where(n => !n.IsActive)
            .ToList();
        var restoring = toRestore.Select(n => n.Id).ToHashSet();

        // Names among the siblings that will be active afterwards: the already active ones plus the restored ones.
        foreach (var group in toRestore.GroupBy(n => n.ParentId))
        {
            var taken = ChildrenOf(group.Key)
                .Where(s => s.IsActive && !restoring.Contains(s.Id))
                .Select(s => OperationType.NameKey(s.Name))
                .ToHashSet();
            foreach (var item in group)
            {
                if (!taken.Add(OperationType.NameKey(item.Name)))
                {
                    throw new OperationTypeNameConflictException(item.Name);
                }
            }
        }

        foreach (var item in toRestore)
        {
            item.Restore();
        }

        return toRestore;
    }

    /// <summary>
    /// Checks a merge of <paramref name="source"/> into <paramref name="target"/> (ADR-0018 §5 п. 3) without changing
    /// anything: blocking reasons (self/descendant, inactive target) and the direct children of the source whose names
    /// are taken among the active children of the target.
    /// </summary>
    public OperationTypeMergeCheck CheckMerge(OperationType source, OperationType target)
    {
        EnsureMember(source);
        var reasons = new List<string>();
        if (target.Behavior != source.Behavior)
        {
            reasons.Add("Источник и цель должны быть одного направления.");
            return new OperationTypeMergeCheck([], [], reasons);
        }

        EnsureMember(target);
        if (!source.Behavior.IsOperationTypeBehavior())
        {
            reasons.Add("Устаревший тип перевода нельзя объединять.");
        }

        if (IsSelfOrDescendant(target.Id, source.Id))
        {
            reasons.Add(target.Id == source.Id
                ? "Нельзя объединить тип с самим собой."
                : "Нельзя объединить тип с его подкатегорией.");
        }

        if (!target.IsActive)
        {
            reasons.Add("Цель объединения в архиве — выберите активный тип.");
        }

        var children = ChildrenOf(source.Id);
        var targetNames = ChildrenOf(target.Id)
            .Where(c => c.IsActive && c.Id != source.Id)
            .Select(c => OperationType.NameKey(c.Name))
            .ToHashSet();
        var conflicts = children.Where(c => c.IsActive && targetNames.Contains(OperationType.NameKey(c.Name)))
            .Select(c => c.Name)
            .ToList();

        return new OperationTypeMergeCheck(children, conflicts, reasons);
    }

    /// <summary>
    /// Merge after the owners re-pointed their references: the direct children of the source move under the target
    /// (appended, IDs kept), the source is archived with <see cref="OperationTypeMerged"/>. Any blocking reason or name
    /// conflict throws before a change.
    /// </summary>
    public void Merge(OperationType source, OperationType target, int movedOperations, int movedPlans)
    {
        var children = ArchiveMergeSource(source, target, movedOperations, movedPlans);
        MoveMergedChildren(target, children);
    }

    /// <summary>
    /// First step of <see cref="Merge"/>: validates and archives the source, returning its direct children to move.
    /// The archival is persisted before the children move: a child may share the source's name under the target
    /// (merge into the direct parent), and the active-siblings unique index must not see both active at once.
    /// </summary>
    public IReadOnlyList<OperationType> ArchiveMergeSource(OperationType source, OperationType target, int movedOperations, int movedPlans)
    {
        var check = CheckMerge(source, target);
        EnsureMergeAllowed(check);

        var children = check.MovedChildren.ToList();
        source.ArchiveAsMergedInto(target.Id, movedOperations, movedPlans, children.Count);
        return children;
    }

    /// <summary>Second step of <see cref="Merge"/>: appends the source's former children to the target's children.</summary>
    public void MoveMergedChildren(OperationType target, IReadOnlyList<OperationType> children)
    {
        var next = NextSortOrder(target.Id);
        foreach (var child in children)
        {
            child.MoveTo(target.Id, next++);
        }
    }

    /// <summary>Throws the conflict of a merge check (direction → 400, other blocking reasons and conflicts → 409).</summary>
    public static void EnsureMergeAllowed(OperationTypeMergeCheck check)
    {
        if (check.BlockingReasons.Count > 0)
        {
            throw new OperationTypeMergeConflictException(check.BlockingReasons);
        }

        if (check.NameConflicts.Count > 0)
        {
            throw new OperationTypeMergeConflictException(
                [$"У цели уже есть активные подкатегории с такими названиями: {string.Join(", ", check.NameConflicts.Select(n => $"«{n}»"))}."]);
        }
    }

    private void EnsureValidNewParent(OperationTypeId parentId, OperationTypeId? movingNodeId)
    {
        if (!SupportsHierarchy(Behavior))
        {
            throw new OperationTypeDirectionMismatchException("Ручные корректировки — плоский список: подкатегорий у них нет.");
        }

        if (movingNodeId == parentId)
        {
            throw new OperationTypeCycleException("Нельзя сделать тип родителем самого себя.");
        }

        var parent = Find(parentId) ?? throw new OperationTypeParentNotFoundException(parentId.Value);
        if (!parent.IsActive)
        {
            throw new OperationTypeInactiveException($"Родительский тип «{parent.Name}» в архиве — новые подкатегории в него не добавляются.");
        }
    }

    private void EnsureNameFree(OperationTypeId? parentId, string name, OperationTypeId? exceptId)
    {
        var key = OperationType.NameKey(name);
        if (ChildrenOf(parentId).Any(s => s.IsActive && s.Id != exceptId && OperationType.NameKey(s.Name) == key))
        {
            throw new OperationTypeNameConflictException(name);
        }
    }

    private void EnsureMember(OperationType node)
    {
        if (node.Behavior != Behavior || !_nodes.ContainsKey(node.Id))
        {
            throw new OperationTypeDirectionMismatchException("Тип операции другого направления: перемещение между доходами и расходами запрещено.");
        }
    }

    private static void EnsureHierarchyOperation(OperationType node)
    {
        if (!node.Behavior.IsOperationTypeBehavior())
        {
            throw new OperationTypeBehaviorNotAllowedException(node.Behavior);
        }
    }

    private int NextSortOrder(OperationTypeId? parentId)
    {
        var siblings = _nodes.Values.Where(n => n.ParentId == parentId).ToList();
        return siblings.Count == 0 ? 0 : siblings.Max(s => s.SortOrder) + 1;
    }

    private void Renumber(OperationTypeId? parentId)
    {
        var siblings = ChildrenOf(parentId);
        for (var i = 0; i < siblings.Count; i++)
        {
            if (siblings[i].SortOrder != i)
            {
                siblings[i].SetSortOrder(i);
            }
        }
    }

    private static IReadOnlyList<OperationType> Ordered(IEnumerable<OperationType> nodes) =>
        nodes.OrderBy(n => n.SortOrder).ThenBy(n => n.Name, StringComparer.Ordinal).ThenBy(n => n.CreatedAt).ThenBy(n => n.Id.Value).ToList();
}

/// <summary>Result of <see cref="OperationTypeTree.CheckMerge"/>.</summary>
public sealed record OperationTypeMergeCheck(
    IReadOnlyList<OperationType> MovedChildren,
    IReadOnlyList<string> NameConflicts,
    IReadOnlyList<string> BlockingReasons)
{
    public bool CanMerge => BlockingReasons.Count == 0 && NameConflicts.Count == 0;
}
