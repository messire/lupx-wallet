using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.ReferenceData.Infrastructure;

public sealed class OperationTypeLookup(ReferenceDataDbContext dbContext) : IOperationTypeLookup
{
    public async Task<OperationTypeLookupResult?> GetAsync(OperationTypeId id, CancellationToken cancellationToken)
    {
        var entity = await dbContext.OperationTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        return entity is null
            ? null
            : new OperationTypeLookupResult(entity.Id, entity.Name, entity.Behavior, entity.IsActive);
    }
}
