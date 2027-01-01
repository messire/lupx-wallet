using System.Globalization;

namespace LupexWallet.Api.Auth.Integration;

/// <summary>
/// Integration-only request limits (ADR-0034 §4): an integration cannot ask for an unbounded export. Checked after the
/// authorization and before the endpoint; an owner request is never affected. A value the route itself cannot parse
/// is left to the route, so the integration gets the same 400 as the owner.
/// </summary>
public static class IntegrationRequestGuards
{
    public const int MaxQueryStringLength = 2048;
    public const int MaxPageLimit = 100;
    public const int MaxCursorLength = 512;
    public const int MaxSearchLength = 100;
    public const int MaxWalletIds = 20;

    /// <summary>Returns a Russian error message for a request outside the limits, or null.</summary>
    public static string? Validate(HttpRequest request, IntegrationOperation operation)
    {
        if (request.QueryString.Value is { Length: > MaxQueryStringLength })
        {
            return $"Строка запроса длиннее {MaxQueryStringLength} символов.";
        }

        var query = request.Query;
        if (query.TryGetValue("limit", out var limitValues))
        {
            if (limitValues.Count != 1
                || !int.TryParse(limitValues[0], NumberStyles.None, CultureInfo.InvariantCulture, out var limit)
                || limit < 1 || limit > MaxPageLimit)
            {
                return $"Параметр limit — целое число от 1 до {MaxPageLimit}.";
            }
        }

        if (query.TryGetValue("cursor", out var cursor) && (cursor.Count != 1 || cursor[0]?.Length > MaxCursorLength))
        {
            return $"Параметр cursor — одна строка не длиннее {MaxCursorLength} символов.";
        }

        if (query.TryGetValue("search", out var search) && (search.Count != 1 || search[0]?.Length > MaxSearchLength))
        {
            return $"Параметр search — одна строка не длиннее {MaxSearchLength} символов.";
        }

        if (query.TryGetValue("walletIds", out var walletIds) && walletIds.Count > MaxWalletIds)
        {
            return $"Параметр walletIds — не больше {MaxWalletIds} кошельков.";
        }

        return operation.DateRange is { } range ? ValidateRange(query, range) : null;
    }

    private static string? ValidateRange(IQueryCollection query, IntegrationDateRange range)
    {
        // Parsed exactly like the route binder (DateOnly.TryParse, invariant culture), so no accepted format can bypass
        // the limit; a repeated or unparseable value of a range parameter is rejected for the integration.
        if (!TryReadDate(query, range.FromParameter, out var from) || !TryReadDate(query, range.ToParameter, out var to))
        {
            return $"Параметры {range.FromParameter} и {range.ToParameter} — по одной дате в формате yyyy-MM-dd.";
        }

        if (range.Required && (from is null || to is null))
        {
            return $"Для интеграции обязателен период: {range.FromParameter} и {range.ToParameter} (не длиннее {range.MaxDays} дней).";
        }

        if (from is { } f && to is { } t && t.DayNumber - f.DayNumber + 1 > range.MaxDays)
        {
            return $"Период {range.FromParameter}–{range.ToParameter} — не длиннее {range.MaxDays} дней.";
        }

        return null;
    }

    /// <summary>False for a repeated or unparseable value; true with null when the parameter is absent or empty.</summary>
    private static bool TryReadDate(IQueryCollection query, string name, out DateOnly? value)
    {
        value = null;
        if (!query.TryGetValue(name, out var values) || values.Count == 0 || (values.Count == 1 && string.IsNullOrEmpty(values[0])))
        {
            return true;
        }

        if (values.Count != 1 || !DateOnly.TryParse(values[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        value = parsed;
        return true;
    }
}
