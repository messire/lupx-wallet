using LupexWallet.Budgeting.Domain;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Budgeting.Application;

public sealed record ExpenseCategoryDto(Guid Id, string Name, bool IsActive, IReadOnlyList<Guid> OperationTypeIds)
{
    /// <summary>R1b (ADR-0020 §2): necessary category.</summary>
    public bool IsNecessary { get; init; }

    /// <summary>The stored selected nodes (a command result: the selection was just normalized).</summary>
    public static ExpenseCategoryDto FromDomain(ExpenseCategory entity) => FromDomain(entity, entity.OperationTypeIds.ToList());

    /// <summary>ADR-0010 §5, #141: <paramref name="selectedNodes"/> — the minimal set of selected nodes by the current tree.</summary>
    public static ExpenseCategoryDto FromDomain(ExpenseCategory entity, IReadOnlyList<OperationTypeId> selectedNodes) =>
        new(entity.Id.Value, entity.Name, entity.IsActive, selectedNodes.Select(x => x.Value).ToList())
        {
            IsNecessary = entity.IsNecessary,
        };
}

public sealed record ExpenseCategoryPageDto(IReadOnlyList<ExpenseCategoryDto> Data, string? NextCursor, bool HasMore);

/// <summary>
/// Checks and normalizes the selected tree nodes of a category (ADR-0010 §5, #141): each exists and has Expense
/// behavior; a node newly added must be active (a member kept as is may have been archived); a node explicitly assigned
/// to another category is a conflict (one node — one category). A node inside another category's branch is allowed — it
/// is an exception of that branch. The result is the minimal set: repeats and nodes already covered by a selected
/// ancestor of this category (by the current tree) are dropped, so every expense is counted once.
/// <para>
/// A node another category keeps only as a <b>stale</b> row — a move put it under a selected ancestor of that same
/// category, so it is covered already and no response shows it — is not an assignment: the row is dropped from that
/// category here (its coverage does not change) instead of answering a conflict nobody could resolve in the editor.
/// </para>
/// </summary>
public sealed class ExpenseCategoryMembershipPolicy(
    IOperationTypeLookup operationTypeLookup, IExpenseCategoryRepository repository, IOperationTypeTreeLookup typeTree)
{
    public async Task<IReadOnlyList<OperationTypeId>> ValidateAsync(
        ExpenseCategory? category, IReadOnlyCollection<Guid> operationTypeIds, CancellationToken cancellationToken)
    {
        var ids = operationTypeIds.Distinct().Select(x => new OperationTypeId(x)).ToList();
        var existingMembers = category?.OperationTypeIds.ToHashSet() ?? [];
        var all = await repository.GetAllAsync(cancellationToken);
        var others = all.Where(c => category is null || c.Id != category.Id).ToList();
        var tree = await typeTree.ListAsync(cancellationToken);
        var stored = ExpenseCategoryMembershipResolver.Resolve(all, tree);
        var stale = new List<(ExpenseCategory Owner, OperationTypeId TypeId)>();

        foreach (var id in ids)
        {
            var type = await operationTypeLookup.GetAsync(id, cancellationToken)
                ?? throw new OperationTypeNotFoundForCategoryException(id.Value);

            if (type.Behavior != OperationKind.Expense)
            {
                throw new OperationTypeNotExpenseException(type.Name);
            }

            if (!type.IsActive && !existingMembers.Contains(id))
            {
                throw new OperationTypeInactiveForCategoryException(type.Name);
            }

            var owner = others.FirstOrDefault(c => c.Contains(id));
            if (owner is null)
            {
                continue;
            }

            if (stored.SelectedNodesOf(owner.Id).Contains(id))
            {
                throw new OperationTypeAlreadyInCategoryException(type.Name, owner.Name);
            }

            stale.Add((owner, id));
        }

        // Only after every node passed: a rejected request changes nothing.
        // The owner keeps its minimal set only: every stale row goes, not just the transferred one. A stale row left under
        // the transferred node (R → X → Y, X moves to another category) would turn into an exception of the old category
        // inside the new one, although no response ever showed it.
        foreach (var owner in stale.Select(x => x.Owner).Distinct())
        {
            owner.Update(null, stored.SelectedNodesOf(owner.Id).ToList());
        }

        if (ids.Count < 2)
        {
            return ids;
        }

        var otherOwners = new Dictionary<OperationTypeId, ExpenseCategoryId>();
        foreach (var other in others)
        {
            foreach (var typeId in other.OperationTypeIds)
            {
                otherOwners.TryAdd(typeId, other.Id);
            }
        }

        // A new category has no id yet: any id that no other category has stands for "this category".
        var selfId = category?.Id ?? new ExpenseCategoryId(Guid.Empty);
        return ExpenseCategoryMembershipResolver.NormalizeSelection(selfId, ids, otherOwners, tree);
    }
}

