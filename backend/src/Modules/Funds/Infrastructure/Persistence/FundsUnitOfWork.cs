using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LupexWallet.Funds.Infrastructure;

public sealed class FundsUnitOfWork(FundsDbContext dbContext, IBusinessDateProvider? businessDate = null) : IFundsUnitOfWork
{
    /// <summary>The lock of the wallet whose accounts are changed (shared with Wallets and Operations).</summary>
    public Task AcquireWalletLockAsync(WalletId walletId, CancellationToken cancellationToken) =>
        WalletAdvisoryLock.AcquireAsync(dbContext.Database, walletId, cancellationToken);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        await AppendReserveJournalAsync(cancellationToken);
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

    /// <summary>
    /// #126: every allocation change of this save becomes a dated line of the reserve journal (same transaction), from the pending
    /// FundReserved / FundReleased events of the tracked funds — before the save clears them.
    /// </summary>
    private async Task AppendReserveJournalAsync(CancellationToken cancellationToken)
    {
        var funds = dbContext.ChangeTracker.Entries<Fund>().Select(e => e.Entity).ToList();
        var events = funds
            .SelectMany(f => f.DomainEvents)
            .Where(e => e is FundReserved or FundReleased)
            .ToList();
        // Critic C2: the line keeps the fund type at the time of the fact (a later type change never rewrites closed months).
        var kindOf = funds.GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First().Kind);
        if (events.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var today = businessDate is null ? DateOnly.FromDateTime(now.UtcDateTime) : (await businessDate.GetAsync(cancellationToken)).Today;
        foreach (var e in events)
        {
            var entry = e switch
            {
                FundReserved r when r.Amount != 0m => FundReserveEntry.Create(
                    r.FundId, r.WalletId, r.AccountId, r.CurrencyId, r.Amount, today, $"Reserve:{r.Reason}", r.OperationId?.Value, now,
                    kindOf.GetValueOrDefault(r.FundId)),
                FundReleased r when r.Amount != 0m => FundReserveEntry.Create(
                    r.FundId, r.WalletId, r.AccountId, r.CurrencyId, -r.Amount, today, $"Release:{r.Reason}", r.OperationId?.Value, now,
                    kindOf.GetValueOrDefault(r.FundId)),
                _ => null,
            };
            if (entry is not null && !dbContext.ChangeTracker.Entries<FundReserveEntry>().Any(x => x.Entity.Id == entry.Id))
            {
                dbContext.FundReserveEntries.Add(entry);
            }
        }
    }

    private const string AllocationIndex = FundAllocationConfiguration.PrimaryKeyName;

    // R3: two first executions of the same occurrence at once — one wins, the other is a conflict, not a second record.
    private const string ContributionKeyIndex = "ux_fund_contribution_executions_key";
}
