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
}
