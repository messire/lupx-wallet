using LupexWallet.Budgeting.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Budgeting.Application;

/// <summary>A budget of the month in the selection view (id, currency and the categories it limits).</summary>
public sealed record BudgetSelectionBudgetDto(Guid BudgetId, Guid CurrencyId, IReadOnlyList<Guid> ExpenseCategoryIds, bool IsEffective);

/// <summary>GET /budget-selections/{month} (ADR-0020 §2, R1b): the explicit choice and how the forecast uses the budgets.</summary>
public sealed record BudgetMonthSelectionDto(
    Guid Id,
    string Month,
    BudgetSelectionMode Mode,
    BudgetSelectionStatus Status,
    IReadOnlyList<Guid> SelectedBudgetIds,
    IReadOnlyList<Guid> EffectiveBudgetIds,
    IReadOnlyList<Guid> ConflictCategoryIds,
    IReadOnlyList<Guid> MissingBudgetIds,
    IReadOnlyList<BudgetSelectionBudgetDto> Budgets,
    DateTimeOffset? UpdatedAt);

/// <summary>Reads the budgets and the selection of one month and resolves them by <see cref="BudgetSelectionPolicy"/>.</summary>
public sealed class BudgetSelectionReader(IBudgetRepository budgets, IBudgetMonthSelectionRepository selections)
{
    public static BudgetSelectionCandidate ToCandidate(Budget budget) =>
        new(budget.Id, budget.CurrencyId, budget.Limits.Select(l => l.ExpenseCategoryId).ToList());

    public async Task<BudgetMonthSelectionDto> ReadAsync(BudgetMonth month, CancellationToken cancellationToken)
    {
        var monthBudgets = await budgets.ListByMonthRangeAsync(month.FirstDay, month.FirstDay, cancellationToken);
        var selection = (await selections.ListByMonthRangeAsync(month.FirstDay, month.FirstDay, cancellationToken)).FirstOrDefault();
        return ToDto(month, monthBudgets, selection);
    }

    public static BudgetMonthSelectionDto ToDto(BudgetMonth month, IReadOnlyList<Budget> monthBudgets, BudgetMonthSelection? selection)
    {
        var resolution = BudgetSelectionPolicy.Resolve(month.FirstDay, monthBudgets.Select(ToCandidate).ToList(), selection?.BudgetIds);
        var effective = resolution.EffectiveBudgetIds.ToHashSet();
        return new BudgetMonthSelectionDto(
            BudgetMonthSelection.IdFor(month),
            month.ToString(),
            resolution.Mode,
            resolution.Status,
            resolution.SelectedBudgetIds.Select(b => b.Value).ToList(),
            resolution.EffectiveBudgetIds.Select(b => b.Value).ToList(),
            resolution.ConflictCategoryIds.Select(c => c.Value).ToList(),
            resolution.MissingBudgetIds.Select(b => b.Value).ToList(),
            monthBudgets
                .Select(b => new BudgetSelectionBudgetDto(
                    b.Id.Value, b.CurrencyId.Value, b.Limits.Select(l => l.ExpenseCategoryId.Value).Order().ToList(), effective.Contains(b.Id)))
                .ToList(),
            selection?.UpdatedAt);
    }
}

public sealed record GetBudgetMonthSelectionQuery(string Month) : IRequest<BudgetMonthSelectionDto>, IQuery<BudgetMonthSelectionDto>;

public sealed class GetBudgetMonthSelectionQueryHandler(BudgetSelectionReader reader)
    : IRequestHandler<GetBudgetMonthSelectionQuery, BudgetMonthSelectionDto>
{
    public Task<BudgetMonthSelectionDto> Handle(GetBudgetMonthSelectionQuery request, CancellationToken cancellationToken) =>
        reader.ReadAsync(BudgetMonth.Parse(request.Month), cancellationToken);
}

/// <summary>
/// PUT /budget-selections/{month} (ADR-0020 §2, R1b): the explicit set of the month's budgets; an empty list returns the month
/// to the automatic mode. Every id must be a budget of the month; the chosen budgets must not limit the same category (400).
/// </summary>
public sealed record SetBudgetMonthSelectionCommand(string Month, IReadOnlyList<Guid> BudgetIds)
    : IRequest<BudgetMonthSelectionDto>, ICommand<BudgetMonthSelectionDto>;

public sealed class SetBudgetMonthSelectionCommandHandler(
    IBudgetRepository budgets,
    IBudgetMonthSelectionRepository selections,
    IExpenseCategoryRepository categories,
    IBudgetingUnitOfWork unitOfWork) : IRequestHandler<SetBudgetMonthSelectionCommand, BudgetMonthSelectionDto>
{
    public async Task<BudgetMonthSelectionDto> Handle(SetBudgetMonthSelectionCommand request, CancellationToken cancellationToken)
    {
        var month = BudgetMonth.Parse(request.Month);
        var selection = await selections.GetForUpdateAsync(month.FirstDay, cancellationToken);
        var monthBudgets = await budgets.ListByMonthRangeAsync(month.FirstDay, month.FirstDay, cancellationToken);
        var ids = request.BudgetIds.Distinct().Select(id => new BudgetId(id)).ToList();

        if (ids.Count == 0)
        {
            if (selection is not null)
            {
                selection.MarkAsCleared();
                selections.Remove(selection);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }

            return BudgetSelectionReader.ToDto(month, monthBudgets, null);
        }

        var byId = monthBudgets.ToDictionary(b => b.Id);
        var unknown = ids.Where(id => !byId.ContainsKey(id)).ToList();
        if (unknown.Count > 0)
        {
            throw new BudgetSelectionUnknownBudgetException(unknown[0].Value, month.ToString());
        }

        var overlaps = BudgetSelectionPolicy.Overlaps(ids.Select(id => BudgetSelectionReader.ToCandidate(byId[id])));
        if (overlaps.Count > 0)
        {
            var names = (await categories.GetAllAsync(cancellationToken)).ToDictionary(c => c.Id, c => c.Name);
            throw new BudgetSelectionOverlapException(string.Join(", ", overlaps.Select(c => $"«{names.GetValueOrDefault(c, c.Value.ToString())}»")));
        }

        if (selection is null)
        {
            selection = BudgetMonthSelection.Create(month, ids);
            selections.Add(selection);
        }
        else
        {
            selection.Replace(ids);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return BudgetSelectionReader.ToDto(month, monthBudgets, selection);
    }
}
