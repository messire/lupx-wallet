using LupexWallet.Planning.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace LupexWallet.Planning.Api;

/// <summary>
/// Single mapping of Planning errors to ProblemDetails (docs/api/api-design.md, «Ошибки вложенных команд»):
/// PlanningConflictException → 409, other PlanningDomainException → 400. PlanningNotFoundException is not
/// mapped here: the Planning endpoints answer it with 404 themselves. Used by the Planning endpoints and the Host.
/// </summary>
public static class PlanningProblemDetails
{
    public const string ValidationType = "https://lupexwallet/errors/planning-validation-error";
    public const string ConflictType = "https://lupexwallet/errors/planning-conflict";
    public const string PeriodOverlapType = "https://lupexwallet/errors/financial-plan-period-overlap";
    public const string ParametersLockedType = "https://lupexwallet/errors/financial-plan-parameters-locked";
    public const string WorkflowRemovedType = "https://lupexwallet/errors/financial-plan-workflow-removed";

    /// <summary>#126/#127: the same debts or goal already budgeted by another open plan in a shared month (not a version conflict).</summary>
    public const string FundBudgetConflictType = "https://lupexwallet/errors/financial-plan-fund-budget-conflict";

    public static ProblemDetails? TryCreate(Exception exception) => exception switch
    {
        PlanningNotFoundException => null,
        FinancialPlanPeriodOverlapException ex => PeriodOverlap(ex),
        FinancialPlanParametersLockedException ex => new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict, Title = "Financial plan parameters locked", Detail = ex.Message, Type = ParametersLockedType,
        },
        FinancialPlanWorkflowRemovedException ex => new ProblemDetails
        {
            Status = StatusCodes.Status410Gone, Title = "Financial plan workflow removed", Detail = ex.Message, Type = WorkflowRemovedType,
        },
        FinancialPlanFundBudgetConflictException ex => new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict, Title = "Fund budget conflict", Detail = ex.Message, Type = FundBudgetConflictType,
        },
        PlanningConflictException ex => new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict, Title = "Planning conflict", Detail = ex.Message, Type = ConflictType,
        },
        PlanningDomainException ex => new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest, Title = "Planning validation failed", Detail = ex.Message, Type = ValidationType,
        },
        _ => null,
    };

    /// <summary>
    /// 409 of one plan per month and scope (ADR-0024 §2): <c>conflicts</c> names each conflicting plan and the months of the overlap.
        /// </summary>
    private static ProblemDetails PeriodOverlap(FinancialPlanPeriodOverlapException ex)
    {
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict, Title = "Financial plan period overlap", Detail = ex.Message, Type = PeriodOverlapType,
        };
        problem.Extensions["conflicts"] = ex.Conflicts.Select(c => new
        {
            planId = c.PlanId,
            name = c.Name,
            from = c.From.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            to = c.To.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            months = c.Months.Select(m => m.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture)).ToList(),
        }).ToList();
        return problem;
    }
}
