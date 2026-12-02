using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Debts.Infrastructure;

/// <summary>
/// ADR-0002 §4: a currency referenced by a loan (cancelled ones included) is in use and cannot be
/// removed from the active set. Operation types used by payments are already covered by Operations'
/// probe (the payment is an operation). Currencies of former debts are covered by the Funds probe: the
/// debts became funds (ADR-0010 B16).
/// </summary>
public sealed class DebtsReferenceItemUsageProbe(DebtsDbContext dbContext) : IReferenceItemUsageProbe
{
    public async Task<bool> IsUsedAsync(ReferenceItemKind kind, Guid referenceItemId, CancellationToken cancellationToken)
    {
        if (kind != ReferenceItemKind.Currency)
        {
            return false;
        }

        var currencyId = new CurrencyId(referenceItemId);
        return await dbContext.Loans.AnyAsync(x => x.CurrencyId == currencyId, cancellationToken);
    }
}
