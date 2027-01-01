using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;

namespace LupexWallet.Api.Auth;

/// <summary>Reads the owner JWT claims regardless of the JwtBearer inbound claim mapping (ADR-0033 §3).</summary>
public static class OwnerPrincipal
{
    /// <summary>JwtBearer maps <c>amr</c> to the WS-* «authnmethodsreferences» claim type by default; both are read.</summary>
    private const string MappedAuthenticationMethodReferences = "http://schemas.microsoft.com/claims/authnmethodsreferences";

    public static string? AuthenticationMethod(ClaimsPrincipal principal) =>
        principal.FindFirst(OwnerClaims.AuthenticationMethod)?.Value
        ?? principal.FindFirst(MappedAuthenticationMethodReferences)?.Value;

    /// <summary>
    /// The single owner check of the Host (ADR-0033 §3, ADR-0034 §2): an authenticated identity of the
    /// <see cref="AuthSchemes.OwnerJwt"/> scheme carrying the owner subject; an integration principal is never the owner,
    /// even if it carried that subject.
    /// </summary>
    public static bool IsOwner(ClaimsPrincipal principal) =>
        !Integration.IntegrationClaims.IsIntegration(principal)
        && principal.Identities.Any(i =>
            i.IsAuthenticated
            && string.Equals(i.AuthenticationType, AuthSchemes.OwnerJwt, StringComparison.Ordinal)
            && (i.FindFirst("sub")?.Value ?? i.FindFirst(ClaimTypes.NameIdentifier)?.Value) == OwnerClaims.Subject);

    /// <summary>
    /// GoogleOnly (ADR-0033 §2): an owner JWT that was not issued by Google sign-in — a password token or a token issued
    /// before #166 (no <c>amr</c>) — is rejected, so switching the mode ends every password session at once.
    /// </summary>
    public static IServiceCollection AddOwnerJwtAuthenticationMethodCheck(this IServiceCollection services)
    {
        services.AddOptions<JwtBearerOptions>(AuthSchemes.OwnerJwt)
            .Configure<IOptions<AuthOptions>>((options, authOptions) =>
            {
                var previous = options.Events?.OnTokenValidated;
                options.Events ??= new JwtBearerEvents();
                options.Events.OnTokenValidated = async context =>
                {
                    if (previous is not null)
                    {
                        await previous(context);
                    }

                    if (context.Principal is null || !IsOwner(context.Principal))
                    {
                        context.Fail("Not an owner token.");
                        return;
                    }

                    if (authOptions.Value.Mode == AuthMode.GoogleOnly
                        && AuthenticationMethod(context.Principal) != OwnerClaims.Google)
                    {
                        context.Fail("Password sessions are disabled (Auth:Mode=GoogleOnly).");
                    }
                };
            });

        return services;
    }
}