// ---- Create ----
public sealed record CreateExpenseCategoryCommand(string Name, IReadOnlyList<Guid> OperationTypeIds)
    : IRequest<ExpenseCategoryDto>, ICommand<ExpenseCategoryDto>
{
    /// <summary>R1b: necessary category; default false (discretionary).</summary>
    public bool IsNecessary { get; init; }
}

public sealed class CreateExpenseCategoryCommandHandler(
    IExpenseCategoryRepository repository,
    ExpenseCategoryMembershipPolicy membershipPolicy,
    IBudgetingUnitOfWork unitOfWork) : IRequestHandler<CreateExpenseCategoryCommand, ExpenseCategoryDto>
{
    public async Task<ExpenseCategoryDto> Handle(CreateExpenseCategoryCommand request, CancellationToken cancellationToken)
    {
        var typeIds = await membershipPolicy.ValidateAsync(null, request.OperationTypeIds ?? [], cancellationToken);
        var category = ExpenseCategory.Create(ExpenseCategoryId.New(), request.Name, typeIds, request.IsNecessary);

        if (await repository.ActiveNameExistsAsync(category.Name, null, cancellationToken))
        {
            throw new ExpenseCategoryNameAlreadyExistsException(category.Name);
        }

        repository.Add(category);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ExpenseCategoryDto.FromDomain(category);
    }
}

// ---- Update (rename and/or change member types) ----
public sealed record UpdateExpenseCategoryCommand(Guid Id, string? Name, IReadOnlyList<Guid>? OperationTypeIds)
    : IRequest<ExpenseCategoryDto>, ICommand<ExpenseCategoryDto>
{
    /// <summary>R1b: null leaves the necessary flag unchanged.</summary>
    public bool? IsNecessary { get; init; }
}

