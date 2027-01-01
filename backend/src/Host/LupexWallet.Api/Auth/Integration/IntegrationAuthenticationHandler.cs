using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace LupexWallet.Api.Auth.Integration;

/// <summary>
/// Authentication of integration credentials (ADR-0034 §2). Reached only through the policy scheme
/// <see cref="AuthSchemes.Default"/> for <c>Authorization: Bearer lwi_…</c>. A valid token gives a technical principal
/// (<c>sub=integration:&lt;id&gt;</c>, id, name, scopes) — never the owner. Any failure — 401 with a generic problem body
/// (no reason, no token); a forbidden operation — 403.
/// </summary>
public sealed class IntegrationAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IntegrationCredentialValidator validator)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>HttpContext.Items key with the rejection reason — read by the access log middleware.</summary>
    public const string FailureItemKey = "LupexWallet.IntegrationAuthFailure";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var token = ReadBearerToken(Request);
        if (token is null || !IntegrationToken.HasIntegrationPrefix(token))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var result = validator.Validate(token);
        if (!result.Succeeded)
        {
            Context.Items[FailureItemKey] = result.Failure;
            return Task.FromResult(AuthenticateResult.Fail("Invalid integration credential."));
        }

        var client = result.Client!;
        var claims = new List<Claim>
        {
            new(IntegrationClaims.Subject, IntegrationClaims.SubjectPrefix + client.Id),
            new(IntegrationClaims.IntegrationId, client.Id),
            new(IntegrationClaims.IntegrationName, string.IsNullOrWhiteSpace(client.Name) ? client.Id : client.Name),
        };
        claims.AddRange(client.Scopes.Where(IntegrationScopes.All.Contains).Distinct(StringComparer.Ordinal)
            .Select(scope => new Claim(IntegrationClaims.Scope, scope)));

        var identity = new ClaimsIdentity(claims, AuthSchemes.Integration, IntegrationClaims.IntegrationName, roleType: null);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer error=\"invalid_token\"";
        return IntegrationProblems.WriteAsync(
            Context, StatusCodes.Status401Unauthorized, "Unauthorized", "Учётные данные интеграции недействительны.",
            "https://lupexwallet/errors/integration-unauthorized");
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        IntegrationProblems.WriteAsync(
            Context, StatusCodes.Status403Forbidden, "Forbidden", "Операция недоступна интеграции.",
            "https://lupexwallet/errors/integration-forbidden");

    /// <summary>The value after "Bearer " of the Authorization header, or null.</summary>
    public static string? ReadBearerToken(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        const string scheme = "Bearer ";
        return header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) ? header[scheme.Length..].Trim() : null;
    }
}
