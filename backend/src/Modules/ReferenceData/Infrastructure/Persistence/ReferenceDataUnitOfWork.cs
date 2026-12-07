using LupexWallet.ReferenceData.Application;
using LupexWallet.ReferenceData.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LupexWallet.ReferenceData.Infrastructure;

public sealed class ReferenceDataUnitOfWork(ReferenceDataDbContext dbContext) : IReferenceDataUnitOfWork
{
    private const string UniqueViolationSqlState = "23505";
    private const string CurrencyCodeIndexName = "ux_currencies_code";

    /// <summary>Partial unique index on active siblings (migration <c>OperationTypeHierarchy</c>), a backstop of the tree check.</summary>
    public const string OperationTypeSiblingNameIndexName = "ux_operation_types_active_sibling_name";

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: UniqueViolationSqlState, ConstraintName: CurrencyCodeIndexName })
        {
            // Concurrent activation of the same code: the pre-check passed for both requests.
            var code = ex.Entries.Select(e => e.Entity).OfType<Currency>().FirstOrDefault()?.Code ?? string.Empty;
            throw new CurrencyCodeAlreadyExistsException(code);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: UniqueViolationSqlState, ConstraintName: OperationTypeSiblingNameIndexName })
        {
            var name = ex.Entries.Select(e => e.Entity).OfType<OperationType>().FirstOrDefault()?.Name ?? string.Empty;
            throw new OperationTypeNameConflictException(name);
        }
    }

    public async Task LockOperationTypeTreeAsync(LupexWallet.SharedKernel.OperationKind behavior, CancellationToken cancellationToken)
    {
        var lockKey = OperationTypeTreeLockKey(behavior);
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", cancellationToken);
    }

    public async Task LockOperationTypeTreeSharedAsync(LupexWallet.SharedKernel.OperationKind behavior, CancellationToken cancellationToken)
    {
        var lockKey = OperationTypeTreeLockKey(behavior);
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock_shared(hashtextextended({lockKey}, 0))", cancellationToken);
    }

    private static string OperationTypeTreeLockKey(LupexWallet.SharedKernel.OperationKind behavior) => "operation-type-tree:" + behavior;

    public async Task LockCurrencyCodeAsync(string code, CancellationToken cancellationToken)
    {
        var lockKey = LockKey(code);
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({lockKey}))", cancellationToken);
    }

    public async Task LockCurrencyCodeSharedAsync(string code, CancellationToken cancellationToken)
    {
        var lockKey = LockKey(code);
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock_shared(hashtext({lockKey}))", cancellationToken);
    }

    private static string LockKey(string code) => "currency:" + code.Trim().ToUpperInvariant();
}
