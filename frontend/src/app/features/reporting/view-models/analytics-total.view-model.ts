/**
 * Slot `analytics.total` — «Сумма на дату» (UC-19 current total, UC-21 historical total; ADR-0010 В9, ADR-0012,
 * ADR-0015 §4): the «Сейчас» and «На прошлую дату» panels with the date picker.
 * Owner: pages/reporting-page/ReportingComponent (requests, the date form value, lookups).
 * Default renderer: components/total-view/TotalViewComponent.
 *
 * Amounts are the server's values formatted for display (ADR-0005). Semantics a theme must keep: the current total is
 * FREE funds (reserves of active funds subtracted) and is shown next to the actual balance and the reserve; the
 * historical total is the ACTUAL sum of balances (the reserve history is not stored).
 */

/** An amount ready to show: text and whether it is below zero. */
export interface TotalAmountViewModel {
  readonly text: string;
  readonly negative: boolean;
}

/** Wallets / accounts left out of the sum for a missing rate, as ready lines. */
export interface TotalExcludedViewModel {
  readonly wallets: readonly { readonly walletId: string; readonly text: string }[];
  readonly accounts: readonly { readonly accountId: string; readonly text: string }[];
}

export interface TotalCurrentDataViewModel {
  /** Free funds. */
  readonly amount: TotalAmountViewModel;
  readonly actualText: string;
  /** Reserved in funds, or null when the server did not send it. */
  readonly reservedText: string | null;
  /** Rate date text when it differs from today, else null. */
  readonly ratesAsOfText: string | null;
  readonly excluded: TotalExcludedViewModel;
}

export interface TotalHistoricalDataViewModel {
  readonly dateText: string;
  /** Actual sum of balances on that date. */
  readonly amount: TotalAmountViewModel;
  /** Always shown for a historical total. */
  readonly ratesAsOfText: string;
  readonly excluded: TotalExcludedViewModel;
}

/** `idle` — nothing requested yet (not shown); `no-primary` — no primary wallet (404). */
export type TotalCurrentStatus = 'idle' | 'loading' | 'no-primary' | 'error' | 'ready';

/** `empty` — no date shown yet; a running request keeps the previous state and sets `loading`. */
export type TotalHistoricalStatus = 'empty' | 'no-primary' | 'error' | 'ready';

export interface AnalyticsTotalViewModel {
  readonly current: {
    readonly status: TotalCurrentStatus;
    readonly error: string | null;
    readonly data: TotalCurrentDataViewModel | null;
  };
  readonly historical: {
    /** The picked date (`YYYY-MM-DD`, '' when none) — the owner keeps it; the picker reports `date`. */
    readonly date: string;
    readonly loading: boolean;
    readonly status: TotalHistoricalStatus;
    readonly error: string | null;
    readonly data: TotalHistoricalDataViewModel | null;
  };
  readonly links: { readonly wallets: string; readonly liquidity: string; readonly forecast: string };
}

/**
 * `retry-current` — reload the current total; `date` — the picked date changed; `show-historical` — «Показать» (also
 * the retry of a failed historical request).
 */
export type AnalyticsTotalIntent =
  | { readonly type: 'retry-current' }
  | { readonly type: 'date'; readonly date: string }
  | { readonly type: 'show-historical' };
