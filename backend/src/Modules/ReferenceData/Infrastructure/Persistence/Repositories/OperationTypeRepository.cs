using LupexWallet.ReferenceData.Application;
using LupexWallet.ReferenceData.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.ReferenceData.Infrastructure;

public sealed class OperationTypeRepository(ReferenceDataDbContext dbContext) : IOperationTypeRepository
{
    public void Add(OperationType operationType) => dbContext.OperationTypes.Add(operationType);

    public void Remove(OperationType operationType) => dbContext.OperationTypes.Remove(operationType);

    public Task<OperationType?> GetByIdAsync(OperationTypeId id, CancellationToken cancellationToken) =>
        dbContext.OperationTypes.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<OperationKind?> FindBehaviorAsync(OperationTypeId id, CancellationToken cancellationToken)
    {
        var behaviors = await dbContext.OperationTypes.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => x.Behavior)
            .ToListAsync(cancellationToken);
        return behaviors.Count == 0 ? null : behaviors[0];
    }

    public async Task<IReadOnlyList<OperationType>> ListTreeAsync(OperationKind behavior, CancellationToken cancellationToken) =>
        await dbContext.OperationTypes.Where(x => x.Behavior == behavior).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OperationType>> ListTreeReadOnlyAsync(OperationKind behavior, CancellationToken cancellationToken) =>
        await dbContext.OperationTypes.AsNoTracking().Where(x => x.Behavior == behavior).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OperationType>> ListAllAsync(
        bool includeInactive, OperationKind? behavior, CancellationToken cancellationToken)
    {
        var query = dbContext.OperationTypes.AsNoTracking();
        if (!includeInactive)
        {
            query = query.Where(x => x.IsActive);
        }

        if (behavior is { } kind)
        {
            query = query.Where(x => x.Behavior == kind);
        }

        var items = await query.ToListAsync(cancellationToken);

        // Roots first, then grouped by parent; inside a group — the manual order (contract of GET /operation-types/tree).
        return items
            .OrderBy(x => x.ParentId is null ? 0 : 1)
            .ThenBy(x => x.ParentId?.Value ?? Guid.Empty)
            .ThenBy(x => x.SortOrder)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .ThenBy(x => x.Id.Value)
            .ToList();
    }

    public Task<bool> HasChildrenAsync(OperationTypeId id, CancellationToken cancellationToken)
    {
        OperationTypeId? parentId = id;
        return dbContext.OperationTypes.AnyAsync(x => x.ParentId == parentId, cancellationToken);
    }

    public async Task<OperationTypePageResult> ListAsync(
        bool includeInactive,
        OperationKind? behavior,
        NameCursor? afterCursor,
        int limit,
        CancellationToken cancellationToken)
    {
        var query = dbContext.OperationTypes.AsQueryable();

        if (!includeInactive)
        {
            query = query.Where(x => x.IsActive);
        }

        if (behavior is { } kind)
        {
            query = query.Where(x => x.Behavior == kind);
        }

        if (afterCursor is not null)
        {
            var cursorName = afterCursor.Name;
            var cursorCreatedAt = afterCursor.CreatedAt;
            query = query.Where(x =>
                string.Compare(x.Name, cursorName) > 0 ||
                (x.Name == cursorName && x.CreatedAt > cursorCreatedAt));
        }

        var items = await query
            .OrderBy(x => x.Name)
            .ThenBy(x => x.CreatedAt)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);

        var hasMore = items.Count > limit;
        if (hasMore)
        {
            items.RemoveAt(items.Count - 1);
        }

        return new OperationTypePageResult(items, hasMore);
    }
}
