using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Operations.Infrastructure;

public sealed class TransferRepository(OperationsDbContext dbContext) : ITransferRepository
{
    public void Add(Transfer transfer) => dbContext.Transfers.Add(transfer);

    public Task<Transfer?> GetByIdAsync(TransferId id, CancellationToken cancellationToken) =>
        dbContext.Transfers.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<TransferWalletIds?> FindWalletIdsAsync(TransferId id, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Transfers
            .AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new TransferWalletIds(x.SourceWalletId, x.TargetWalletId))
            .ToListAsync(cancellationToken);

        return rows.Count == 0 ? null : rows[0];
    }

    public async Task<TransferPageResult> ListAsync(
        WalletId? walletId, AccountId? accountId, TransferCursor? afterCursor, int limit, CancellationToken cancellationToken)
    {
        var query = dbContext.Transfers.AsQueryable();

        if (walletId is { } id)
        {
            query = query.Where(x => x.SourceWalletId == id || x.TargetWalletId == id);
        }

        if (accountId is { } account)
        {
            query = query.Where(x => x.SourceAccountId == account || x.TargetAccountId == account);
        }

        if (afterCursor is not null)
        {
            var cursorDate = afterCursor.TransferDate;
            var cursorCreatedAt = afterCursor.CreatedAt;
            // Newest first: (transfer_date, created_at) descending.
            query = query.Where(x =>
                x.TransferDate < cursorDate ||
                (x.TransferDate == cursorDate && x.CreatedAt < cursorCreatedAt));
        }

        var items = await query
            .OrderByDescending(x => x.TransferDate)
            .ThenByDescending(x => x.CreatedAt)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);

        var hasMore = items.Count > limit;
        if (hasMore)
        {
            items.RemoveAt(items.Count - 1);
        }

        return new TransferPageResult(items, hasMore);
    }
}
