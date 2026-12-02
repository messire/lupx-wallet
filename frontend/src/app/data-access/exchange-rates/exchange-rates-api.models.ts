// Mirrors docs/api/openapi.yaml (ExchangeRateQuote, LatestExchangeRates, ExchangeRatePair schemas).
// ExchangeRateQuote only stores currency ids — the display currency code is
// fetched separately via ReferenceDataApiService (/currencies).

export interface ExchangeRateQuote {
  fromCurrencyId: string;
  toCurrencyId: string;
  /** Decimal as a string (ADR-0005) — do not cast to number. */
  rate: string;
}

export interface LatestExchangeRates {
  /** null if no update has succeeded yet (UC-10). */
  lastSuccessfulUpdate: string | null;
  rates: ExchangeRateQuote[];
}

/** GET /exchange-rates/rate (ADR-0012 §3, §5): the latest known rate of a pair, a cross rate through the primary currency when there is no direct one. */
export interface ExchangeRatePair {
  fromCurrencyId: string;
  toCurrencyId: string;
  /** Units of `to` for 1 unit of `from`; decimal string (ADR-0005). */
  rate: string;
  /** Date the rate was received; for a cross rate — the earlier of the two. */
  ratesAsOfDate: string;
  source: string;
  /** Calculated through the primary currency (ADR-0012 §5). */
  isCross: boolean;
}
