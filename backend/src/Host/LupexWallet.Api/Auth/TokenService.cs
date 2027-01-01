using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace LupexWallet.Api.Auth;

public sealed record IssuedToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>
/// Issues a JWT after successful verification of the single password (POST
/// /api/v1/auth/login, docs/api/openapi.yaml). The token carries no roles/claims — the
/// application is single-user, so a valid owner token grants full access (scheme OwnerJwt). Integration credentials are a
/// separate scheme with an allowlist (ADR-0034) — "any valid bearer = full access" no longer holds.
/// </summary>
/// <remarks>
/// <c>exp</c> and <c>expiresAt</c> come from the application clock (<see cref="TimeProvider"/>, ADR-0017 §2): in Production it is
/// <see cref="TimeProvider.System"/> — the behaviour is unchanged; on the e2e stand with the controllable clock the browser whose
/// clock is shifted the same way keeps the token after a reload (#116). <c>nbf</c> is not set.
/// </remarks>
public sealed class TokenService(IOptions<AuthOptions> options, TimeProvider timeProvider)
{
    private readonly AuthOptions _options = options.Value;

    public IssuedToken IssueToken()
    {
        var expiresAt = timeProvider.GetUtcNow().Add(_options.TokenLifetime);
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.JwtSigningKey));
        var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _options.JwtIssuer,
            audience: _options.JwtAudience,
            claims: [new Claim(JwtRegisteredClaimNames.Sub, "lupex-wallet-user")],
            expires: expiresAt.UtcDateTime,
            signingCredentials: credentials);

        return new IssuedToken(new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
    }
}