public sealed class UpdateExpenseCategoryCommandHandler(
    IExpenseCategoryRepository repository,
    ExpenseCategoryMembershipPolicy membershipPolicy,
    ExpenseCategoryMembershipReader membershipReader,
    IBudgetingUnitOfWork unitOfWork) : IRequestHandler<UpdateExpenseCategoryCommand, ExpenseCategoryDto>
{
    public async Task<ExpenseCategoryDto> Handle(UpdateExpenseCategoryCommand request, CancellationToken cancellationToken)
    {
        var category = await repository.GetByIdAsync(new ExpenseCategoryId(request.Id), cancellationToken)
            ?? throw new KeyNotFoundException($"ExpenseCategory {request.Id} не найдена.");

        IReadOnlyList<OperationTypeId>? typeIds = null;
        if (request.OperationTypeIds is not null)
        {
            typeIds = await membershipPolicy.ValidateAsync(category, request.OperationTypeIds, cancellationToken);
        }

        category.Update(request.Name, typeIds, request.IsNecessary);

        if (category.IsActive && await repository.ActiveNameExistsAsync(category.Name, category.Id, cancellationToken))
        {
            throw new ExpenseCategoryNameAlreadyExistsException(category.Name);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        // The same minimal set as GET: a rename leaves the stored nodes as they are, and a move may have made one redundant.
        var membership = await membershipReader.ReadAsync(cancellationToken);
        return ExpenseCategoryDto.FromDomain(category, membership.SelectedNodesOf(category.Id));
    }
}

// ---- Deactivate ----
public sealed record DeactivateExpenseCategoryCommand(Guid Id) : IRequest<ExpenseCategoryDto>, ICommand<ExpenseCategoryDto>;

public sealed class DeactivateExpenseCategoryCommandHandler(
    IExpenseCategoryRepository repository, ExpenseCategoryMembershipReader membershipReader, IBudgetingUnitOfWork unitOfWork)
    : IRequestHandler<DeactivateExpenseCategoryCommand, ExpenseCategoryDto>
{
    public async Task<ExpenseCategoryDto> Handle(DeactivateExpenseCategoryCommand request, CancellationToken cancellationToken)
    {
        var category = await repository.GetByIdAsync(new ExpenseCategoryId(request.Id), cancellationToken)
            ?? throw new KeyNotFoundException($"ExpenseCategory {request.Id} не найдена.");

        category.Deactivate();
        await unitOfWork.SaveChangesAsync(cancellationToken);
        var membership = await membershipReader.ReadAsync(cancellationToken);
        return ExpenseCategoryDto.FromDomain(category, membership.SelectedNodesOf(category.Id));
    }
}

// ---- Delete (only when no budget uses it, ADR-0002 §4) ----
public sealed record DeleteExpenseCategoryCommand(Guid Id) : IRequest, ICommand<Unit>;

public sealed class DeleteExpenseCategoryCommandHandler(
    IExpenseCategoryRepository repository,
    IBudgetRepository budgetRepository,
    IBudgetingUnitOfWork unitOfWork) : IRequestHandler<DeleteExpenseCategoryCommand>
{
    public async Task Handle(DeleteExpenseCategoryCommand request, CancellationToken cancellationToken)
    {
        var category = await repository.GetByIdAsync(new ExpenseCategoryId(request.Id), cancellationToken)
            ?? throw new KeyNotFoundException($"ExpenseCategory {request.Id} не найдена.");

        category.EnsureCanBeDeleted(await budgetRepository.AnyUsesCategoryAsync(category.Id, cancellationToken));
        category.MarkAsDeleted();
        repository.Remove(category);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

// ---- Get / List ----
public sealed record GetExpenseCategoryQuery(Guid Id) : IRequest<ExpenseCategoryDto?>, IQuery<ExpenseCategoryDto?>;

public sealed class GetExpenseCategoryQueryHandler(IExpenseCategoryRepository repository, ExpenseCategoryMembershipReader membershipReader)
    : IRequestHandler<GetExpenseCategoryQuery, ExpenseCategoryDto?>
{
    public async Task<ExpenseCategoryDto?> Handle(GetExpenseCategoryQuery request, CancellationToken cancellationToken)
    {
        var category = await repository.GetByIdAsync(new ExpenseCategoryId(request.Id), cancellationToken);
        if (category is null)
        {
            return null;
        }

        var membership = await membershipReader.ReadAsync(cancellationToken);
        return ExpenseCategoryDto.FromDomain(category, membership.SelectedNodesOf(category.Id));
    }
}

public sealed record ListExpenseCategoriesQuery(bool IncludeInactive, string? Cursor, int Limit)
    : IRequest<ExpenseCategoryPageDto>, IQuery<ExpenseCategoryPageDto>;

public sealed class ListExpenseCategoriesQueryHandler(IExpenseCategoryRepository repository, ExpenseCategoryMembershipReader membershipReader)
    : IRequestHandler<ListExpenseCategoriesQuery, ExpenseCategoryPageDto>
{
    public async Task<ExpenseCategoryPageDto> Handle(ListExpenseCategoriesQuery request, CancellationToken cancellationToken)
    {
        var limit = Math.Clamp(request.Limit <= 0 ? 20 : request.Limit, 1, 100);
        var page = await repository.ListAsync(request.IncludeInactive, CategoryCursor.TryDecode(request.Cursor), limit, cancellationToken);

        var nextCursor = page.HasMore && page.Items.Count > 0
            ? new CategoryCursor(page.Items[^1].Name, page.Items[^1].CreatedAt).Encode()
            : null;
        // ADR-0010 §5, #141: the minimal set of selected nodes by the current tree (a move may have made a stored node redundant).
        var membership = await membershipReader.ReadAsync(cancellationToken);
        return new ExpenseCategoryPageDto(
            page.Items.Select(c => ExpenseCategoryDto.FromDomain(c, membership.SelectedNodesOf(c.Id))).ToList(), nextCursor, page.HasMore);
    }
}
