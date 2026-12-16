// Decimal digits of a currency's minor unit (ISO 4217: EUR 2, JPY 0, KWD 3) for amounts the client computes itself —
// a target amount prefilled at the current rate, a spill part at a typed rate. The reference data (/currencies) does not
// carry the precision, so the platform's table is used (Intl = CLDR: HUF, IDR 0 unlike ISO 4217; the server mirrors it in
// CurrencyMinorUnits, issue #120); an unknown code falls back to two digits. Also the
// display rounding of every shown amount (money.ts `formatAmount`/`roundToCurrency`, ADR-0012 М19); stored and sent
// amounts are never rounded with it (ADR-0005).

const cache = new Map<string, number>();

export function currencyFractionDigits(code: string | null | undefined, fallback = 2): number {
  const normalized = code?.trim().toUpperCase() ?? '';
  if (!/^[A-Z]{3}$/.test(normalized)) {
    return fallback;
  }
  let digits = cache.get(normalized);
  if (digits === undefined) {
    try {
      digits = new Intl.NumberFormat('en', { style: 'currency', currency: normalized }).resolvedOptions().maximumFractionDigits ?? fallback;
    } catch {
      digits = fallback;
    }
    cache.set(normalized, digits);
  }
  return digits;
}
