using LupexWallet.ReferenceData.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.ReferenceData.Application;

public sealed record OperationTypeDto(
    Guid Id,
    string Name,
    OperationKind BehaviorKind,
    bool IsActive,
    Guid? ParentId = null,
    int SortOrder = 0,
    string? Icon = null,
    string? Color = null)
{
    public static OperationTypeDto FromDomain(OperationType entity) =>
        new(entity.Id.Value, entity.Name, entity.Behavior, entity.IsActive, entity.ParentId?.Value, entity.SortOrder, entity.Icon, entity.Color);
}

public sealed record OperationTypePageDto(IReadOnlyList<OperationTypeDto> Data, string? NextCursor, bool HasMore);

public sealed record OperationTypePageResult(IReadOnlyList<OperationType> Items, bool HasMore);

public interface IOperationTypeRepository
{
    void Add(OperationType operationType);
    void Remove(OperationType operationType);
    Task<OperationType?> GetByIdAsync(OperationTypeId id, CancellationToken cancellationToken);

    /// <summary>Behavior of the type without tracking (to take the tree lock before loading the tree), null if missing.</summary>
    Task<OperationKind?> FindBehaviorAsync(OperationTypeId id, CancellationToken cancellationToken);

    /// <summary>Every type of the behavior (archived included), tracked — the state for <see cref="OperationTypeTree"/>.</summary>
    Task<IReadOnlyList<OperationType>> ListTreeAsync(OperationKind behavior, CancellationToken cancellationToken);

    /// <summary>Every type of the behavior (archived included) without tracking — the tree of read-only queries (usage, previews).</summary>
    Task<IReadOnlyList<OperationType>> ListTreeReadOnlyAsync(OperationKind behavior, CancellationToken cancellationToken);

    /// <summary>Whole reference without pagination, ordered by parent (roots first), then manual order (GET /operation-types/tree).</summary>
    Task<IReadOnlyList<OperationType>> ListAllAsync(bool includeInactive, OperationKind? behavior, CancellationToken cancellationToken);

    Task<bool> HasChildrenAsync(OperationTypeId id, CancellationToken cancellationToken);

    Task<OperationTypePageResult> ListAsync(
        bool includeInactive,
        OperationKind? behavior,
        NameCursor? afterCursor,
        int limit,
        CancellationToken cancellationToken);
}

/// <summary>Loads the locked tree of a type (ADR-0018 §1): behavior → advisory lock → fresh tracked state.</summary>
public sealed class OperationTypeTreeLoader(IOperationTypeRepository repository, IReferenceDataUnitOfWork unitOfWork)
{
    public async Task<OperationTypeTree> LoadLockedAsync(OperationKind behavior, CancellationToken cancellationToken)
    {
        await unitOfWork.LockOperationTypeTreeAsync(behavior, cancellationToken);
        return new OperationTypeTree(behavior, await repository.ListTreeAsync(behavior, cancellationToken));
    }

    /// <summary>The locked tree of the type and the type itself; <see cref="KeyNotFoundException"/> if it does not exist.</summary>
    public async Task<(OperationTypeTree Tree, OperationType Node)> LoadLockedForAsync(Guid id, CancellationToken cancellationToken)
    {
        var typeId = new OperationTypeId(id);
        var behavior = await repository.FindBehaviorAsync(typeId, cancellationToken)
            ?? throw new KeyNotFoundException($"OperationType {id} не найден.");
        var tree = await LoadLockedAsync(behavior, cancellationToken);
        var node = tree.Find(typeId) ?? throw new KeyNotFoundException($"OperationType {id} не найден.");
        return (tree, node);
    }

    /// <summary>Unlocked read-only tree (queries).</summary>
    public async Task<(OperationTypeTree Tree, OperationType Node)> LoadForAsync(Guid id, CancellationToken cancellationToken)
    {
        var typeId = new OperationTypeId(id);
        var behavior = await repository.FindBehaviorAsync(typeId, cancellationToken)
            ?? throw new KeyNotFoundException($"OperationType {id} не найден.");
        var tree = new OperationTypeTree(behavior, await repository.ListTreeReadOnlyAsync(behavior, cancellationToken));
        var node = tree.Find(typeId) ?? throw new KeyNotFoundException($"OperationType {id} не найден.");
        return (tree, node);
    }
}

