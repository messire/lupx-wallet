using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Operations.Infrastructure;

/// <summary>
/// ADR-0002, §4 — one of the implementations (one per data-owner module) of
/// ReferenceData.Application.IReferenceItemUsageProbe: data owner is Operations. Checks OperationType/Currency usage in
/// operations.transactions and their postings (a targeted EXISTS, not a collection dump); soft-deleted transactions count
/// as usage (no deleted_at filter); stated-balance corrections do not (system rows, ADR-0003, §6). WalletType is not
/// relevant to this module — returns false. Registered in AddOperationsModule.
/// </summary>
public sealed class OperationsReferenceItemUsageProbe(OperationsDbContext dbContext) : IReferenceItemUsageProbe
{
    public Task<bool> IsUsedAsync(ReferenceItemKind kind, Guid referenceItemId, CancellationToken cancellationToken) =>
        kind switch
        {
            ReferenceItemKind.OperationType => dbContext.Operations.AnyAsync(
                o => o.OperationTypeId == new OperationTypeId(referenceItemId), cancellationToken),
            ReferenceItemKind.Currency => dbContext.Operations.AnyAsync(
                o => o.Kind != OperationKind.StatedBalanceCorrection && (o.CurrencyId == new CurrencyId(referenceItemId)
                    || o.Postings.Any(p => p.CurrencyId == new CurrencyId(referenceItemId))), cancellationToken),
            ReferenceItemKind.WalletType => Task.FromResult(false),
            _ => Task.FromResult(false),
        };
}
