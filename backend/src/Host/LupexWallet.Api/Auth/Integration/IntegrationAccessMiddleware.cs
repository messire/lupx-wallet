using System.Diagnostics;
using System.Diagnostics.Metrics;
using LupexWallet.BuildingBlocks.Infrastructure;

namespace LupexWallet.Api.Auth.Integration;

/// <summary>
/// Access log, metrics and correlation id of integration requests (ADR-0034 §5). Runs right after the authentication,
/// wraps the rest of the pipeline (rate limit, authorization, endpoint), so denied requests (401/403/429/400) are logged
/// too. Logs the integration id/name, operationId, method, route template, status, duration and correlation id — never
/// the token, the query string, the path values or the body.
/// </summary>
public sealed class IntegrationAccessLogMiddleware(RequestDelegate next, ILogger<IntegrationAccessLogMiddleware> logger)
{
    private static readonly Meter Meter = new("LupexWallet.Integrations");
    private static readonly Counter<long> Requests = Meter.CreateCounter<long>(
        "lupexwallet.integration.requests", description: "Integration API requests by integration, operation and status.");

    public async Task InvokeAsync(HttpContext context)
    {
        var bearer = IntegrationAuthenticationHandler.ReadBearerToken(context.Request);
        if (!IntegrationToken.HasIntegrationPrefix(bearer) && !IntegrationClaims.IsIntegration(context.User))
        {
            await next(context);
            return;
        }

        var correlationId = IntegrationProblems.CorrelationId(context);
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[IntegrationProblems.CorrelationHeader] = correlationId;
            return Task.CompletedTask;
        });

        var started = Stopwatch.GetTimestamp();
        try
        {
            await next(context);
        }
        finally
        {
            var endpoint = context.GetEndpoint();
            var operationId = endpoint?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName ?? "(none)";
            var route = (endpoint as RouteEndpoint)?.RoutePattern.RawText ?? "(unmatched)";
            var integrationId = IntegrationClaims.GetIntegrationId(context.User) ?? "(unauthenticated)";
            var failure = context.Items.TryGetValue(IntegrationAuthenticationHandler.FailureItemKey, out var reason) ? reason?.ToString() : null;
            var status = context.Response.StatusCode;

            Requests.Add(1,
                new KeyValuePair<string, object?>("integration_id", integrationId),
                new KeyValuePair<string, object?>("operation", operationId),
                new KeyValuePair<string, object?>("status", status));

            logger.LogInformation(
                "Integration access: integration {IntegrationId} ({IntegrationName}), operation {OperationId}, {Method} {Route} → {StatusCode}" +
                "{AuthFailure} in {ElapsedMs:0} ms, correlation {CorrelationId}",
                integrationId,
                IntegrationClaims.GetIntegrationName(context.User) ?? "-",
                operationId,
                context.Request.Method,
                route,
                status,
                failure is null ? string.Empty : $" (credential: {failure})",
                Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                correlationId);
        }
    }
}

/// <summary>
/// After the authorization: for an integration principal — deny any endpoint outside the allowlist even if it is
/// anonymous (e.g. /api/v1/auth/*), apply <see cref="IntegrationRequestGuards"/>, and mark the DI scope with the audit
/// actor Integration (ADR-0034 §7) so that every cascade of the request inherits it.
/// </summary>
public sealed class IntegrationRequestMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IAuditActorAccessor auditActor)
    {
        if (!IntegrationClaims.IsIntegration(context.User))
        {
            await next(context);
            return;
        }

        var endpoint = context.GetEndpoint();
        if (endpoint is null || context.Request.Path == "/health")
        {
            await next(context);
            return;
        }

        if (!WalletApiAuthorizationHandler.IsAllowedForIntegration(context))
        {
            await IntegrationProblems.WriteAsync(
                context, StatusCodes.Status403Forbidden, "Forbidden", "Операция недоступна интеграции.",
                "https://lupexwallet/errors/integration-forbidden");
            return;
        }

        var operation = IntegrationAllowlist.Find(endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName)!;
        if (IntegrationRequestGuards.Validate(context.Request, operation) is { } error)
        {
            await IntegrationProblems.WriteAsync(
                context, StatusCodes.Status400BadRequest, "Integration request limit", error,
                "https://lupexwallet/errors/integration-request-limit");
            return;
        }

        auditActor.SetIntegrationActor(
            IntegrationClaims.GetIntegrationId(context.User)!,
            IntegrationClaims.GetIntegrationName(context.User) ?? string.Empty,
            IntegrationProblems.CorrelationId(context));

        await next(context);
    }
}
