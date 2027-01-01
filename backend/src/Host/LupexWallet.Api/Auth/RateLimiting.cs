using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace LupexWallet.Api.Auth;

/// <summary>
/// Limits the rate of sign-in requests (docs/api/api-design.md: 429 on the auth endpoints, protection against password
/// brute-forcing and abuse of the Google flow, ADR-0033 §6). Uses the built-in Microsoft.AspNetCore.RateLimiting — no
/// additional packages. Windows are per Host, not per client: behind the Railway proxy the client address is not trusted.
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
        });

        return services;
    }
}
