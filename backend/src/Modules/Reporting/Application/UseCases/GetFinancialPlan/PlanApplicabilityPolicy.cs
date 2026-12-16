using System.Globalization;
using LupexWallet.Planning.Application;

namespace LupexWallet.Reporting.Application;

/// <summary>How a month of the general projection uses the saved plans (ADR-0024 §3, #114).</summary>
public enum PlanApplicabilityStatus
{
    /// <summary>Exactly one open plan of the request scope covers the month: its assignments are the assignments of the month.</summary>
    Applied,

    /// <summary>No open plan covers the month: the month is calculated as in R1–R3, without assignments.</summary>
    NoPlan,

    /// <summary>Only plans of another scope cover the month: no assignments (the plan is not merged into another scope).</summary>
    ScopeMismatch,

    /// <summary>
    /// More than one open plan of the request scope covers the month (legacy data only — new overlaps are rejected): no exact
    /// plan-dependent assignment; facts, schedules, obligations and reserves are counted as usual, once.
    /// </summary>
    Conflict,
}

/// <summary>A plan named by the applicability of a month.</summary>
public sealed record PlanApplicabilityPlan(Guid PlanId, string Name);

/// <summary>
/// The applicability of one month: <see cref="Plans"/> — the applied plan (Applied), the plans of another scope (ScopeMismatch)
/// or the overlapping plans (Conflict); <see cref="Reason"/> — a short caption for the UI (null when Applied/NoPlan).
/// </summary>
public sealed record PlanMonthApplicability(
    DateOnly Month, PlanApplicabilityStatus Status, IReadOnlyList<PlanApplicabilityPlan> Plans, string? Reason);

/// <summary>
/// Pure month-by-month applicability of the open saved plans to the general projection (ADR-0024 §3, owner's decision
/// 2026-12-16): for each month only the single open plan of the request scope that covers it applies. Competing plans are never
/// merged or summed and never prioritised (no CreatedAt order); a month without a plan keeps R1–R3. Scopes AllWallets/Wallets
/// have no plans.
/// </summary>
public static class PlanApplicabilityPolicy
{
    public static IReadOnlyList<PlanMonthApplicability> Resolve(
        IReadOnlyList<FinancialPlanDefinitionView> openPlans, PlanScopeKind scope, DateOnly firstMonth, DateOnly lastMonth)
    {
        var result = new List<PlanMonthApplicability>();
        for (var month = new DateOnly(firstMonth.Year, firstMonth.Month, 1); month <= lastMonth; month = month.AddMonths(1))
        {
            var covering = openPlans.Where(p => p.From <= month && month <= p.To).ToList();
            var same = covering.Where(p => SameScope(p.Scope, scope)).ToList();
            result.Add(same.Count switch
            {
                1 => new PlanMonthApplicability(month, PlanApplicabilityStatus.Applied, [Ref(same[0])], null),
                > 1 => new PlanMonthApplicability(
                    month, PlanApplicabilityStatus.Conflict, same.Select(Ref).ToList(), ConflictReason(same.Select(p => p.Name), month)),
                _ when covering.Count > 0 => new PlanMonthApplicability(
                    month, PlanApplicabilityStatus.ScopeMismatch, covering.Select(Ref).ToList(), ScopeReason(covering[0].Scope, scope)),
                _ => new PlanMonthApplicability(month, PlanApplicabilityStatus.NoPlan, [], null),
            });
        }

        return result;
    }

    /// <summary>The caption of a legacy overlap: «Пересекаются планы «A» и «B» (yyyy-MM)».</summary>
    public static string ConflictReason(IEnumerable<string> names, DateOnly month)
    {
        var quoted = names.Select(n => $"«{n}»").ToList();
        var list = quoted.Count <= 1 ? string.Concat(quoted) : string.Join(", ", quoted.Take(quoted.Count - 1)) + " и " + quoted[^1];
        return $"Пересекаются планы {list} ({month.ToString("yyyy-MM", CultureInfo.InvariantCulture)})";
    }

    public static bool SameScope(FinancialPlanScopeKind plan, PlanScopeKind request) =>
        (plan, request) is (FinancialPlanScopeKind.SpendableIncluded, PlanScopeKind.SpendableIncluded)
            or (FinancialPlanScopeKind.IncludedInTotal, PlanScopeKind.IncludedInTotal);

    /// <summary>Why the plan of another scope is not applied: the scope of the plan against the scope of the request (#114 review).</summary>
    private static string ScopeReason(FinancialPlanScopeKind plan, PlanScopeKind request)
    {
        var planScope = plan == FinancialPlanScopeKind.IncludedInTotal ? "все кошельки «в общей сумме»" : "доступные средства";
        var requestScope = request switch
        {
            PlanScopeKind.IncludedInTotal => "все кошельки «в общей сумме»",
            PlanScopeKind.SpendableIncluded => "доступные средства",
            _ => "все кошельки",
        };
        return $"Область плана — {planScope}, а прогноз — по области «{requestScope}»";
    }

    private static PlanApplicabilityPlan Ref(FinancialPlanDefinitionView plan) => new(plan.Id, plan.Name);
}
