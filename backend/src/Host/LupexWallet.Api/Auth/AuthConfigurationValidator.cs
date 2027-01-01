namespace LupexWallet.Api.Auth;

/// <summary>
/// Fail-closed startup check of the "Auth" section (ADR-0033 §2, §6): the host refuses to start with a sign-in
/// configuration that would be insecure or unusable. Called from Program.cs before anything else is built.
/// </summary>
public static class AuthConfigurationValidator
{
    /// <summary>Returns the problems found; empty — the configuration may be used.</summary>
    public static IReadOnlyList<string> Validate(IConfiguration configuration, bool isDevelopment)
    {
        var errors = new List<string>();
        var section = configuration.GetSection(AuthOptions.SectionName);

        var rawMode = section["Mode"];
        var mode = AuthMode.Password;
        if (!string.IsNullOrWhiteSpace(rawMode) && (!Enum.TryParse(rawMode, ignoreCase: true, out mode) || !Enum.IsDefined(mode)))
        {
            errors.Add($"Auth:Mode «{rawMode}» не поддерживается — допустимы Password, Transition, GoogleOnly.");
            return errors;
        }

        if (!isDevelopment)
        {
            if (string.IsNullOrWhiteSpace(section["JwtSigningKey"]))
            {
                errors.Add("Auth:JwtSigningKey обязателен вне Development (Auth__JwtSigningKey).");
            }

            if (mode != AuthMode.GoogleOnly && string.IsNullOrWhiteSpace(section["PasswordHash"]))
            {
                errors.Add($"Auth:PasswordHash обязателен в режиме {mode} вне Development (Auth__PasswordHash).");
            }
        }

        if (mode == AuthMode.Password)
        {
            return errors;
        }

        var google = section.GetSection("Google");
        var requireHttps = !bool.TryParse(google["RequireHttpsMetadata"], out var requireHttpsMetadata) || requireHttpsMetadata;
        var strict = !isDevelopment;

        if (strict && !requireHttps)
        {
            errors.Add("Auth:Google:RequireHttpsMetadata=false допустим только в Development.");
        }

        foreach (var key in new[] { "ClientId", "ClientSecret", "CallbackUri" })
        {
            if (string.IsNullOrWhiteSpace(google[key]))
            {
                errors.Add($"Auth:Google:{key} обязателен в режиме {mode} (Auth__Google__{key}).");
            }
        }

        var authority = google["Authority"];
        if (!string.IsNullOrWhiteSpace(authority) && !IsAbsolute(authority, requireHttps: strict || requireHttps))
        {
            errors.Add("Auth:Google:Authority должен быть абсолютным HTTPS-адресом.");
        }

        var callback = google["CallbackUri"];
        if (!string.IsNullOrWhiteSpace(callback) && !IsAbsolute(callback, requireHttps: strict))
        {
            errors.Add("Auth:Google:CallbackUri должен быть абсолютным HTTPS-адресом без фрагмента.");
        }

        // GoogleOnly without a configured owner account would lock the owner out (fail closed, ADR-0033 §2).
        if (mode == AuthMode.GoogleOnly && string.IsNullOrWhiteSpace(google["OwnerSubject"]))
        {
            errors.Add("Auth:Google:OwnerSubject обязателен в режиме GoogleOnly (Auth__Google__OwnerSubject).");
        }

        var redirects = google.GetSection("FrontendRedirectUris").Get<string[]>() ?? [];
        if (redirects.Length == 0)
        {
            errors.Add($"Auth:Google:FrontendRedirectUris обязателен в режиме {mode} (Auth__Google__FrontendRedirectUris__0).");
        }

        foreach (var redirect in redirects)
        {
            if (!IsAbsolute(redirect, requireHttps: strict))
            {
                errors.Add($"Auth:Google:FrontendRedirectUris: «{redirect}» — нужен абсолютный HTTPS-адрес без фрагмента.");
            }
        }

        return errors;
    }

    /// <summary>Throws when <see cref="Validate"/> finds problems — the host does not start.</summary>
    public static void EnsureValid(IConfiguration configuration, bool isDevelopment)
    {
        var errors = Validate(configuration, isDevelopment);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                "Конфигурация входа (Auth) некорректна, запуск остановлен: " + string.Join(" ", errors) + " См. backend/README.md.");
        }
    }

    private static bool IsAbsolute(string value, bool requireHttps) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && string.IsNullOrEmpty(uri.Fragment)
        && string.IsNullOrEmpty(uri.UserInfo)
        && (uri.Scheme == Uri.UriSchemeHttps || (!requireHttps && uri.Scheme == Uri.UriSchemeHttp));
}
