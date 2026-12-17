using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Operations.Infrastructure;

/// <summary>Transactions with their postings (ADR-0014 §1); every filter by wallet or account looks at the postings.</summary>
public sealed class OperationRepository(OperationsDbContext dbContext) : IOperationRepository
{
    private const string AmountField = "_amount";
    private const OperationKind Correction = OperationKind.StatedBalanceCorrection;

    private const string LikeEscape = "\\";

    public void Add(Operation operation) => dbContext.Operations.Add(operation);

    /// <summary>
    /// Issue #130: one row per lower(description) — its most recent spelling (DISTINCT ON, latest operation date and
    /// creation first) — of non-deleted transactions of the type; prefix matches first, then the most recent use.
    /// Served by ix_transactions_operation_type; the set of one category is small, no text index is needed.
    /// </summary>
    public async Task<IReadOnlyList<string>> GetDescriptionSuggestionsAsync(
        OperationTypeId operationTypeId, string? query, int limit, CancellationToken cancellationToken)
    {
        var typeId = operationTypeId.Value;
        // Critic M5: the pattern is escaped with a backslash — the same escape character as the list search (ESCAPE '\'), never ESCAPE ''
        // (that turns escaping off, so «50%» or «a_b» were never suggested).
        var escaped = EscapeLike(query ?? string.Empty);
        var contains = $"%{escaped}%";
        var prefix = $"{escaped}%";
        var rows = await dbContext.Database
            .SqlQuery<string>($"""
                SELECT d.description AS "Value"
                FROM (
                    SELECT DISTINCT ON (lower(t.description)) t.description, t.operation_date, t.created_at
                    FROM operations.transactions t
                    WHERE t.operation_type_id = {typeId}
                      AND t.description IS NOT NULL
                      AND t.deleted_at IS NULL
                      AND t.description ILIKE {contains} ESCAPE '\'
                    ORDER BY lower(t.description), t.operation_date DESC, t.created_at DESC
                ) d
                ORDER BY (d.description ILIKE {prefix} ESCAPE '\') DESC, d.operation_date DESC, d.created_at DESC, d.description
                LIMIT {limit}
                """)
            .ToListAsync(cancellationToken);
        return rows;
    }

    /// <summary>Escapes the LIKE wildcards (%, _) and the escape character itself: the text is matched literally.</summary>
    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public Task<Operation?> GetByIdAsync(OperationId id, CancellationToken cancellationToken) =>
        dbContext.Operations.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<Operation?> FindByTransferPostingIdAsync(Guid postingId, CancellationToken cancellationToken) =>
        dbContext.Operations.FirstOrDefaultAsync(
            x => x.Kind == OperationKind.Transfer && x.Postings.Any(p => p.Id == postingId), cancellationToken);

    public async Task<IReadOnlyList<WalletId>?> FindWalletIdsAsync(OperationId id, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Operations
            .AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new { Exists = true, Wallets = x.Postings.Select(p => p.WalletId).ToList() })
            .ToListAsync(cancellationToken);

