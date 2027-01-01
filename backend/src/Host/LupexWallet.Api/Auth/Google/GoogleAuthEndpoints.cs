using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace LupexWallet.Api.Auth.Google;

public sealed record GoogleSignInStartRequest(string? ReturnUri, string? CodeChallenge);

public sealed record GoogleSignInStartResponse(string AuthorizationUrl);

public sealed record GoogleSignInExchangeRequest(string? Code, string? CodeVerifier);

/// <summary>The verified identity of the Google account chosen in the identify flow (owner only).</summary>
public sealed record GoogleAccountIdentityResponse(string Issuer, string Subject, string? Email);

/// <summary>
/// Google sign-in of the owner (ADR-0033 §4, docs/api/openapi.yaml «Auth»): anonymous start/callback/exchange, all rate
/// limited; the identify flow only for the owner JWT and it never binds anything.
/// </summary>
public static class GoogleAuthEndpoints
{
    public static IEndpointRouteBuilder MapGoogleAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/auth/google").WithTags("Auth");

        group.MapPost("/start", async (
                [FromBody] GoogleSignInStartRequest request,
                IOptions<AuthOptions> options,
                GoogleSignInService service,
                CancellationToken cancellationToken) =>
            {
                if (!options.Value.GoogleEnabled)
                {
                    return GoogleDisabled();
                }

                if (Validate(service, request.ReturnUri, request.CodeChallenge) is { } invalid)
                {
                    return invalid;
                }

                return await StartAsync(service, request.ReturnUri!, request.CodeChallenge!, GoogleSignInPurpose.SignIn, cancellationToken);
            })
            .RequireRateLimiting(RateLimiting.GoogleSignInPolicyName)
            .AllowAnonymous()
            .WithName("startGoogleSignIn")
            .WithOpenApi();

        group.MapGet("/callback", async (
                [FromQuery] string? state,
                [FromQuery] string? code,
                [FromQuery] string? error,
                IOptions<AuthOptions> options,
                GoogleSignInService service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                if (!options.Value.GoogleEnabled)
                {
                    return GoogleDisabled();
                }

                var redirect = await service.HandleCallbackAsync(state, code, error, cancellationToken);
                // The browser must not keep the provider's code in history or send it onwards as a referrer.
                httpContext.Response.Headers.CacheControl = "no-store";
                httpContext.Response.Headers["Referrer-Policy"] = "no-referrer";
                return Results.Redirect(redirect.Location);
            })
            .RequireRateLimiting(RateLimiting.GoogleSignInPolicyName)
            .AllowAnonymous()
            .WithName("googleSignInCallback")
            .WithOpenApi();

        group.MapPost("/exchange", (
                [FromBody] GoogleSignInExchangeRequest request,
                IOptions<AuthOptions> options,
                GoogleSignInService service,
                HttpContext httpContext) =>
            {
                if (!options.Value.GoogleEnabled)
                {
                    return GoogleDisabled();
                }

                var issued = service.Exchange(request.Code, request.CodeVerifier);
                httpContext.Response.Headers.CacheControl = "no-store";
                return issued is null ? InvalidCode() : Results.Ok(new LoginResponse(issued.Token, issued.ExpiresAt));
            })
            .RequireRateLimiting(RateLimiting.GoogleSignInPolicyName)
            .AllowAnonymous()
            .WithName("exchangeGoogleSignInCode")
            .WithOpenApi();

        // Identify (ADR-0033 §4): an already signed-in owner makes a Google round trip to learn the verified issuer and
        // subject of the chosen account, so the operator can set Auth:Google:OwnerIssuer/OwnerSubject. Nothing is bound.
        group.MapPost("/identify/start", async (
                [FromBody] GoogleSignInStartRequest request,
                IOptions<AuthOptions> options,
                GoogleSignInService service,
                CancellationToken cancellationToken) =>
            {
                if (!options.Value.GoogleEnabled)
                {
                    return GoogleDisabled();
                }

                if (Validate(service, request.ReturnUri, request.CodeChallenge) is { } invalid)
                {
                    return invalid;
                }

                return await StartAsync(service, request.ReturnUri!, request.CodeChallenge!, GoogleSignInPurpose.Identify, cancellationToken);
            })
            .RequireAuthorization(AuthPolicies.Owner)
            .RequireRateLimiting(RateLimiting.GoogleSignInPolicyName)
            .WithName("startGoogleAccountIdentify")
            .WithOpenApi();

        group.MapPost("/identify/exchange", (
                [FromBody] GoogleSignInExchangeRequest request,
                IOptions<AuthOptions> options,
                GoogleSignInService service,
                HttpContext httpContext) =>
            {
                if (!options.Value.GoogleEnabled)
                {
                    return GoogleDisabled();
                }

                var identity = service.ExchangeIdentity(request.Code, request.CodeVerifier);
                httpContext.Response.Headers.CacheControl = "no-store";
                return identity is null
                    ? InvalidCode()
                    : Results.Ok(new GoogleAccountIdentityResponse(identity.Issuer, identity.Subject, identity.Email));
            })
            .RequireAuthorization(AuthPolicies.Owner)
            .RequireRateLimiting(RateLimiting.GoogleSignInPolicyName)
            .WithName("exchangeGoogleAccountIdentify")
            .WithOpenApi();

        return app;
    }

    private static async Task<IResult> StartAsync(
        GoogleSignInService service, string returnUri, string codeChallenge, GoogleSignInPurpose purpose, CancellationToken cancellationToken)
    {
        try
        {
            var url = await service.StartAsync(returnUri, codeChallenge, purpose, cancellationToken);
            return Results.Ok(new GoogleSignInStartResponse(url));
        }
        catch (GoogleSignInException)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The sign-in provider is unavailable",
                type: "https://lupexwallet/errors/sign-in-provider-unavailable");
        }
    }

    private static IResult? Validate(GoogleSignInService service, string? returnUri, string? codeChallenge)
    {
        if (!service.IsAllowedReturnUri(returnUri))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "The return URL is not allowed",
                type: "https://lupexwallet/errors/return-uri-not-allowed");
        }

        return GoogleSignInService.IsValidCodeChallenge(codeChallenge)
            ? null
            : Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "codeChallenge must be a base64url SHA-256 (43 characters)",
                type: "https://lupexwallet/errors/invalid-code-challenge");
    }

    // 400, not 401: a refused one-time code is a bad request, not a lost session — the SPA must not sign the owner out
    // because an identify code expired (ADR-0033 §4).
    private static IResult InvalidCode() => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Invalid or expired sign-in code",
        type: "https://lupexwallet/errors/invalid-sign-in-code");

    private static IResult GoogleDisabled() => Results.Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "Google sign-in is disabled",
        type: "https://lupexwallet/errors/google-sign-in-disabled");
}
