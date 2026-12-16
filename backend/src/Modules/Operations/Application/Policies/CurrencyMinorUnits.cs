namespace LupexWallet.Operations.Application;

/// <summary>
/// Decimal digits of a currency's minor unit (ISO 4217: EUR 2, JPY 0, KWD 3) — the digits the Angular transfer form
/// rounds a target amount prefilled at the current rate to (frontend/src/app/shared/money/currency-precision.ts, which
/// reads the same table from Intl). Used only to recognize such a prefill as «at the current rate» (issue #120,
/// <see cref="TransferRateClassifier"/>); stored amounts are never rounded with it (ADR-0005). An unknown code — 2, as on
/// the client. Keep in sync with the client: both sides are checked against the same list of codes by tests.
/// </summary>
public static class CurrencyMinorUnits
{
    private static readonly HashSet<string> Zero =
    [
        "BIF", "CLP", "DJF", "GNF", "ISK", "JPY", "KMF", "KRW", "PYG", "RWF", "UGX", "UYI", "VND", "VUV", "XAF", "XOF", "XPF",
    ];

    private static readonly HashSet<string> Three = ["BHD", "IQD", "JOD", "KWD", "LYD", "OMR", "TND"];

    private static readonly HashSet<string> Four = ["CLF", "UYW"];

    public static int Of(string? code)
    {
        var normalized = code?.Trim().ToUpperInvariant() ?? string.Empty;
        if (Zero.Contains(normalized))
        {
            return 0;
        }

        if (Three.Contains(normalized))
        {
            return 3;
        }

        return Four.Contains(normalized) ? 4 : 2;
    }
}
