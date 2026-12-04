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

    /// <summary>
    /// Pre-#46 contract member kept until the S6 cleanup (the S0 transition rule). Accepts the old codes
    /// ("Adjustment" = DeltaAdjustment). For "Transfer" it now finds nothing: migration <c>OperationBehaviorAsCode</c>
    /// deactivated every Transfer-behavior type, a transfer has no operation type (ADR-0014 §2).
    /// </summary>
    public async Task<OperationTypeLookupResult?> FindActiveByBehaviorKindCodeAsync(
        string behaviorKindCode, CancellationToken cancellationToken)
    {
        OperationKind? behavior = behaviorKindCode switch
        {
            "Income" => OperationKind.Income,
            "Expense" => OperationKind.Expense,
            "Adjustment" or "DeltaAdjustment" => OperationKind.DeltaAdjustment,
            "Transfer" => OperationKind.Transfer,
            _ => null,
        };
        if (behavior is not { } kind)
        {
            return null;
        }

        var entity = await dbContext.OperationTypes.AsNoTracking()
            .Where(x => x.Behavior == kind && x.IsActive)
            .OrderBy(x => x.Name)
            .FirstOrDefaultAsync(cancellationToken);

        return entity is null
            ? null
            : new OperationTypeLookupResult(entity.Id, entity.Name, entity.Behavior, entity.IsActive);
    }
}
