using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;

namespace LupexWallet.Planning.Infrastructure;

/// <summary>Implementation of the read port for Reporting (ADR-0024 §3) over the FinancialPlan repository.</summary>
public sealed class FinancialPlansSource(IFinancialPlanRepository repository, FinancialPlanReferences references) : IFinancialPlansSource
{
    public async Task<IReadOnlyList<FinancialPlanDefinitionView>> ListOpenAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var result = new List<FinancialPlanDefinitionView>();
        foreach (var plan in await repository.ListOpenAsync(from, to, cancellationToken))
        {
            result.Add(await references.DefinitionAsync(plan, withSources: false, cancellationToken));
        }

        return result;
    }

    public async Task<FinancialPlanDefinitionView?> GetWithSourcesAsync(Guid id, CancellationToken cancellationToken) =>
        await repository.GetAsync(new FinancialPlanId(id), cancellationToken) is { } plan
            ? await references.DefinitionAsync(plan, withSources: true, cancellationToken)
            : null;

    public async Task<FinancialPlanBaselineView?> GetRevisionAsync(Guid id, int? number, CancellationToken cancellationToken)
    {
        var planId = new FinancialPlanId(id);
        var approved = (await repository.ListRevisionsAsync(planId, cancellationToken))
            .Where(r => r.Kind == FinancialPlanRevisionKind.Approved)
            .ToList();
        var revision = number is { } wanted ? approved.FirstOrDefault(r => r.Number == wanted) : approved.MaxBy(r => r.Number);
        if (revision is null)
        {
            return null;
        }

        var dto = SavedFinancialPlanRevisionDto.FromDomain(revision);
        return new FinancialPlanBaselineView(dto.Number, dto.ApprovedAt!.Value, dto.AsOf, dto.Expansion!);
    }
}
