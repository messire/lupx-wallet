using System.Text.RegularExpressions;

namespace LupexWallet.Api;

/// <summary>
/// Decides whether a browser origin may call the API (ADR-0008, «Окружения»). Exact origins come from
/// <c>Cors:AllowedOrigins</c>; patterns from <c>Cors:AllowedOriginPatterns</c>. A pattern is an origin in
/// which <c>*</c> stands for one or more characters of a single DNS label (letters, digits, hyphens), so
/// <c>https://lupx-wallet-*-team.vercel.app</c> admits every Vercel Preview deployment of the project but
/// not another host or a deeper subdomain. Comparison ignores case, as origins' scheme and host do.
/// </summary>
public sealed class CorsOriginMatcher
{
    private readonly HashSet<string> _exact;
    private readonly Regex[] _patterns;

    public CorsOriginMatcher(IEnumerable<string> exactOrigins, IEnumerable<string> originPatterns)
    {
        _exact = new HashSet<string>(
            exactOrigins.Where(o => !string.IsNullOrWhiteSpace(o)).Select(o => o.Trim().TrimEnd('/')),
            StringComparer.OrdinalIgnoreCase);
        _patterns = originPatterns
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => ToRegex(p.Trim().TrimEnd('/')))
            .ToArray();
    }

    public bool IsAllowed(string origin)
    {
        if (string.IsNullOrEmpty(origin))
        {
            return false;
        }

        return _exact.Contains(origin) || _patterns.Any(p => p.IsMatch(origin));
    }

    private static Regex ToRegex(string pattern)
    {
        var body = string.Join("[a-z0-9-]+", pattern.Split('*').Select(Regex.Escape));
        return new Regex($"^{body}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    }
}
