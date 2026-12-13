using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Planning.Infrastructure;

public sealed class FinancialPlanRepository(PlanningDbContext dbContext) : IFinancialPlanRepository
{
    /// <summary>Key of the transaction advisory lock of plan activation (any constant distinct from the wallet locks' space).</summary>
    private const long ActivationLockKey = 0x4C57_4650_4143_5456; // "LWFPACTV"

    private IQueryable<FinancialPlan> Live => dbContext.FinancialPlans.Where(p => p.DeletedAt == null);

    public void Add(FinancialPlan plan) => dbContext.FinancialPlans.Add(plan);

    public void AddRevision(FinancialPlanRevision revision) => dbContext.FinancialPlanRevisions.Add(revision);

    public Task<FinancialPlan?> GetAsync(FinancialPlanId id, CancellationToken cancellationToken) =>
        Live.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<FinancialPlan?> GetForUpdateAsync(FinancialPlanId id, CancellationToken cancellationToken)
    {
        // Row lock held until the command's transaction ends (TransactionBehavior).
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM planning.financial_plans WHERE id = {id.Value} FOR UPDATE", cancellationToken);
        return await Live.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
    }

    public Task<FinancialPlan?> GetActiveForUpdateAsync(CancellationToken cancellationToken) =>
        Live.FirstOrDefaultAsync(p => p.Status == FinancialPlanStatus.Active, cancellationToken);

    public Task<FinancialPlan?> GetActiveAsync(CancellationToken cancellationToken) =>
        Live.AsNoTracking().FirstOrDefaultAsync(p => p.Status == FinancialPlanStatus.Active, cancellationToken);

    public async Task<IReadOnlyList<FinancialPlan>> ListAsync(CancellationToken cancellationToken) =>
        await Live.AsNoTracking()
            .OrderBy(p => p.Status == FinancialPlanStatus.Active ? 0 : p.Status == FinancialPlanStatus.Draft ? 1 : 2)
            .ThenByDescending(p => p.PeriodFrom).ThenByDescending(p => p.CreatedAt).ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<FinancialPlanRevision>> ListRevisionsAsync(FinancialPlanId id, CancellationToken cancellationToken) =>
        await dbContext.FinancialPlanRevisions.AsNoTracking().Where(r => r.FinancialPlanId == id).OrderBy(r => r.Number)
            .ToListAsync(cancellationToken);

    public Task<FinancialPlanRevision?> GetRevisionAsync(FinancialPlanId id, int number, CancellationToken cancellationToken) =>
        dbContext.FinancialPlanRevisions.AsNoTracking()
            .FirstOrDefaultAsync(r => r.FinancialPlanId == id && r.Number == number, cancellationToken);

    public Task AcquireActivationLockAsync(CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({ActivationLockKey})", cancellationToken);
}
