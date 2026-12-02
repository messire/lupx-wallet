using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Wallets.Infrastructure;

public sealed class WalletDirectory(WalletsDbContext dbContext) : IWalletDirectory
{
    public async Task<IReadOnlyList<WalletId>> GetAllWalletIdsAsync(CancellationToken cancellationToken) =>
        await dbContext.Wallets.Select(w => w.Id).ToListAsync(cancellationToken);

    // W0 stub (ADR-0013 §3): implemented in W1 (BE-A, Wallets).
    public Task<IReadOnlyList<WalletAccountRef>> GetAllAccountsAsync(CancellationToken cancellationToken) =>
        throw new NotImplementedException("Stage 2 W1 (BE-A): IWalletDirectory.GetAllAccountsAsync.");
}
