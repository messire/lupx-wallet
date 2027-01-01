using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace LupexWallet.Api.Auth;

public sealed record LoginRequest(string Password);

public sealed record LoginResponse(string Token, DateTimeOffset ExpiresAt);

/// <summary>Sign-in methods enabled on this stand (ADR-0033 §2) — nothing else about the configuration.</summary>
public sealed record AuthConfigResponse(bool PasswordEnabled, bool GoogleEnabled);

/// <summary>
/// Anonymous auth endpoints (docs/api/openapi.yaml, docs/api/api-design.md, "Authentication"): POST /api/v1/auth/login
/// (the password, only in the Password and Transition modes) and GET /api/v1/auth/config. Google sign-in —
/// <see cref="Google.GoogleAuthEndpoints"/>.
/// </summary>
public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/auth").WithTags("Auth");

        group.MapPost("/login", (
                [FromBody] LoginRequest request,
                IOptions<AuthOptions> authOptions,
                TokenService tokenService) =>
            {
                if (!authOptions.Value.PasswordEnabled)
                {
                    // GoogleOnly (ADR-0033 §2): the password path issues no tokens, whatever the password.
                    return Results.Problem(
                        statusCode: StatusCodes.Status403Forbidden,
                        title: "Password sign-in is disabled",
                        type: "https://lupexwallet/errors/password-sign-in-disabled");
                }

                if (!PasswordHasher.Verify(request.Password, authOptions.Value.PasswordHash))
                {
                    return Results.Problem(
                        statusCode: StatusCodes.Status401Unauthorized,
                        title: "Invalid password",
                        type: "https://lupexwallet/errors/invalid-password");
                }

                var issued = tokenService.IssueToken(OwnerClaims.Password);
                return Results.Ok(new LoginResponse(issued.Token, issued.ExpiresAt));
            })
            .RequireRateLimiting(RateLimiting.LoginPolicyName)
            .AllowAnonymous()
            .WithName("login")
            .WithOpenApi();

        group.MapGet("/config", (IOptions<AuthOptions> authOptions) =>
                Results.Ok(new AuthConfigResponse(authOptions.Value.PasswordEnabled, authOptions.Value.GoogleEnabled)))
            .AllowAnonymous()
            .WithName("getAuthConfig")
            .WithOpenApi();

        return app;
    }
}
