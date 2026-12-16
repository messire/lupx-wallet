namespace LupexWallet.Operations.Application;

/// <summary>
/// Decimal digits a currency amount is rounded to by the Angular transfer form when it prefills the target amount at
/// the current rate: the form reads them from the browser (Intl.NumberFormat, CLDR —
/// frontend/src/app/shared/money/currency-precision.ts), so this table follows CLDR, not ISO 4217, where the two differ
/// (HUF, IDR, IQD, COP… — 0 digits in CLDR). Used only to recognize such a prefill as «at the current rate» (issue #120,
/// <see cref="TransferRateClassifier"/>); stored amounts are never rounded with it (ADR-0005). An unknown code — 2, as on
/// the client. Keep in sync with the client: both sides are checked against the same list of codes by tests
/// (TransferFeeTests.CurrencyMinorUnits_Table, currency-precision.spec.ts).
/// </summary>
public static class CurrencyMinorUnits
{
    private static readonly HashSet<string> Zero =
    [
        "AFN", "ALL", "BIF", "CLP", "COP", "DJF", "GNF", "HUF", "IDR", "IQD", "IRR", "ISK", "JPY", "KMF", "KPW", "KRW", "LAK",
        "LBP", "MGA", "MMK", "PKR", "PYG", "RWF", "SLL", "SOS", "SYP", "UGX", "UYI", "VND", "VUV", "XAF", "XOF", "XPF", "YER",
    ];

    private static readonly HashSet<string> Three = ["BHD", "JOD", "KWD", "LYD", "OMR", "TND"];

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
