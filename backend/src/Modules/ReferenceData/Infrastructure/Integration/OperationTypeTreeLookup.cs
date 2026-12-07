using LupexWallet.ReferenceData.Application;
using LupexWallet.ReferenceData.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.ReferenceData.Infrastructure;

/// <summary>ADR-0018: read port of the hierarchy for Operations (branch filter) and Reporting (totals by branch).</summary>
public sealed class OperationTypeTreeLookup(ReferenceDataDbContext dbContext) : IOperationTypeTreeLookup
{
    public async Task<IReadOnlyList<OperationTypeTreeNode>> ListAsync(CancellationToken cancellationToken)
    {
        var rows = await dbContext.OperationTypes.AsNoTracking()
            .Select(x => new { x.Id, x.ParentId, x.Behavior, x.IsActive, x.Name })
            .ToListAsync(cancellationToken);
        return rows.Select(x => new OperationTypeTreeNode(x.Id, x.ParentId, x.Behavior, x.IsActive, x.Name)).ToList();
    }

    public async Task<IReadOnlyList<OperationTypeId>> GetBranchIdsAsync(OperationTypeId rootId, CancellationToken cancellationToken)
    {
        var behavior = await dbContext.OperationTypes.AsNoTracking()
            .Where(x => x.Id == rootId)
            .Select(x => (OperationKind?)x.Behavior)
            .FirstOrDefaultAsync(cancellationToken);
        if (behavior is not { } kind)
        {
            return [];
        }

        var nodes = await dbContext.OperationTypes.AsNoTracking().Where(x => x.Behavior == kind).ToListAsync(cancellationToken);
        var tree = new OperationTypeTree(kind, nodes);
        return tree.DescendantsOf(rootId).Select(n => n.Id).Prepend(rootId).ToList();
    }
}
