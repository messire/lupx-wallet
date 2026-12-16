using System.Text.Json;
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

    public async Task<FinancialPlanDefinitionView?> GetWithSourcesAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await repository.GetAsync(new FinancialPlanId(id), cancellationToken) is not { } plan)
        {
            return null;
        }

        var history = await repository.ListRevisionsAsync(plan.Id, cancellationToken);
        return await references.DefinitionAsync(plan, withSources: true, cancellationToken, HistoryDirections(history));
    }

    public async Task<IReadOnlyList<FinancialPlanIntentView>> ListIntentsAsync(Guid id, CancellationToken cancellationToken) =>
        (await repository.ListIntentsAsync(new FinancialPlanId(id), cancellationToken))
        .Select(i => new FinancialPlanIntentView(
            i.Month, (FinancialPlanEntryKind)(int)i.Kind, i.SourceId, i.OccurrenceKey, i.OccurrenceDate, i.Amount,
            i.CurrencyId is { } currency ? new CurrencyId(currency) : null, i.State.ToString(), i.CapturedAsOf))
        .ToList();

    /// <summary>
    /// ADR-0024 §3 (#115): the direction of each planned transaction as the latest history record that knows it stored it (the
    /// definition of the plan after the change, <c>parameters.months[].entries[].direction</c>; approved revisions made before
    /// #114 store the same shape). The history is the only source of the direction of a deleted planned transaction.
    /// </summary>
    public static IReadOnlyDictionary<Guid, string> HistoryDirections(IReadOnlyList<FinancialPlanRevision> history)
    {
        var result = new Dictionary<Guid, string>();
        foreach (var revision in history.OrderByDescending(r => r.Number))
        {
            try
            {
                using var document = JsonDocument.Parse(revision.ParametersJson);
                if (!document.RootElement.TryGetProperty("months", out var months) || months.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var month in months.EnumerateArray())
                {
                    if (!month.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    foreach (var entry in entries.EnumerateArray())
                    {
                        if (entry.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String
                            && kind.GetString() == nameof(FinancialPlanEntryKind.PlannedTransaction)
                            && entry.TryGetProperty("sourceId", out var source) && source.TryGetGuid(out var sourceId)
                            && entry.TryGetProperty("direction", out var direction) && direction.ValueKind == JsonValueKind.String
                            && direction.GetString() is "Income" or "Expense")
                        {
                            result.TryAdd(sourceId, direction.GetString()!);
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // A record that cannot be read tells nothing about the direction.
            }
        }

        return result;
    }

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
