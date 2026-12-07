using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>
/// ADR-0002 §4: implementation of ReferenceData.Application.IReferenceItemUsageProbe for Planning.
/// An operation type or a currency of any planned transaction (finished included) counts as used, and so do the currency
/// and the filter types of any non-deleted spending plan, finished included (ADR-0019 §9).
/// WalletType is not relevant here.
/// </summary>
public sealed class PlanningReferenceItemUsageProbe(PlanningDbContext dbContext) : IReferenceItemUsageProbe
{
    public async Task<bool> IsUsedAsync(ReferenceItemKind kind, Guid referenceItemId, CancellationToken cancellationToken) =>
        kind switch
        {
            ReferenceItemKind.OperationType =>
                await dbContext.PlannedTransactions.AnyAsync(p => p.OperationTypeId == new OperationTypeId(referenceItemId), cancellationToken)
                || await dbContext.SpendingPlans.AnyAsync(
                    p => p.DeletedAt == null && p.OperationTypeIds.Contains(referenceItemId), cancellationToken),
            ReferenceItemKind.Currency =>
                await dbContext.PlannedTransactions.AnyAsync(p => p.CurrencyId == new CurrencyId(referenceItemId), cancellationToken)
                || await dbContext.SpendingPlans.AnyAsync(
                    p => p.DeletedAt == null && p.CurrencyId == new CurrencyId(referenceItemId), cancellationToken),
            _ => false,
        };
}
