using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Operations.Infrastructure;

public sealed class OperationRepository(OperationsDbContext dbContext) : IOperationRepository
{
    private const string AmountField = "_amount";
    private const string AppliedDeltaField = "_appliedDeltaAmount";

    public void Add(Operation operation) => dbContext.Operations.Add(operation);

    public Task<Operation?> GetByIdAsync(OperationId id, CancellationToken cancellationToken) =>
        dbContext.Operations.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<WalletId?> FindWalletIdAsync(OperationId id, CancellationToken cancellationToken)
    {
        var walletIds = await dbContext.Operations
            .AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => x.WalletId)
            .ToListAsync(cancellationToken);

        return walletIds.Count == 0 ? null : walletIds[0];
    }

    public async Task<OperationPageResult> ListAsync(
        OperationListFilter filter, OperationCursor? afterCursor, int limit, CancellationToken cancellationToken)
    {
        // A zero correction is not shown (ADR-0003, §6); GetByIdAsync still returns it.
        var query = dbContext.Operations
            .Where(x => !x.IsCorrection || EF.Property<decimal>(x, AmountField) != 0m);

        if (filter.WalletId is { } walletId)
        {
            query = query.Where(x => x.WalletId == walletId);
        }

        if (filter.AccountId is { } accountId)
        {
            query = query.Where(x => x.AccountId == accountId || x.SpillParts.Any(p => p.AccountId == accountId));
        }

        if (filter.OperationTypeId is { } operationTypeId)
        {
            query = query.Where(x => x.OperationTypeId == operationTypeId);
        }

        if (filter.DateFrom is { } dateFrom)
        {
            query = query.Where(x => x.OperationDate >= dateFrom);
        }

        if (filter.DateTo is { } dateTo)
        {
            query = query.Where(x => x.OperationDate <= dateTo);
        }

        if (afterCursor is not null)
        {
            var cursorDate = afterCursor.OperationDate;
            var cursorCreatedAt = afterCursor.CreatedAt;
            var cursorIsCorrection = afterCursor.IsCorrection;
            // Newest first: (operation_date, is_correction, created_at) descending — a mirror of the ascending ledger order.
            query = query.Where(x =>
                x.OperationDate < cursorDate ||
                (x.OperationDate == cursorDate && (
                    (!x.IsCorrection && cursorIsCorrection) ||
                    (x.IsCorrection == cursorIsCorrection && x.CreatedAt < cursorCreatedAt))));
        }

        var items = await query
            .OrderByDescending(x => x.OperationDate)
            .ThenByDescending(x => x.IsCorrection)
            .ThenByDescending(x => x.CreatedAt)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);

        var hasMore = items.Count > limit;
        if (hasMore)
        {
            items.RemoveAt(items.Count - 1);
        }

        return new OperationPageResult(items, hasMore);
    }

    public async Task<IReadOnlyList<Operation>> GetCorrectionsAsync(WalletId walletId, CancellationToken cancellationToken) =>
        await dbContext.Operations
            .Where(x => x.WalletId == walletId && x.IsCorrection)
            .OrderBy(x => x.OperationDate)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Operation>> GetCorrectionsAsync(AccountId accountId, CancellationToken cancellationToken) =>
        await dbContext.Operations
            .Where(x => x.AccountId == accountId && x.IsCorrection)
            .OrderBy(x => x.OperationDate)
            .ToListAsync(cancellationToken);

    public Task<Operation?> GetCorrectionAsync(AccountId accountId, DateOnly operationDate, CancellationToken cancellationToken) =>
        dbContext.Operations.FirstOrDefaultAsync(
            x => x.AccountId == accountId && x.IsCorrection && x.OperationDate == operationDate, cancellationToken);

    public async Task<IReadOnlyList<WalletLedgerEntry>> GetAccountLedgerAsync(
        AccountId accountId, IReadOnlyCollection<OperationId> excludingIds, DateOnly? throughDate, CancellationToken cancellationToken)
    {
        var operations = dbContext.Operations
            .AsNoTracking()
            .Where(x => !x.IsCorrection && x.DeletedAt == null);

        if (throughDate is { } bound)
        {
            operations = operations.Where(x => x.OperationDate <= bound);
        }

        if (excludingIds.Count > 0)
        {
            // A List, not an array: with C# 14 (SDK 10+) Contains on an array binds to the ReadOnlySpan overload, which
            // EF Core cannot evaluate as a query parameter; List<T>.Contains is an instance method and is unaffected.
            var excluded = excludingIds.ToList();
            operations = operations.Where(x => !excluded.Contains(x.Id));
        }

        var own = await operations
            .Where(x => x.AccountId == accountId)
            .Select(x => new { x.OperationDate, Delta = EF.Property<decimal>(x, AppliedDeltaField) })
            .ToListAsync(cancellationToken);

        var parts = await operations
            .SelectMany(x => x.SpillParts.Where(p => p.AccountId == accountId).Select(p => new { x.OperationDate, Delta = p.Amount }))
            .ToListAsync(cancellationToken);

        return own.Concat(parts).Select(x => new WalletLedgerEntry(x.OperationDate, x.Delta)).ToList();
    }

    public Task<bool> AnyCorrectionsAsync(AccountId accountId, CancellationToken cancellationToken) =>
        dbContext.Operations.AnyAsync(x => x.AccountId == accountId && x.IsCorrection, cancellationToken);

    public async Task<IReadOnlyList<AccountId>> GetAccountIdsWithCorrectionsAsync(WalletId walletId, CancellationToken cancellationToken) =>
        await dbContext.Operations
            .Where(x => x.WalletId == walletId && x.IsCorrection)
            .Select(x => x.AccountId)
            .Distinct()
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<WalletId>> GetWalletIdsWithCorrectionsAsync(CancellationToken cancellationToken) =>
        await dbContext.Operations
            .Where(x => x.IsCorrection)
            .Select(x => x.WalletId)
            .Distinct()
            .ToListAsync(cancellationToken);

    public void RemoveCorrection(Operation correction)
    {
        if (!correction.IsCorrection)
        {
            throw new InvalidOperationException("Only a balance correction can be removed physically.");
        }

        dbContext.Operations.Remove(correction);
    }
}
