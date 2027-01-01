using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace LupexWallet.Api.Auth.Integration;

/// <summary>
/// Safe problem details of the integration access layer (ADR-0034 §4): a fixed title/detail, the correlation id
/// (<c>traceId</c>, the same as in the logs and the <c>X-Correlation-Id</c> header), never the token, the reason of a
/// rejection or the request payload.
/// </summary>
public static class IntegrationProblems
{
    public const string CorrelationHeader = "X-Correlation-Id";

    public static string CorrelationId(HttpContext context) => Activity.Current?.Id ?? context.TraceIdentifier;

    public static Task WriteAsync(HttpContext context, int status, string title, string detail, string type)
    {
        if (context.Response.HasStarted)
        {
            return Task.CompletedTask;
        }

        context.Response.StatusCode = status;
        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail, Type = type };
        problem.Extensions["traceId"] = CorrelationId(context);
        return context.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json");
    }
}
