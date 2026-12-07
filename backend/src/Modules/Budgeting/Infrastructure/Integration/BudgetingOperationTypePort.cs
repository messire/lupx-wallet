using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace LupexWallet.Budgeting.Infrastructure;

/// <summary>
/// ADR-0018 §1, §5 п. 3: Budgeting implementation of the ReferenceData port — the expense category of each operation
/// type (active or not; a type is in one category at most, ADR-0010 §5). ReferenceData uses it to reject a merge whose
/// source is in a category the target is not in; the membership itself is never changed by ReferenceData.
/// </summary>
public sealed class BudgetingOperationTypePort(BudgetingDbContext dbContext) : IOperationTypeBudgetMembershipPort
{
    public async Task<IReadOnlyDictionary<OperationTypeId, OperationTypeBudgetCategory>> GetAsync(
        IReadOnlyCollection<OperationTypeId> operationTypeIds, CancellationToken cancellationToken)
    {
        var wanted = operationTypeIds.ToHashSet();
        var categories = await dbContext.ExpenseCategories.AsNoTracking().ToListAsync(cancellationToken);

        var result = new Dictionary<OperationTypeId, OperationTypeBudgetCategory>();
        foreach (var category in categories.OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            foreach (var typeId in category.OperationTypeIds.Where(wanted.Contains))
            {
                result.TryAdd(typeId, new OperationTypeBudgetCategory(category.Id.Value, category.Name));
            }
        }

        return result;
    }
}
