using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Wallets.Infrastructure;

/// <summary>
/// ADR-0002, §4 — a Wallets-owned implementation of ReferenceData.Application.IReferenceItemUsageProbe.
/// WalletType — used by a wallet; Currency — used by an account (archived included) or as a display currency
/// (stage 2, ADR-0013 §1). Targeted EXISTS queries. OperationType is not relevant here and returns false.
/// Registered in AddWalletsModule.
/// </summary>
public sealed class WalletsReferenceItemUsageProbe(WalletsDbContext dbContext) : IReferenceItemUsageProbe
{
    public async Task<bool> IsUsedAsync(ReferenceItemKind kind, Guid referenceItemId, CancellationToken cancellationToken) =>
        kind switch
        {
            ReferenceItemKind.WalletType => await dbContext.Wallets.IgnoreAutoIncludes().AnyAsync(
                w => w.WalletTypeId == new WalletTypeId(referenceItemId), cancellationToken),
            ReferenceItemKind.Currency => await IsCurrencyUsedAsync(new CurrencyId(referenceItemId), cancellationToken),
            _ => false,
        };

    private async Task<bool> IsCurrencyUsedAsync(CurrencyId currencyId, CancellationToken cancellationToken) =>
        await dbContext.Accounts.AnyAsync(a => a.CurrencyId == currencyId, cancellationToken)
        || await dbContext.Wallets.IgnoreAutoIncludes().AnyAsync(w => w.DisplayCurrencyId == currencyId, cancellationToken);
}
