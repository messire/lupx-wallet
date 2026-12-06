/**
 * Slot `liquidity.payments` — «Ближайшие платежи» on «Обзор → Свободные средства» (#12, ADR-0010 §7 В9, ADR-0015 §4).
 * Owner: pages/free-funds-page/FreeFundsComponent (horizon control, request, states).
 * Default renderer: components/liquidity-payments/LiquidityPaymentsComponent.
 *
 * Upcoming payments are shown separately and are NOT subtracted from free funds — a theme must keep that meaning.
 * Amounts are the server's values formatted for display (ADR-0005).
 */

/** A route with query parameters, for `[routerLink]` + `[queryParams]`. */
export interface LiquidityPaymentLink {
  readonly path: string;
  readonly query: Readonly<Record<string, string>>;
}

export interface LiquidityPaymentViewModel {
  /** Unique key of the item (kind + plan/loan + dates). */
  readonly key: string;
  readonly dateText: string;
  /** «Аренда» or «Ипотека · Сбербанк». */
  readonly title: string;
  /** The loan detail or the plan detail. */
  readonly link: LiquidityPaymentLink;
  readonly kindLabel: string;
  /** Original occurrence date text of a moved plan occurrence, else null. */
  readonly movedFromText: string | null;
  readonly walletName: string | null;
  readonly overdue: boolean;
  /** Amount left to pay, in the item currency. */
  readonly amountText: string;
  /** In the primary wallet currency when it differs from the item currency, else null. */
  readonly convertedText: string | null;
  /** No rate — the item is not in the total. */
  readonly noRate: boolean;
}

export interface LiquidityPaymentsDataViewModel {
  readonly toText: string;
  readonly totalText: string;
  /** Overdue items: count and amount, or null when none. */
  readonly overdue: { readonly count: number; readonly text: string } | null;
  readonly items: readonly LiquidityPaymentViewModel[];
  /** Currencies without a rate, as ready lines. */
  readonly missingRates: readonly { readonly currencyId: string; readonly text: string }[];
}

/**
 * `loading` — the first request; `error` — with `error`; `ready` — `data` is set (`stale` while a request for another
 * horizon runs); `unavailable` — no primary wallet (the free-funds block explains it), nothing to show.
 */
export type LiquidityPaymentsStatus = 'loading' | 'error' | 'ready' | 'unavailable';

export interface LiquidityPaymentsViewModel {
  /** Horizon in days: options and the selected one. */
  readonly days: { readonly options: readonly { readonly value: string; readonly label: string }[]; readonly selected: string };
  readonly status: LiquidityPaymentsStatus;
  readonly error: string | null;
  readonly stale: boolean;
  readonly data: LiquidityPaymentsDataViewModel | null;
}

/** `days` — choose the horizon; `retry` — reload after an error. */
export type LiquidityPaymentsIntent = { readonly type: 'days'; readonly days: string } | { readonly type: 'retry' };
