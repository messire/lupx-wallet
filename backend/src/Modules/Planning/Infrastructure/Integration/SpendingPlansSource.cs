using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>ISpendingPlansSource for Reporting's spending-plan read model (ADR-0019 §1): one query per call.</summary>
public sealed class SpendingPlansSource(PlanningDbContext dbContext) : ISpendingPlansSource
{
    public async Task<IReadOnlyList<SpendingPlanParameters>> ListAsync(CancellationToken cancellationToken) =>
        (await dbContext.SpendingPlans.AsNoTracking().Where(p => p.DeletedAt == null).ToListAsync(cancellationToken))
        .Select(ToParameters)
        .ToList();

    public async Task<SpendingPlanParameters?> GetAsync(SpendingPlanId id, CancellationToken cancellationToken)
    {
        var plan = await dbContext.SpendingPlans.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == id && p.DeletedAt == null, cancellationToken);
        return plan is null ? null : ToParameters(plan);
    }

    private static SpendingPlanParameters ToParameters(SpendingPlan p) => new(
        p.Id, p.Name, p.CurrencyId, p.Amount, p.StartDate, p.EndDate, p.FinishedOn,
        p.WalletIds.ToList(), p.OperationTypeIds.ToList(), p.CreatedAt, p.UpdatedAt);
}
