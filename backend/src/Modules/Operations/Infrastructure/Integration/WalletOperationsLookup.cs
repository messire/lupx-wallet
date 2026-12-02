using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Operations.Infrastructure;

public sealed class WalletOperationsLookup(OperationsDbContext dbContext) : IWalletOperationsLookup
{
    private const string AppliedDeltaField = "_appliedDeltaAmount";

    public async Task<IReadOnlyList<DailyOperationsDelta>> GetDailyDeltasUpToAsync(
        WalletId walletId, DateOnly throughDate, CancellationToken cancellationToken)
    {
        // Группировка/суммирование по дате выполняется в памяти (не через LINQ GroupBy+Sum
        // в БД) — EF.Property на приватном backing field (_appliedDeltaAmount) надежно
        // транслируется в простой SELECT-проекции, но не гарантированно — в комбинации с
        // GroupBy/Sum на стороне Postgres/Npgsql. Объём операций одного кошелька в этом
        // приложении (личные финансы одного пользователя) не оправдывает риск.
        // Сортировка не нужна в самом SQL-запросе — строки все равно перегруппировываются
        // и пересортировываются по датам в памяти ниже.
        // Soft-deleted rows are excluded explicitly (ADR-0002, §3): no global query filter,
        // because history/usage probes must still see them.
        var rows = await dbContext.Operations
            .Where(x => x.WalletId == walletId && x.OperationDate <= throughDate && x.DeletedAt == null)
            .Select(x => new { x.OperationDate, Amount = EF.Property<decimal>(x, AppliedDeltaField) })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(x => x.OperationDate)
            .Select(g => new DailyOperationsDelta(g.Key, g.Sum(x => x.Amount)))
            .OrderBy(x => x.OperationDate)
            .ToList();
    }

    /// <summary>
    /// ADR-0013 §3, §8: the daily deltas of one account — AppliedDelta of the non-deleted operations on the account
    /// (balance corrections and transfer legs included) plus the spill parts taken from it by non-deleted operations,
    /// all in the account currency. Grouped in memory, as above.
    /// </summary>
    public async Task<IReadOnlyList<DailyOperationsDelta>> GetDailyAccountDeltasUpToAsync(
        AccountId accountId, DateOnly throughDate, CancellationToken cancellationToken)
    {
        var operations = dbContext.Operations
            .AsNoTracking()
            .Where(x => x.OperationDate <= throughDate && x.DeletedAt == null);

        var own = await operations
            .Where(x => x.AccountId == accountId)
            .Select(x => new { x.OperationDate, Amount = EF.Property<decimal>(x, AppliedDeltaField) })
            .ToListAsync(cancellationToken);

        var parts = await operations
            .SelectMany(x => x.SpillParts.Where(p => p.AccountId == accountId).Select(p => new { x.OperationDate, p.Amount }))
            .ToListAsync(cancellationToken);

        return own.Concat(parts)
            .GroupBy(x => x.OperationDate)
            .Select(g => new DailyOperationsDelta(g.Key, g.Sum(x => x.Amount)))
            .OrderBy(x => x.OperationDate)
            .ToList();
    }
}
