using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Debts.Infrastructure;

/// <summary>
/// ADR-0002 §4: a currency referenced by a loan (cancelled ones included) is in use and cannot be
/// removed from the active set; so is an operation type mapped as a loan's expense type (ADR-0020 §2, R1b).
/// Operation types used by payments are already covered by Operations' probe (the payment is an operation).
/// Currencies of former debts are covered by the Funds probe: the debts became funds (ADR-0010 B16).
/// </summary>
public sealed class DebtsReferenceItemUsageProbe(DebtsDbContext dbContext) : IReferenceItemUsageProbe
{
    public async Task<bool> IsUsedAsync(ReferenceItemKind kind, Guid referenceItemId, CancellationToken cancellationToken)
    {
        switch (kind)
        {
            case ReferenceItemKind.Currency:
            {
                var currencyId = new CurrencyId(referenceItemId);
                return await dbContext.Loans.AnyAsync(x => x.CurrencyId == currencyId, cancellationToken);
            }

            case ReferenceItemKind.OperationType:
            {
                OperationTypeId? typeId = new OperationTypeId(referenceItemId);
                return await dbContext.Loans.AnyAsync(x => x.ExpenseOperationTypeId == typeId, cancellationToken);
            }

            default:
                return false;
        }
    }
}
