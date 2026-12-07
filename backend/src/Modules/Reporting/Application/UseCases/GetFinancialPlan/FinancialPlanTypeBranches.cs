using LupexWallet.ReferenceData.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Reporting.Application;

/// <summary>
/// Actual of the period by the branches of the operation-type tree (ADR-0018 §2, financial plan typeBranches): own —
/// the facts of the node itself, branch — own plus all descendants. Built from the same actual facts as the matrix
/// rows by type (<see cref="FinancialPlanResult.Actual"/>, Latest basis, calculation currency), no second calculator:
/// loan payments are left out (they are in the loan rows), facts without a rate are in the exclusions already, every
/// operation is counted once by its id. Archived types keep their history; only nodes with a nonzero branch are listed.
/// </summary>
public static class FinancialPlanTypeBranches
{
    public static IReadOnlyList<PlanTypeBranch> Build(
        IReadOnlyList<PlanActualItem> actual, IReadOnlyList<OperationTypeTreeNode> nodes)
    {
        var parents = nodes.ToDictionary(n => n.Id, n => n.ParentId);
        var own = new Dictionary<(PlanDirection, OperationTypeId), decimal>();
        var branch = new Dictionary<(PlanDirection, OperationTypeId), decimal>();

        foreach (var fact in actual
                     .Where(a => a.LoanId is null && a.OperationTypeId is not null && a.Amount.ConvertedAmount is not null)
                     .GroupBy(a => a.OperationId)
                     .Select(g => g.First()))
        {
            var amount = fact.Amount.ConvertedAmount!.Value;
            var typeId = fact.OperationTypeId!.Value;
            own[(fact.Kind, typeId)] = own.GetValueOrDefault((fact.Kind, typeId)) + amount;

            // The node and every ancestor; a (corrupt) loop is cut by the visited set.
            var visited = new HashSet<OperationTypeId>();
            OperationTypeId? current = typeId;
            while (current is { } id && visited.Add(id))
            {
                branch[(fact.Kind, id)] = branch.GetValueOrDefault((fact.Kind, id)) + amount;
                current = parents.GetValueOrDefault(id);
            }
        }

        return branch
            .Where(b => b.Value != 0m)
            .OrderBy(b => b.Key.Item1)
            .ThenBy(b => b.Key.Item2.Value)
            .Select(b => new PlanTypeBranch(
                b.Key.Item2, parents.GetValueOrDefault(b.Key.Item2), b.Key.Item1, own.GetValueOrDefault(b.Key), b.Value))
            .ToList();
    }
}

/// <summary>A node of the type tree with its own and branch actual in the calculation currency (FinancialPlanTypeBranch).</summary>
public sealed record PlanTypeBranch(
    OperationTypeId OperationTypeId, OperationTypeId? ParentId, PlanDirection Direction, decimal Own, decimal Branch);
