using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Funds.Infrastructure;

public sealed class FundRepository(FundsDbContext dbContext) : IFundRepository
{
    public void Add(Fund fund) => dbContext.Funds.Add(fund);

    public void Remove(Fund fund) => dbContext.Funds.Remove(fund);

    public Task<Fund?> GetByIdAsync(FundId id, CancellationToken cancellationToken) =>
        WithChildren().FirstOrDefaultAsync(f => f.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Fund>> GetActiveLinkedAsync(Guid? fundId, Guid? loanId, CancellationToken cancellationToken)
    {
        var query = WithChildren().Where(f => f.Status == FundStatus.Active);
        if (fundId is { } value)
        {
            var id = new FundId(value);
            query = query.Where(f => f.Id == id);
        }
        else
        {
            query = query.Where(f => loanId != null && f.LinkedLoanId == loanId);
        }

        return await query.OrderBy(f => f.CreatedAt).ToListAsync(cancellationToken);
    }

    public Task<Fund?> GetBySpendingOperationAsync(OperationId operationId, CancellationToken cancellationToken) =>
        WithChildren().FirstOrDefaultAsync(f => f.Spendings.Any(s => s.OperationId == operationId), cancellationToken);

    public async Task<IReadOnlyList<Fund>> GetActiveWithLinkedReleaseAsync(OperationId operationId, CancellationToken cancellationToken) =>
        await WithChildren()
            .Where(f => f.Status == FundStatus.Active)
            .Where(f => f.LinkedReleases.Any(r => r.OperationId == operationId && r.Amount != 0m))
            .OrderBy(f => f.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Fund>> ListActiveAsync(CancellationToken cancellationToken) =>
        await WithChildren()
            .AsNoTracking()
            .Where(f => f.Status == FundStatus.Active)
            .OrderBy(f => f.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<FundPageResult> ListAsync(
        bool includeClosed, FundCursor? afterCursor, int limit, CancellationToken cancellationToken, FundKind? kind = null)
    {
        var query = WithChildren();
        if (kind is { } only)
        {
            // #125: the list of one type (Unclassified — the funds that still need a choice).
            query = query.Where(f => f.Kind == only);
        }

        if (!includeClosed)
        {
            query = query.Where(f => f.Status == FundStatus.Active);
        }

        if (afterCursor is not null)
        {
            var cursorCreatedAt = afterCursor.CreatedAt;
            query = query.Where(f => f.CreatedAt > cursorCreatedAt);
        }

        var items = await query.OrderBy(f => f.CreatedAt).Take(limit + 1).ToListAsync(cancellationToken);

        var hasMore = items.Count > limit;
        if (hasMore)
        {
            items.RemoveAt(items.Count - 1);
        }

        return new FundPageResult(items, hasMore);
    }

    public async Task<decimal> GetReservedOnAccountAsync(AccountId accountId, CancellationToken cancellationToken)
    {
        var reserved = await ActiveAllocations()
            .Where(a => a.AccountId == accountId)
            .SumAsync(a => a.Amount, cancellationToken);

        // An empty sum comes back as COALESCE(..., 0.0); a plain 0 keeps "balance − reserved" at the balance's scale.
        return reserved == 0m ? 0m : reserved;
    }

    public async Task<IReadOnlyDictionary<AccountId, decimal>> GetReservedOnAccountsAsync(
        IReadOnlyCollection<AccountId> accountIds, CancellationToken cancellationToken)
    {
        if (accountIds.Count == 0)
        {
            return new Dictionary<AccountId, decimal>();
        }

        var ids = accountIds.Distinct().ToList();
        var rows = await ActiveAllocations()
            .Where(a => a.AccountId != null && ids.Contains(a.AccountId!.Value) && a.Amount != 0m)
            .GroupBy(a => a.AccountId)
            .Select(g => new { AccountId = g.Key, Reserved = g.Sum(a => a.Amount) })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.AccountId!.Value, r => r.Reserved);
    }

    public async Task<IReadOnlyList<AccountReservation>> GetReservedByAccountAsync(CancellationToken cancellationToken)
    {
        var rows = await ActiveAllocations()
            .Where(a => a.Amount != 0m && a.AccountId != null)
            .GroupBy(a => new { a.WalletId, a.AccountId, a.CurrencyId })
            .Select(g => new { g.Key.WalletId, g.Key.AccountId, g.Key.CurrencyId, Reserved = g.Sum(a => a.Amount) })
            .ToListAsync(cancellationToken);

        return rows.Select(r => new AccountReservation(r.WalletId, r.AccountId!.Value, r.CurrencyId, r.Reserved)).ToList();
    }

    private IQueryable<Fund> WithChildren() =>
        dbContext.Funds
            .Include(f => f.Allocations)
            .Include(f => f.LinkedReleases)
            .Include(f => f.Spendings)
            .AsSplitQuery();

    /// <summary>
    /// The positions of active funds. The per-account sums above take the addressed positions of an account as amounts in the
    /// account currency — true while the public write creates only those (#157); the coverage of positions in another currency
    /// and of general positions (ADR-0032 §3) replaces these sums in #158.
    /// </summary>
    private IQueryable<FundAllocation> ActiveAllocations() =>
        from allocation in dbContext.FundAllocations
        join fund in dbContext.Funds on allocation.FundId equals fund.Id
        where fund.Status == FundStatus.Active
        select allocation;
}