// ---- UC-15: добавить тип операции (ADR-0018: родитель, иконка, цвет; последним среди соседей) ----
public sealed record CreateOperationTypeCommand(
    string Name, OperationKind BehaviorKind, Guid? ParentId = null, string? Icon = null, string? Color = null)
    : IRequest<OperationTypeDto>, ICommand<OperationTypeDto>;

public sealed class CreateOperationTypeCommandHandler(
    IOperationTypeRepository repository, IReferenceDataUnitOfWork unitOfWork)
    : IRequestHandler<CreateOperationTypeCommand, OperationTypeDto>
{
    public async Task<OperationTypeDto> Handle(CreateOperationTypeCommand request, CancellationToken cancellationToken)
    {
        if (!request.BehaviorKind.IsOperationTypeBehavior())
        {
            throw new OperationTypeBehaviorNotAllowedException(request.BehaviorKind);
        }

        OperationTypeId? parentId = request.ParentId is { } p ? new OperationTypeId(p) : null;
        if (parentId is { } pid)
        {
            var parentBehavior = await repository.FindBehaviorAsync(pid, cancellationToken)
                ?? throw new OperationTypeParentNotFoundException(pid.Value);
            if (parentBehavior != request.BehaviorKind)
            {
                throw new OperationTypeDirectionMismatchException("Родительский тип другого направления: подкатегория должна быть того же направления.");
            }
        }

        var tree = await new OperationTypeTreeLoader(repository, unitOfWork).LoadLockedAsync(request.BehaviorKind, cancellationToken);
        var operationType = tree.AddNew(OperationTypeId.New(), request.Name, parentId, request.Icon, request.Color);

        repository.Add(operationType);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return OperationTypeDto.FromDomain(operationType);
    }
}

// ---- ADR-0018: PATCH — название, иконка, цвет и (необязательно) родитель — одной транзакцией ----
/// <param name="SetIcon">True when the request carries <c>icon</c> (an explicit null clears it).</param>
/// <param name="SetParent">
/// True when the request carries <c>parentId</c> (null — the root level): a changed parent moves the branch to the end
/// of the new parent's children, in the same transaction and under the same tree lock as the rename (review #65 M4).
/// </param>
public sealed record UpdateOperationTypeCommand(
    Guid Id, string? Name, bool SetIcon, string? Icon, bool SetColor, string? Color, bool SetParent = false, Guid? ParentId = null)
    : IRequest<OperationTypeDto>, ICommand<OperationTypeDto>;

