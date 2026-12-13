using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LupexWallet.Funds.Infrastructure;

public sealed class FundsUnitOfWork(FundsDbContext dbContext) : IFundsUnitOfWork
{
    /// <summary>The lock of the wallet whose accounts are changed (shared with Wallets and Operations).</summary>
    public Task AcquireWalletLockAsync(WalletId walletId, CancellationToken cancellationToken) =>
        WalletAdvisoryLock.AcquireAsync(dbContext.Database, walletId, cancellationToken);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new FundModifiedConcurrentlyException(ex);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: AllocationIndex or ContributionKeyIndex })
        {
            throw new FundModifiedConcurrentlyException(ex);
        }
    }

    private const string AllocationIndex = FundAllocationConfiguration.PrimaryKeyName;

    // R3: two first executions of the same occurrence at once — one wins, the other is a conflict, not a second record.
    private const string ContributionKeyIndex = "ux_fund_contribution_executions_key";
}
