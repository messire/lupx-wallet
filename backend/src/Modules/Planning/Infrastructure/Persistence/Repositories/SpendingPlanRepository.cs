using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Planning.Infrastructure;

public sealed class SpendingPlanRepository(PlanningDbContext dbContext) : ISpendingPlanRepository
{
    private IQueryable<SpendingPlan> Live => dbContext.SpendingPlans.Where(p => p.DeletedAt == null);

    public void Add(SpendingPlan plan) => dbContext.SpendingPlans.Add(plan);

    public Task<SpendingPlan?> GetAsync(SpendingPlanId id, CancellationToken cancellationToken) =>
        Live.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<SpendingPlan?> GetForUpdateAsync(SpendingPlanId id, CancellationToken cancellationToken)
    {
        // Row lock held until the command's transaction ends (TransactionBehavior).
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM planning.spending_plans WHERE id = {id.Value} FOR UPDATE", cancellationToken);
        return await Live.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyList<SpendingPlan>> ListAsync(CancellationToken cancellationToken) =>
        await Live.AsNoTracking()
            .OrderByDescending(p => p.StartDate).ThenByDescending(p => p.CreatedAt).ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);
}
