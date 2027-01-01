using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace LupexWallet.Api.Auth;

public sealed record IssuedToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>
/// Issues the owner JWT after a successful password login or Google sign-in (docs/api/openapi.yaml). The token carries the
/// fixed owner subject and <c>amr</c> — how the owner signed in (ADR-0033 §3); no roles — the application is single-user.
/// A valid owner token (scheme OwnerJwt) grants full access; integration credentials are a separate read-only scheme with
/// an allowlist (ADR-0034) — "any valid bearer = full access" no longer holds.
/// </summary>
/// <remarks>
/// <c>exp</c> and <c>expiresAt</c> come from the application clock (<see cref="TimeProvider"/>, ADR-0017 §2): in Production it is
/// <see cref="TimeProvider.System"/> — the behaviour is unchanged; on the e2e stand with the controllable clock the browser whose
/// clock is shifted the same way keeps the token after a reload (#116). <c>nbf</c> is not set.
/// </remarks>
public sealed class TokenService(IOptions<AuthOptions> options, TimeProvider timeProvider)
{
    private readonly AuthOptions _options = options.Value;

    /// <param name="authenticationMethod"><see cref="OwnerClaims.Password"/> or <see cref="OwnerClaims.Google"/>.</param>
    public IssuedToken IssueToken(string authenticationMethod)
    {
        var expiresAt = timeProvider.GetUtcNow().Add(_options.TokenLifetime);
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.JwtSigningKey));
        var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _options.JwtIssuer,
            audience: _options.JwtAudience,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, OwnerClaims.Subject),
                new Claim(OwnerClaims.AuthenticationMethod, authenticationMethod),
            ],
            expires: expiresAt.UtcDateTime,
            signingCredentials: credentials);

        return new IssuedToken(new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
    }
}
