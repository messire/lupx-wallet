using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Operations.Infrastructure;

/// <summary>
/// ADR-0002, §4 — one of the implementations (one per data-owner module) of
/// ReferenceData.Application.IReferenceItemUsageProbe: data owner is Operations. Checks OperationType/Currency usage in
/// operations.transactions and their postings (a targeted EXISTS, not a collection dump); soft-deleted transactions count
/// as usage (no deleted_at filter); stated-balance corrections do not (system rows, ADR-0003, §6). An operation type is
/// also used while the pre-#46 table operations.operations refers to it. WalletType is not
/// relevant to this module — returns false. Registered in AddOperationsModule.
/// </summary>
public sealed class OperationsReferenceItemUsageProbe(OperationsDbContext dbContext) : IReferenceItemUsageProbe
{
    public Task<bool> IsUsedAsync(ReferenceItemKind kind, Guid referenceItemId, CancellationToken cancellationToken) =>
        kind switch
        {
            ReferenceItemKind.OperationType => IsOperationTypeUsedAsync(new OperationTypeId(referenceItemId), cancellationToken),
            ReferenceItemKind.Currency => dbContext.Operations.AnyAsync(
                o => o.Kind != OperationKind.StatedBalanceCorrection && (o.CurrencyId == new CurrencyId(referenceItemId)
                    || o.Postings.Any(p => p.CurrencyId == new CurrencyId(referenceItemId))), cancellationToken),
            ReferenceItemKind.WalletType => Task.FromResult(false),
            _ => Task.FromResult(false),
        };

    /// <summary>
    /// Also the pre-#46 table operations.operations while it is kept (ADR-0014 §8, owner question 1): the legs of the old
    /// transfers refer to the deactivated type "Перевод" (migrated transfers have no type), and the Down migrations and
    /// the checks V1–V10 rely on it. Such a type stays "used" — it is deactivated, not deleted (review S7, UX R6).
    /// </summary>
    private async Task<bool> IsOperationTypeUsedAsync(OperationTypeId id, CancellationToken cancellationToken)
    {
        if (await dbContext.Operations.AnyAsync(o => o.OperationTypeId == id, cancellationToken))
        {
            return true;
        }

        var legacyTableExists = await dbContext.Database
            .SqlQuery<bool>($"SELECT to_regclass('operations.operations') IS NOT NULL AS \"Value\"")
            .SingleAsync(cancellationToken);
        if (!legacyTableExists)
        {
            return false;
        }

        return await dbContext.Database
            .SqlQuery<bool>($"SELECT EXISTS (SELECT 1 FROM operations.operations WHERE operation_type_id = {id.Value}) AS \"Value\"")
            .SingleAsync(cancellationToken);
    }
}