public sealed class UpdateOperationTypeCommandHandler(IOperationTypeRepository repository, IReferenceDataUnitOfWork unitOfWork)
    : IRequestHandler<UpdateOperationTypeCommand, OperationTypeDto>
{
    public async Task<OperationTypeDto> Handle(UpdateOperationTypeCommand request, CancellationToken cancellationToken)
    {
        var (tree, node) = await new OperationTypeTreeLoader(repository, unitOfWork).LoadLockedForAsync(request.Id, cancellationToken);

        OperationTypeId? parentId = request.ParentId is { } p ? new OperationTypeId(p) : null;
        if (request.SetParent && parentId != node.ParentId)
        {
            await OperationTypeParentGuard.EnsureInTreeAsync(repository, tree, parentId, cancellationToken);

            // Rename (if any) is applied by the move itself: one uniqueness check for the final state.
            tree.Move(node, parentId, int.MaxValue, request.Name);
        }
        else if (request.Name is not null)
        {
            tree.Rename(node, request.Name);
        }

        if (request.SetIcon || request.SetColor)
        {
            node.ChangeAppearance(request.SetIcon ? request.Icon : node.Icon, request.SetColor ? request.Color : node.Color);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return OperationTypeDto.FromDomain(node);
    }
}

// ---- ADR-0018: переместить ветку (родитель и позиция) ----
public sealed record MoveOperationTypeCommand(Guid Id, Guid? ParentId, int Index) : IRequest<OperationTypeDto>, ICommand<OperationTypeDto>;

public sealed class MoveOperationTypeCommandHandler(IOperationTypeRepository repository, IReferenceDataUnitOfWork unitOfWork)
    : IRequestHandler<MoveOperationTypeCommand, OperationTypeDto>
{
    public async Task<OperationTypeDto> Handle(MoveOperationTypeCommand request, CancellationToken cancellationToken)
    {
        var (tree, node) = await new OperationTypeTreeLoader(repository, unitOfWork).LoadLockedForAsync(request.Id, cancellationToken);

        OperationTypeId? parentId = request.ParentId is { } p ? new OperationTypeId(p) : null;
        await OperationTypeParentGuard.EnsureInTreeAsync(repository, tree, parentId, cancellationToken);

        tree.Move(node, parentId, request.Index);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return OperationTypeDto.FromDomain(node);
    }
}

/// <summary>A new parent of a moved node must be in the same (locked) tree: missing → 404, another direction → 400.</summary>
internal static class OperationTypeParentGuard
{
    public static async Task EnsureInTreeAsync(
        IOperationTypeRepository repository, OperationTypeTree tree, OperationTypeId? parentId, CancellationToken cancellationToken)
    {
        if (parentId is not { } pid || tree.Find(pid) is not null)
        {
            return;
        }

        // Not in this tree: either missing or of another direction.
        if (await repository.FindBehaviorAsync(pid, cancellationToken) is null)
        {
            throw new OperationTypeParentNotFoundException(pid.Value);
        }

        throw new OperationTypeDirectionMismatchException("Перемещение между направлениями запрещено: родитель должен быть того же направления.");
    }
}

// ---- Архивировать ветку (ADR-0018 §5 п. 1); POST /deactivate — синоним ----
public sealed record ArchiveOperationTypeCommand(Guid Id) : IRequest<IReadOnlyList<OperationTypeDto>>, ICommand<IReadOnlyList<OperationTypeDto>>;

public sealed class ArchiveOperationTypeCommandHandler(IOperationTypeRepository repository, IReferenceDataUnitOfWork unitOfWork)
    : IRequestHandler<ArchiveOperationTypeCommand, IReadOnlyList<OperationTypeDto>>
{
    public async Task<IReadOnlyList<OperationTypeDto>> Handle(ArchiveOperationTypeCommand request, CancellationToken cancellationToken)
    {
        var (tree, node) = await new OperationTypeTreeLoader(repository, unitOfWork).LoadLockedForAsync(request.Id, cancellationToken);
        var archived = tree.ArchiveBranch(node);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return archived.Select(OperationTypeDto.FromDomain).ToList();
    }
}

/// <summary>Former single-type deactivation: now archives the branch and returns the type itself (compatible response).</summary>
public sealed record DeactivateOperationTypeCommand(Guid Id) : IRequest<OperationTypeDto>, ICommand<OperationTypeDto>;

public sealed class DeactivateOperationTypeCommandHandler(IOperationTypeRepository repository, IReferenceDataUnitOfWork unitOfWork)
    : IRequestHandler<DeactivateOperationTypeCommand, OperationTypeDto>
{
    public async Task<OperationTypeDto> Handle(DeactivateOperationTypeCommand request, CancellationToken cancellationToken)
    {
        var (tree, node) = await new OperationTypeTreeLoader(repository, unitOfWork).LoadLockedForAsync(request.Id, cancellationToken);
        tree.ArchiveBranch(node);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return OperationTypeDto.FromDomain(node);
    }
}

// ---- Восстановить (ADR-0018 §5 п. 2) ----
public sealed record RestoreOperationTypeCommand(Guid Id, bool IncludeDescendants)
    : IRequest<IReadOnlyList<OperationTypeDto>>, ICommand<IReadOnlyList<OperationTypeDto>>;

public sealed class RestoreOperationTypeCommandHandler(IOperationTypeRepository repository, IReferenceDataUnitOfWork unitOfWork)
    : IRequestHandler<RestoreOperationTypeCommand, IReadOnlyList<OperationTypeDto>>
{
    public async Task<IReadOnlyList<OperationTypeDto>> Handle(RestoreOperationTypeCommand request, CancellationToken cancellationToken)
    {
        var (tree, node) = await new OperationTypeTreeLoader(repository, unitOfWork).LoadLockedForAsync(request.Id, cancellationToken);
        var restored = tree.Restore(node, request.IncludeDescendants);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return restored.Select(OperationTypeDto.FromDomain).ToList();
    }
}

// ---- Удалить неиспользуемый лист (ADR-0002 §4, ADR-0018 §4) ----
public sealed record DeleteOperationTypeCommand(Guid Id) : IRequest, ICommand<Unit>;

public sealed class DeleteOperationTypeCommandHandler(
    IOperationTypeRepository repository,
    IReferenceDataUnitOfWork unitOfWork,
    IEnumerable<IReferenceItemUsageProbe> usageProbes) : IRequestHandler<DeleteOperationTypeCommand>
{
    public async Task Handle(DeleteOperationTypeCommand request, CancellationToken cancellationToken)
    {
        var id = new OperationTypeId(request.Id);
        var operationType = await repository.GetByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException($"OperationType {request.Id} не найден.");

        // ADR-0018 §1: the tree lock keeps a concurrent create/move from attaching a child to the deleted node.
        await unitOfWork.LockOperationTypeTreeAsync(operationType.Behavior, cancellationToken);
        var hasChildren = await repository.HasChildrenAsync(id, cancellationToken);

        // ADR-0002, §4: реальная проверка использования через реализации модулей-владельцев ссылок.
        var isUsed = !hasChildren && await usageProbes.AnyIsUsedAsync(ReferenceItemKind.OperationType, request.Id, cancellationToken);
        operationType.EnsureCanBeDeleted(isUsed, hasChildren);

        operationType.MarkAsDeleted();
        repository.Remove(operationType);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

// ---- UC-27: список типов операций (страницы по имени) ----
public sealed record ListOperationTypesQuery(bool IncludeInactive, OperationKind? BehaviorKind, string? Cursor, int Limit)
    : IRequest<OperationTypePageDto>, IQuery<OperationTypePageDto>;

public sealed class ListOperationTypesQueryHandler(IOperationTypeRepository repository)
    : IRequestHandler<ListOperationTypesQuery, OperationTypePageDto>
{
    public async Task<OperationTypePageDto> Handle(ListOperationTypesQuery request, CancellationToken cancellationToken)
    {
        var cursor = NameCursor.TryDecode(request.Cursor);
        var limit = Math.Clamp(request.Limit <= 0 ? 20 : request.Limit, 1, 100);
        var page = await repository.ListAsync(request.IncludeInactive, request.BehaviorKind, cursor, limit, cancellationToken);

        var items = page.Items.Select(OperationTypeDto.FromDomain).ToList();
        var nextCursor = page.Items.Count > 0
            ? new NameCursor(items[^1].Name, page.Items[^1].CreatedAt).Encode()
            : null;

        return new OperationTypePageDto(items, page.HasMore ? nextCursor : null, page.HasMore);
    }
}

// ---- ADR-0018: весь справочник без пагинации (дерево) ----
public sealed record GetOperationTypeTreeQuery(bool IncludeInactive, OperationKind? BehaviorKind)
    : IRequest<IReadOnlyList<OperationTypeDto>>, IQuery<IReadOnlyList<OperationTypeDto>>;

public sealed class GetOperationTypeTreeQueryHandler(IOperationTypeRepository repository)
    : IRequestHandler<GetOperationTypeTreeQuery, IReadOnlyList<OperationTypeDto>>
{
    public async Task<IReadOnlyList<OperationTypeDto>> Handle(GetOperationTypeTreeQuery request, CancellationToken cancellationToken) =>
        (await repository.ListAllAsync(request.IncludeInactive, request.BehaviorKind, cancellationToken))
        .Select(OperationTypeDto.FromDomain)
        .ToList();
}

// ---- ADR-0018 §4: использование типа ----
public sealed record OperationTypeUsageDto(
    int OperationCount,
    int DeletedOperationCount,
    int PlanCount,
    int ActivePlanCount,
    int ChildCount,
    int ActiveChildCount,
    OperationTypeBudgetCategory? BudgetCategory);

public sealed record GetOperationTypeUsageQuery(Guid Id) : IRequest<OperationTypeUsageDto>, IQuery<OperationTypeUsageDto>;

public sealed class GetOperationTypeUsageQueryHandler(
    IOperationTypeRepository repository,
    IReferenceDataUnitOfWork unitOfWork,
    IOperationTypeOperationsPort operations,
    IOperationTypePlansPort plans,
    IOperationTypeBudgetMembershipPort budget) : IRequestHandler<GetOperationTypeUsageQuery, OperationTypeUsageDto>
{
    public async Task<OperationTypeUsageDto> Handle(GetOperationTypeUsageQuery request, CancellationToken cancellationToken)
    {
        var (tree, node) = await new OperationTypeTreeLoader(repository, unitOfWork).LoadForAsync(request.Id, cancellationToken);
        IReadOnlyCollection<OperationTypeId> ids = [node.Id];

        // Sequentially: the ports use different DbContexts (ADR-0001, no parallel commands).
        var count = (await operations.CountAsync(ids, cancellationToken)).GetValueOrDefault(node.Id, OperationTypeOperationCount.Zero);
        var planList = await plans.ListAsync(ids, cancellationToken);
        var category = (await budget.GetAsync(ids, cancellationToken)).GetValueOrDefault(node.Id);
        var children = tree.ChildrenOf(node.Id);

        return new OperationTypeUsageDto(
            count.Active, count.Deleted, planList.Count, planList.Count(p => p.IsActive),
            children.Count, children.Count(c => c.IsActive), category);
    }
}

// ---- ADR-0018 §5 п. 1: предпросмотр архивирования ветки ----
public sealed record OperationTypeBranchNodeDto(Guid Id, string Name, string Path);

public sealed record OperationTypePlanDto(Guid Id, string Name);

public sealed record OperationTypeArchivePreviewDto(
    IReadOnlyList<OperationTypeBranchNodeDto> Nodes, int ActivePlanCount, IReadOnlyList<OperationTypePlanDto> Plans);

public sealed record GetOperationTypeArchivePreviewQuery(Guid Id)
    : IRequest<OperationTypeArchivePreviewDto>, IQuery<OperationTypeArchivePreviewDto>;

public sealed class GetOperationTypeArchivePreviewQueryHandler(
    IOperationTypeRepository repository, IReferenceDataUnitOfWork unitOfWork, IOperationTypePlansPort plans)
    : IRequestHandler<GetOperationTypeArchivePreviewQuery, OperationTypeArchivePreviewDto>
{
    public async Task<OperationTypeArchivePreviewDto> Handle(GetOperationTypeArchivePreviewQuery request, CancellationToken cancellationToken)
    {
        var (tree, node) = await new OperationTypeTreeLoader(repository, unitOfWork).LoadForAsync(request.Id, cancellationToken);
        var nodes = new[] { node }.Concat(tree.DescendantsOf(node.Id)).Where(n => n.IsActive).ToList();
        var activePlans = nodes.Count == 0
            ? []
            : (await plans.ListAsync(nodes.Select(n => n.Id).ToList(), cancellationToken)).Where(p => p.IsActive).ToList();

        return new OperationTypeArchivePreviewDto(
            nodes.Select(n => new OperationTypeBranchNodeDto(n.Id.Value, n.Name, tree.PathOf(n.Id))).ToList(),
            activePlans.Count,
            activePlans.Select(p => new OperationTypePlanDto(p.PlanId, p.Name)).ToList());
    }
}

// ---- ADR-0018 §5 п. 3: объединение ----
public sealed record OperationTypeMergeBudgetDto(
    OperationTypeBudgetCategory? SourceCategory, OperationTypeBudgetCategory? TargetCategory, bool Conflict);

public sealed record OperationTypeMergePreviewDto(
    OperationTypeDto Source,
    OperationTypeDto Target,
    IReadOnlyList<OperationTypeDto> MovedChildren,
    int OperationCount,
    int DeletedOperationCount,
    int PlanCount,
    OperationTypeMergeBudgetDto Budget,
    IReadOnlyList<string> NameConflicts,
    bool CanMerge,
    IReadOnlyList<string> BlockingReasons);

public sealed record OperationTypeMergeResultDto(
    OperationTypeDto Target, OperationTypeDto ArchivedSource, int MovedOperations, int MovedPlans, int MovedChildren);

/// <summary>Shared checks of the preview and the merge itself (one rule set, ADR-0018 §5 п. 3).</summary>
internal static class OperationTypeMergeRules
{
    public static async Task<(OperationKind Behavior, OperationTypeId TargetId)> ResolveAsync(
        IOperationTypeRepository repository, Guid sourceId, Guid targetId, CancellationToken cancellationToken)
    {
        var sourceBehavior = await repository.FindBehaviorAsync(new OperationTypeId(sourceId), cancellationToken)
            ?? throw new KeyNotFoundException($"OperationType {sourceId} не найден.");
        var targetBehavior = await repository.FindBehaviorAsync(new OperationTypeId(targetId), cancellationToken)
            ?? throw new OperationTypeMergeTargetNotFoundException(targetId);
        if (sourceBehavior != targetBehavior)
        {
            throw new OperationTypeDirectionMismatchException("Объединять можно только типы одного направления.");
        }

        return (sourceBehavior, new OperationTypeId(targetId));
    }

    public static OperationTypeMergeBudgetDto Budget(
        IReadOnlyDictionary<OperationTypeId, OperationTypeBudgetCategory> memberships, OperationTypeId sourceId, OperationTypeId targetId)
    {
        var source = memberships.GetValueOrDefault(sourceId);
        var target = memberships.GetValueOrDefault(targetId);
        return new OperationTypeMergeBudgetDto(source, target, source is not null && target?.Id != source.Id);
    }

    public static string BudgetConflictReason(OperationTypeMergeBudgetDto budget) =>
        budget.TargetCategory is null
            ? $"Источник входит в бюджетную категорию «{budget.SourceCategory!.Name}», а цель — нет. Сначала согласуйте бюджетные категории."
            : $"Источник входит в бюджетную категорию «{budget.SourceCategory!.Name}», а цель — в «{budget.TargetCategory.Name}». Сначала согласуйте бюджетные категории.";
}

public sealed record GetOperationTypeMergePreviewQuery(Guid Id, Guid TargetId)
    : IRequest<OperationTypeMergePreviewDto>, IQuery<OperationTypeMergePreviewDto>;

public sealed class GetOperationTypeMergePreviewQueryHandler(
    IOperationTypeRepository repository,
    IOperationTypeOperationsPort operations,
    IOperationTypePlansPort plans,
    IOperationTypeBudgetMembershipPort budget) : IRequestHandler<GetOperationTypeMergePreviewQuery, OperationTypeMergePreviewDto>
{
    public async Task<OperationTypeMergePreviewDto> Handle(GetOperationTypeMergePreviewQuery request, CancellationToken cancellationToken)
    {
        var (behavior, targetId) = await OperationTypeMergeRules.ResolveAsync(repository, request.Id, request.TargetId, cancellationToken);
        var tree = new OperationTypeTree(behavior, await repository.ListTreeReadOnlyAsync(behavior, cancellationToken));
        var source = tree.Find(new OperationTypeId(request.Id)) ?? throw new KeyNotFoundException($"OperationType {request.Id} не найден.");
        var target = tree.Find(targetId) ?? throw new OperationTypeMergeTargetNotFoundException(request.TargetId);

        var check = tree.CheckMerge(source, target);
        var count = (await operations.CountAsync([source.Id], cancellationToken)).GetValueOrDefault(source.Id, OperationTypeOperationCount.Zero);
        var planCount = (await plans.ListAsync([source.Id], cancellationToken)).Count;
        var budgetCheck = OperationTypeMergeRules.Budget(await budget.GetAsync([source.Id, target.Id], cancellationToken), source.Id, target.Id);

        var reasons = check.BlockingReasons.ToList();
        if (budgetCheck.Conflict)
        {
            reasons.Add(OperationTypeMergeRules.BudgetConflictReason(budgetCheck));
        }

        if (check.NameConflicts.Count > 0)
        {
            reasons.Add($"У цели уже есть активные подкатегории с такими названиями: {string.Join(", ", check.NameConflicts.Select(n => $"«{n}»"))}.");
        }

        return new OperationTypeMergePreviewDto(
            OperationTypeDto.FromDomain(source),
            OperationTypeDto.FromDomain(target),
            check.MovedChildren.Select(OperationTypeDto.FromDomain).ToList(),
            count.Active,
            count.Deleted,
            planCount,
            budgetCheck,
            check.NameConflicts,
            reasons.Count == 0,
            reasons);
    }
}

public sealed record MergeOperationTypeCommand(Guid Id, Guid TargetId)
    : IRequest<OperationTypeMergeResultDto>, ICommand<OperationTypeMergeResultDto>;

/// <summary>
/// ADR-0018 §5 п. 3, atomic in the ambient transaction of the command: every check runs on the locked tree before any
/// write; the owners re-point their references (Operations — transactions with the soft-deleted ones, Planning — plans),
/// then the children move under the target and the source is archived. Any failure rolls back everything.
/// </summary>
public sealed class MergeOperationTypeCommandHandler(
    IOperationTypeRepository repository,
    IReferenceDataUnitOfWork unitOfWork,
    IOperationTypeOperationsPort operations,
    IOperationTypePlansPort plans,
    IOperationTypeBudgetMembershipPort budget) : IRequestHandler<MergeOperationTypeCommand, OperationTypeMergeResultDto>
{
    public async Task<OperationTypeMergeResultDto> Handle(MergeOperationTypeCommand request, CancellationToken cancellationToken)
    {
        var (behavior, targetId) = await OperationTypeMergeRules.ResolveAsync(repository, request.Id, request.TargetId, cancellationToken);
        var tree = await new OperationTypeTreeLoader(repository, unitOfWork).LoadLockedAsync(behavior, cancellationToken);
        var source = tree.Find(new OperationTypeId(request.Id)) ?? throw new KeyNotFoundException($"OperationType {request.Id} не найден.");
        var target = tree.Find(targetId) ?? throw new OperationTypeMergeTargetNotFoundException(request.TargetId);

        var check = tree.CheckMerge(source, target);
        OperationTypeTree.EnsureMergeAllowed(check);

        var budgetCheck = OperationTypeMergeRules.Budget(await budget.GetAsync([source.Id, target.Id], cancellationToken), source.Id, target.Id);
        if (budgetCheck.Conflict)
        {
            throw new OperationTypeMergeConflictException([OperationTypeMergeRules.BudgetConflictReason(budgetCheck)]);
        }

        var movedOperations = await operations.ReassignAsync(source.Id, target.Id, cancellationToken);
        var movedPlans = await plans.ReassignAsync(source.Id, target.Id, cancellationToken);
        var movedChildren = check.MovedChildren.Count;

        // Archive first and persist, then move the children: a child named like the source (merge into the direct
        // parent) must not meet the still-active source under ux_operation_types_active_sibling_name.
        var children = tree.ArchiveMergeSource(source, target, movedOperations, movedPlans);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        tree.MoveMergedChildren(target, children);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new OperationTypeMergeResultDto(
            OperationTypeDto.FromDomain(target), OperationTypeDto.FromDomain(source), movedOperations, movedPlans, movedChildren);
    }
}
