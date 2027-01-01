using System.Threading.RateLimiting;
using LupexWallet.Api.Auth.Integration;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace LupexWallet.Api.Auth;

/// <summary>
/// Limits the rate of sign-in requests (docs/api/api-design.md: 429 on the auth endpoints, protection against password
/// brute-forcing and abuse of the Google flow, ADR-0033 §6) and of integration requests (ADR-0034 §4: a fixed window per
/// integration id, Integrations:RateLimit). Uses the built-in Microsoft.AspNetCore.RateLimiting — no additional packages.
/// Sign-in windows are per Host, not per client: behind the Railway proxy the client address is not trusted. The middleware
/// runs after the authentication, so the integration partition is the authenticated integration id.
/// </summary>
public static class RateLimiting
{
    public const string LoginPolicyName = "login";

    /// <summary>Google start, callback, code exchange and identify — each endpoint its own window.</summary>
    public const string GoogleSignInPolicyName = "google-sign-in";

    public static IServiceCollection AddLupexWalletRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var googlePermits = configuration.GetValue<int?>($"{AuthOptions.SectionName}:Google:RateLimitPerMinute") ?? 20;

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.AddFixedWindowLimiter(LoginPolicyName, limiterOptions =>
            {
                limiterOptions.PermitLimit = 5;
                limiterOptions.Window = TimeSpan.FromMinutes(1);
                limiterOptions.QueueLimit = 0;
            });

            options.AddPolicy(GoogleSignInPolicyName, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.GetEndpoint()?.DisplayName ?? context.Request.Path.Value ?? string.Empty,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, googlePermits),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    }));

            // Owner and anonymous requests are not limited globally (as before); an integration — per its id.
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var integrationId = IntegrationClaims.GetIntegrationId(context.User);
                if (integrationId is null)
                {
                    return RateLimitPartition.GetNoLimiter(string.Empty);
                }

                var limit = context.RequestServices.GetRequiredService<IOptionsMonitor<IntegrationOptions>>().CurrentValue.RateLimit;
                return RateLimitPartition.GetFixedWindowLimiter("integration:" + integrationId, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = Math.Max(1, limit.PermitLimit),
                    Window = TimeSpan.FromSeconds(Math.Max(1, limit.WindowSeconds)),
                    QueueLimit = 0,
                });
            });

            options.OnRejected = async (context, cancellationToken) =>
            {
                if (!IntegrationClaims.IsIntegration(context.HttpContext.User))
                {
                    return;
                }

                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                await IntegrationProblems.WriteAsync(
                    context.HttpContext, StatusCodes.Status429TooManyRequests, "Too Many Requests",
                    "Превышен лимит запросов интеграции.", "https://lupexwallet/errors/integration-rate-limit");
            };
        });

        return services;
    }
}
