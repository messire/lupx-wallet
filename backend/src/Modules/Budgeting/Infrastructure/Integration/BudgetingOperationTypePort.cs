using LupexWallet.Budgeting.Application;
using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Budgeting.Infrastructure;

/// <summary>
/// ADR-0018 §1, §5 п. 3; ADR-0010 §5 (#141): Budgeting implementation of the ReferenceData port — the expense category each
/// operation type belongs to by branches of the current tree (the nearest explicitly assigned node among the type and
/// its ancestors; one category at most), the same resolution as the budget execution. ReferenceData uses it for the usage
/// card and to reject a merge whose source is in a category the target is not in; the membership itself is never
/// changed by ReferenceData.
/// </summary>
public sealed class BudgetingOperationTypePort(ExpenseCategoryMembershipReader membershipReader) : IOperationTypeBudgetMembershipPort
{
    public async Task<IReadOnlyDictionary<OperationTypeId, OperationTypeBudgetCategory>> GetAsync(
        IReadOnlyCollection<OperationTypeId> operationTypeIds, CancellationToken cancellationToken)
    {
        var membership = await membershipReader.ReadAsync(cancellationToken);
        var categories = membership.Categories.ToDictionary(c => c.Id);

        var result = new Dictionary<OperationTypeId, OperationTypeBudgetCategory>();
        foreach (var typeId in operationTypeIds.Distinct())
        {
            if (membership.CategoryOf(typeId) is { } categoryId && categories.TryGetValue(categoryId, out var category))
            {
                result[typeId] = new OperationTypeBudgetCategory(category.Id.Value, category.Name);
            }
        }

        return result;
    }
}
