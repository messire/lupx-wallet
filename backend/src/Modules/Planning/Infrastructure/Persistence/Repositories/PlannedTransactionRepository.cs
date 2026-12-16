using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Planning.Infrastructure;

public sealed class PlannedTransactionRepository(PlanningDbContext dbContext) : IPlannedTransactionRepository
{
    private IQueryable<PlannedTransaction> WithChildren =>
        dbContext.PlannedTransactions.Include(x => x.Overrides).Include(x => x.Executions).Include(x => x.AmountChanges).AsSplitQuery();

    public void Add(PlannedTransaction plan) => dbContext.PlannedTransactions.Add(plan);

    public void Remove(PlannedTransaction plan) => dbContext.PlannedTransactions.Remove(plan);

    public Task<PlannedTransaction?> GetByIdAsync(PlannedTransactionId id, CancellationToken cancellationToken) =>
        WithChildren.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<(bool Exists, WalletId? WalletId)> FindWalletIdAsync(PlannedTransactionId id, CancellationToken cancellationToken)
    {
        var row = await dbContext.PlannedTransactions.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new { x.WalletId })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null ? (false, null) : (true, row.WalletId);
    }

    public async Task<PlannedTransaction?> GetForUpdateAsync(PlannedTransactionId id, CancellationToken cancellationToken)
    {
        // Row lock held until the command's transaction ends (TransactionBehavior).
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM planning.planned_transactions WHERE id = {id.Value} FOR UPDATE", cancellationToken);
        return await GetByIdAsync(id, cancellationToken);
    }

    public async Task<PlannedTransactionPageResult> ListAsync(
        PlannedTransactionStatus? status, PlannedTransactionCursor? afterCursor, int limit, CancellationToken cancellationToken)
    {
        var query = WithChildren;
        if (status is { } value)
        {
            query = query.Where(x => x.Status == value);
        }

        if (afterCursor is not null)
        {
            // CreatedAt has microsecond precision; like the other lists, ties are not expected for a single user.
            var createdAt = afterCursor.CreatedAt;
            query = query.Where(x => x.CreatedAt > createdAt);
        }

        var items = await query
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);

        var hasMore = items.Count > limit;
        return new PlannedTransactionPageResult(hasMore ? items.Take(limit).ToList() : items, hasMore);
    }

    public async Task<IReadOnlyList<PlannedTransaction>> ListAllAsync(PlannedTransactionId? onlyId, CancellationToken cancellationToken)
    {
        var query = WithChildren.AsNoTracking();
        if (onlyId is { } id)
        {
            query = query.Where(x => x.Id == id);
        }

        return await query.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PlannedTransaction>> ListByWalletAsync(WalletId walletId, CancellationToken cancellationToken) =>
        await WithChildren.Where(x => x.WalletId == walletId).ToListAsync(cancellationToken);
}

public sealed class PlanningUnitOfWork(PlanningDbContext dbContext, DbContextOptions<PlanningDbContext> options) : IPlanningUnitOfWork
{
    public Task AcquireWalletLockAsync(WalletId walletId, CancellationToken cancellationToken) =>
        LupexWallet.BuildingBlocks.Infrastructure.WalletAdvisoryLock.AcquireAsync(dbContext.Database, walletId, cancellationToken);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // R4: the version token of a financial plan changed between the read and the write.
            throw new FinancialPlanModifiedConcurrentlyException(ex);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.ExclusionViolation, ConstraintName: FinancialPlanConfiguration.OpenPeriodGuard })
        {
            // #114 (ADR-0024 §2): the database guard saw an overlap the command's own check missed (a write past the lock). The
            // command's transaction is aborted and rolls back; the conflicts are read again in a new transaction so that the
            // answer is the same 409 naming the plans and months; none left (archived/deleted meanwhile) — 409 «changed concurrently».
            var conflicts = await ConflictsOutsideTransactionAsync(cancellationToken);
            throw conflicts.Count > 0
                ? new FinancialPlanPeriodOverlapException(conflicts)
                : new FinancialPlanModifiedConcurrentlyException(ex);
        }
    }

    private async Task<IReadOnlyList<FinancialPlanPeriodConflict>> ConflictsOutsideTransactionAsync(CancellationToken cancellationToken)
    {
        var plans = dbContext.ChangeTracker.Entries<FinancialPlan>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified && e.Entity.OccupiesPeriod)
            .Select(e => e.Entity)
            .ToList();
        using var suppress = new System.Transactions.TransactionScope(
            System.Transactions.TransactionScopeOption.Suppress, System.Transactions.TransactionScopeAsyncFlowOption.Enabled);
        await using var fresh = new PlanningDbContext(options);
        var repository = new FinancialPlanRepository(fresh);
        var conflicts = new List<FinancialPlanPeriodConflict>();
        foreach (var plan in plans)
        {
            conflicts.AddRange(await repository.ListPeriodConflictsAsync(plan.Id, plan.Scope, plan.PeriodFrom, plan.PeriodTo, cancellationToken));
        }

        return conflicts.DistinctBy(c => c.PlanId).ToList();
    }
}
