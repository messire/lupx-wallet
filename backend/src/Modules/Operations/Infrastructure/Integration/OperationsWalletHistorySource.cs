using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Operations.Infrastructure;

/// <summary>
/// ADR-0002, §2 — the only implementation of Wallets.Application.IWalletHistorySource: data owner is Operations. True if a
/// posting of a transaction other than a stated-balance correction is in the wallet — soft-deleted ones count
/// (restoration must stay possible), as does either side of a transfer. Deliberately no deleted_at filter. Corrections do
/// not count: they are system rows, not facts entered by the user (ADR-0002, §1; ADR-0003, §6). Registered in
/// AddOperationsModule.
/// </summary>
public sealed class OperationsWalletHistorySource(OperationsDbContext dbContext) : IWalletHistorySource
{
    public Task<bool> HasHistoryAsync(WalletId walletId, CancellationToken cancellationToken) =>
        dbContext.Operations.AnyAsync(
            x => x.Kind != OperationKind.StatedBalanceCorrection && x.Postings.Any(p => p.WalletId == walletId), cancellationToken);
}
