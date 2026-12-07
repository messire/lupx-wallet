using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.ReferenceData.Infrastructure;

/// <summary>
/// Implements <see cref="IOperationTypeLookup"/> — the check every other module makes before it writes a reference to a
/// type (operation, plan, fund spending, loan payment, budget category member). Review #65 M1: the type is read under
/// the shared lock of its tree (<see cref="IReferenceDataUnitOfWork.LockOperationTypeTreeSharedAsync"/>) held until the
/// caller's ambient transaction ends, so a concurrent merge/archive either commits before the check (the type is seen
/// archived and the reference is refused) or waits for the caller to commit (and then re-points/sees its reference).
/// Outside a transaction the lock is released at once and the lookup is a plain read.
/// </summary>
public sealed class OperationTypeLookup(ReferenceDataDbContext dbContext, IReferenceDataUnitOfWork unitOfWork) : IOperationTypeLookup
{
    public async Task<OperationTypeLookupResult?> GetAsync(OperationTypeId id, CancellationToken cancellationToken)
    {
        var behavior = await dbContext.OperationTypes.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => (OperationKind?)x.Behavior)
            .FirstOrDefaultAsync(cancellationToken);
        if (behavior is not { } treeBehavior)
        {
            return null;
        }

        await unitOfWork.LockOperationTypeTreeSharedAsync(treeBehavior, cancellationToken);

        // Re-read after the lock: the state committed by a merge/archive that held the tree.
        var entity = await dbContext.OperationTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        return entity is null
            ? null
            : new OperationTypeLookupResult(entity.Id, entity.Name, entity.Behavior, entity.IsActive);
    }
}
