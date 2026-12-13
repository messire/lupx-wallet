using LupexWallet.Planning.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>Implementation of the R4 read port for Reporting (ADR-0020 §5) over the FinancialPlan repository.</summary>
public sealed class FinancialPlansSource(IFinancialPlanRepository repository, FinancialPlanReferences references) : IFinancialPlansSource
{
    public async Task<FinancialPlanDefinitionView?> GetActiveAsync(CancellationToken cancellationToken) =>
        await repository.GetActiveAsync(cancellationToken) is { } plan
            ? await references.DefinitionAsync(plan, withSources: false, cancellationToken)
            : null;

    public async Task<FinancialPlanDefinitionView?> GetWithSourcesAsync(Guid id, CancellationToken cancellationToken) =>
        await repository.GetAsync(new FinancialPlanId(id), cancellationToken) is { } plan
            ? await references.DefinitionAsync(plan, withSources: true, cancellationToken)
            : null;

    public async Task<FinancialPlanBaselineView?> GetRevisionAsync(Guid id, int? number, CancellationToken cancellationToken)
    {
        var planId = new FinancialPlanId(id);
        if (number is not { } wanted)
        {
            if (await repository.GetAsync(planId, cancellationToken) is not { LatestRevision: > 0 } plan)
            {
                return null;
            }

            wanted = plan.LatestRevision;
        }

        var revision = await repository.GetRevisionAsync(planId, wanted, cancellationToken);
        if (revision is null)
        {
            return null;
        }

        var dto = SavedFinancialPlanRevisionDto.FromDomain(revision);
        return new FinancialPlanBaselineView(dto.Number, dto.ApprovedAt, dto.AsOf, dto.Expansion);
    }
}
