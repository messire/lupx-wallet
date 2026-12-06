import { ForecastDay, ForecastHorizon, NegativePeriod } from '../../../data-access/reporting/reporting-api.models';

/**
 * Slot `analytics.forecast` — «Прогноз» (#10, ADR-0010 §7, docs/design/v2/03 §3.6, ADR-0015 §4): horizon selector,
 * forecast summary, negative/incomplete notices, the expected balance chart and the movements by day.
 * Owner: pages/forecast-page/ForecastComponent (request, `?months=` in the URL, lookups, race protection).
 * Default renderer: components/forecast-view/ForecastViewComponent.
 *
 * Amounts are the server's values formatted for display (ADR-0005); the forecast is a plan, not a fact — a theme must
 * not present it as actual balances. `chart` carries the server's days for a theme that draws its own chart (plot
 * coordinates only; labels come from the texts).
 */

/** A route with query parameters, for `[routerLink]` + `[queryParams]`. */
export interface ForecastRouteLink {
  readonly path: string;
  readonly query: Readonly<Record<string, string>>;
}

/** An amount ready to show: text and whether it is below zero. */
export interface ForecastAmountViewModel {
  readonly text: string;
  readonly negative: boolean;
}

export interface ForecastHorizonOption {
  readonly value: ForecastHorizon;
  readonly label: string;
  readonly selected: boolean;
}

export interface ForecastMovementViewModel {
  /** Plan description / operation type / loan name. */
  readonly title: string;
  /** Loan detail or plan detail; null when the movement links nowhere. */
  readonly link: ForecastRouteLink | null;
  readonly kindLabel: string;
  /** Overdue item counted today: the original date text, else null. */
  readonly overdueSinceText: string | null;
  readonly walletName: string | null;
  /** In the calculation currency. */
  readonly amount: ForecastAmountViewModel;
  /** The item's own amount when it is in another currency, else null. */
  readonly originalAmountText: string | null;
}

export interface ForecastDayViewModel {
  readonly date: string;
  readonly dateText: string;
  readonly negative: boolean;
  readonly netChange: ForecastAmountViewModel;
  readonly balanceText: string;
  readonly movements: readonly ForecastMovementViewModel[];
}

export interface ForecastDataViewModel {
  readonly fromText: string;
  readonly toText: string;
  readonly horizonMonths: number;
  /** Actual balances now («в общей сумме», reserves not subtracted). */
  readonly start: ForecastAmountViewModel;
  readonly end: ForecastAmountViewModel;
  readonly min: ForecastAmountViewModel;
  readonly minDateText: string;
  /** First date below zero, or null when not expected. */
  readonly firstNegativeDateText: string | null;
  /** «01.12.2026» or «01.12.2026 — 14.02.2027» per negative period. */
  readonly negativePeriods: readonly string[];
  /** Not counted: excluded wallets and currencies without a rate, as ready lines. */
  readonly excludedWallets: readonly { readonly walletId: string; readonly text: string }[];
  readonly missingRates: readonly { readonly currencyId: string; readonly text: string }[];
  /** Calculation currency code (the primary wallet's). */
  readonly currencyCode: string;
  readonly ratesAsOfText: string;
  readonly rateSource: string;
  readonly chart: {
    readonly days: readonly ForecastDay[];
    readonly from: string;
    readonly to: string;
    readonly negativePeriods: readonly NegativePeriod[];
    readonly minBalanceDate: string | null;
    readonly firstNegativeDate: string | null;
  };
  /** Days with movements only. */
  readonly days: readonly ForecastDayViewModel[];
}

/**
 * `loading` — the first request (no forecast yet); `no-primary` — no primary wallet (404); `error` — with `error` text;
 * `ready` — `data` is set, `stale` when a request for another horizon is running.
 */
export type ForecastStatus = 'loading' | 'no-primary' | 'error' | 'ready';

export interface ForecastViewModel {
  readonly horizons: readonly ForecastHorizonOption[];
  readonly status: ForecastStatus;
  readonly error: string | null;
  readonly stale: boolean;
  readonly data: ForecastDataViewModel | null;
  readonly links: { readonly wallets: string; readonly planning: string };
}

/** `horizon` — choose 1/3/6/12 months (kept in `?months=`); `retry` — reload after an error. */
export type ForecastIntent = { readonly type: 'horizon'; readonly horizon: ForecastHorizon } | { readonly type: 'retry' };
