using LupexWallet.Debts.Application;
using LupexWallet.Debts.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Debts.Infrastructure;

public sealed class LoanRepository(DebtsDbContext dbContext) : ILoanRepository
{
    public void Add(Loan loan) => dbContext.Loans.Add(loan);

    public void Remove(Loan loan) => dbContext.Loans.Remove(loan);

    public Task<Loan?> GetByIdAsync(LoanId id, CancellationToken cancellationToken) =>
        dbContext.Loans.AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<Loan?> GetForUpdateAsync(LoanId id, CancellationToken cancellationToken)
    {
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM debts.loans WHERE id = {id.Value} FOR UPDATE", cancellationToken);
        return await GetByIdAsync(id, cancellationToken);
    }

    public async Task<PageResult<Loan>> ListAsync(
        string? creditorName, DateTimeOffset? afterCreatedAt, int limit, CancellationToken cancellationToken)
    {
        var query = dbContext.Loans.AsNoTracking().AsSplitQuery();
        if (!string.IsNullOrWhiteSpace(creditorName))
        {
            // Stored names are trimmed (ck_loans_creditor_name); the filter ignores case (issue #140). Case is folded here,
            // the same way as in ListCreditorNamesAsync, not by lower() of the database: that follows the database
            // LC_CTYPE (with "C" it leaves non-ASCII letters as they are), so one suggestion would not find the loans
            // that spell the name in another case.
            var trimmed = creditorName.Trim();
            var storedNames = await dbContext.Loans.AsNoTracking()
                .Select(x => x.CreditorName).Distinct().ToListAsync(cancellationToken);
            var spellings = storedNames
                .Where(name => string.Equals(name.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
                .ToList();
            query = query.Where(x => spellings.Contains(x.CreditorName));
        }

        if (afterCreatedAt is { } after)
        {
            query = query.Where(x => x.CreatedAt > after);
        }

        var items = await query.OrderBy(x => x.CreatedAt).Take(limit + 1).ToListAsync(cancellationToken);
        return Paging.ToPage(items, limit);
    }

    public async Task<IReadOnlyList<string>> ListCreditorNamesAsync(CancellationToken cancellationToken)
    {
        var rows = await dbContext.Loans.AsNoTracking()
            .Select(x => new { x.CreditorName, x.UpdatedAt })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(x => x.CreditorName.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(x => x.UpdatedAt).First().CreditorName.Trim())
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

public sealed class DebtsUnitOfWork(DebtsDbContext dbContext) : IDebtsUnitOfWork
{
    public Task SaveChangesAsync(CancellationToken cancellationToken) => dbContext.SaveChangesAsync(cancellationToken);
}

internal static class Paging
{
    public static PageResult<T> ToPage<T>(List<T> items, int limit)
    {
        var hasMore = items.Count > limit;
        if (hasMore)
        {
            items.RemoveAt(items.Count - 1);
        }

        return new PageResult<T>(items, hasMore);
    }
}