        return rows.Count == 0 ? null : rows[0].Wallets.Distinct().ToList();
    }

    public async Task<OperationPageResult> ListAsync(
        OperationListFilter filter, OperationCursor? afterCursor, int limit, CancellationToken cancellationToken)
    {
        // A zero correction is not shown (ADR-0003, §6); GetByIdAsync still returns it.
        var query = dbContext.Operations
            .Where(x => x.Kind != Correction || EF.Property<decimal>(x, AmountField) != 0m);

        if (filter.WalletId is { } walletId)
        {
            query = query.Where(x => x.Postings.Any(p => p.WalletId == walletId));
        }

        if (filter.AccountId is { } accountId)
        {
            query = query.Where(x => x.Postings.Any(p => p.AccountId == accountId));
        }

        if (filter.Kind is { } kind)
        {
            query = query.Where(x => x.Kind == kind);
        }

        if (filter.OperationTypeIds is { } operationTypeIds)
        {
            // ADR-0018: the whole branch of the type (resolved by ReferenceData).
            query = query.Where(OperationTypeIn(operationTypeIds));
        }
        else if (filter.OperationTypeId is { } operationTypeId)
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

        if (filter.Search is { Length: > 0 } search)
        {
            // Issue #130: a case-insensitive substring of the description, in the database (before the page is cut).
            var pattern = $"%{EscapeLike(search)}%";
            query = query.Where(x => x.Description != null && EF.Functions.ILike(x.Description, pattern, LikeEscape));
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
                    (x.Kind != Correction && cursorIsCorrection) ||
                    ((x.Kind == Correction) == cursorIsCorrection && x.CreatedAt < cursorCreatedAt))));
        }

        var items = await query
            .OrderByDescending(x => x.OperationDate)
            .ThenByDescending(x => x.Kind == Correction)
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
            .Where(x => x.Kind == Correction && x.Postings.Any(p => p.WalletId == walletId))
            .OrderBy(x => x.OperationDate)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Operation>> GetCorrectionsAsync(AccountId accountId, CancellationToken cancellationToken) =>
        await dbContext.Operations
            .Where(x => x.Kind == Correction && x.Postings.Any(p => p.AccountId == accountId))
            .OrderBy(x => x.OperationDate)
            .ToListAsync(cancellationToken);

    public Task<Operation?> GetCorrectionAsync(AccountId accountId, DateOnly operationDate, CancellationToken cancellationToken) =>
        dbContext.Operations.FirstOrDefaultAsync(
            x => x.Kind == Correction && x.OperationDate == operationDate && x.Postings.Any(p => p.AccountId == accountId),
            cancellationToken);

    public async Task<IReadOnlyList<WalletLedgerEntry>> GetAccountLedgerAsync(
        AccountId accountId, IReadOnlyCollection<OperationId> excludingIds, DateOnly? throughDate, CancellationToken cancellationToken)
    {
        var operations = dbContext.Operations
            .AsNoTracking()
            .Where(x => x.Kind != Correction && x.DeletedAt == null);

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

        var rows = await operations
            .SelectMany(x => x.Postings.Where(p => p.AccountId == accountId).Select(p => new { x.OperationDate, p.Amount }))
            .ToListAsync(cancellationToken);

        return rows.Select(x => new WalletLedgerEntry(x.OperationDate, x.Amount)).ToList();
    }

    public Task<bool> AnyCorrectionsAsync(AccountId accountId, CancellationToken cancellationToken) =>
        dbContext.Operations.AnyAsync(
            x => x.Kind == Correction && x.Postings.Any(p => p.AccountId == accountId), cancellationToken);

    public async Task<IReadOnlyList<AccountId>> GetAccountIdsWithCorrectionsAsync(WalletId walletId, CancellationToken cancellationToken) =>
        await dbContext.Operations
            .Where(x => x.Kind == Correction)
            .SelectMany(x => x.Postings)
            .Where(p => p.WalletId == walletId)
            .Select(p => p.AccountId)
            .Distinct()
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<WalletId>> GetWalletIdsWithCorrectionsAsync(CancellationToken cancellationToken) =>
        await dbContext.Operations
            .Where(x => x.Kind == Correction)
            .SelectMany(x => x.Postings)
            .Select(p => p.WalletId)
            .Distinct()
            .ToListAsync(cancellationToken);

    public void RemoveCorrection(Operation correction)
    {
        if (!correction.IsCorrection)
        {
            throw new InvalidOperationException("Only a stated-balance correction can be removed physically.");
        }

        dbContext.Operations.Remove(correction);
    }

    /// <summary>
    /// The operation type is one of <paramref name="ids"/> (a branch, ADR-0018): <c>t.id IN (SELECT … WHERE
    /// operation_type_id = ANY(@ids))</c> — one array parameter and one cached query plan for any branch size (review #65
    /// M7). EF Core 8 cannot translate <c>Contains</c> over a nullable value-converted id, hence the composable raw SQL
    /// subquery. An empty list matches nothing.
    /// </summary>
    private System.Linq.Expressions.Expression<Func<Operation, bool>> OperationTypeIn(IReadOnlyList<OperationTypeId> ids)
    {
        var values = ids.Select(id => id.Value).Distinct().ToArray();
        var matching = dbContext.Operations
            .FromSql($"SELECT * FROM operations.transactions WHERE operation_type_id = ANY({values})")
            .Select(o => o.Id);
        return x => matching.Contains(x.Id);
    }
}
