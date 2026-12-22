/**
 * Slot `dashboard.position` — D01 «Финансовое положение» on «Обзор» (docs/design/v2/02-dashboard.md, ADR-0015 §4).
 * Owner: FinancialSummaryComponent (reads the page's DashboardFacade, builds this view model, handles intents).
 * Default renderer: components/financial-position/FinancialPositionComponent.
 *
 * Everything is already formatted for display: amounts are the server's values as text (ADR-0005 — the client
 * computes no money; another currency is calculated by the server, #138), flags tell what is negative. A renderer must show every state below (loading, no primary
 * wallet, error with retry, stale data, incomplete sum) and must not import data-access or the facade.
 */

/** `success`/`empty` — the server answered; `no-primary` — there is no primary wallet yet (onboarding). */
export type DashboardPositionStatus = 'loading' | 'success' | 'empty' | 'no-primary' | 'error';

/** How the actual balance splits (see dashboard.models buildComposition): a bar only when it is meaningful. */
export interface DashboardPositionComposition {
  readonly kind: 'bar' | 'deficit' | 'zero' | 'negative';
  /** Bar segment widths in percent (plot coordinates only), for `bar`. */
  readonly freeShare: number;
  readonly reservedShare: number;
}

/** #138: the currencies the card can show its balances in, in the order of the switch. */
export type DashboardPositionCurrencyCode = 'USD' | 'EUR' | 'RSD';

/** Shaped as a SegmentedChoiceOption (shared/ui/segmented-choice): a renderer passes the options as they are. */
export interface DashboardPositionCurrencyOption {
  readonly value: DashboardPositionCurrencyCode;
  /** The code as shown on the button. */
  readonly label: string;
  /** The active option (aria-pressed). */
  readonly selected: boolean;
  /** Why the currency cannot be shown (no rate, not in the reference data); null — available or not known yet. */
  readonly unavailableReason: string | null;
}

/**
 * #138: the USD | EUR | RSD switch of the card (only inside the card: the base currency and the other blocks do not change).
 * `unavailable` — the selected currency cannot be shown: `amounts` is null and the reason is shown instead of numbers.
 */
export interface DashboardPositionCurrency {
  readonly options: readonly DashboardPositionCurrencyOption[];
  readonly unavailable: { readonly code: DashboardPositionCurrencyCode; readonly reason: string } | null;
}

export interface DashboardPositionAmounts {
  /** Currency code of the amounts (the selected currency, or the primary wallet's; '' when unknown). */
  readonly currencyCode: string;
  /** Free funds split for typesetting: integer part, fraction with its dot (or ''), currency code. */
  readonly free: { readonly integer: string; readonly fraction: string; readonly code: string };
  readonly freeText: string;
  readonly freeNegative: boolean;
  readonly actualText: string;
  readonly reservedText: string;
  readonly deficitText: string;
  readonly composition: DashboardPositionComposition;
  /** Wallets/accounts not counted for lack of an exchange rate. */
  readonly excluded: readonly { readonly id: string; readonly name: string; readonly reason: string }[];
  /** «Курсы на 30 нояб.» date text and the rate source. */
  readonly ratesAsOf: string;
  readonly rateSource: string;
}

export interface DashboardPositionViewModel {
  readonly status: DashboardPositionStatus;
  /** Error text of the last failed request (status `error`). */
  readonly error: string | null;
  /** `amounts` are the last successful answer and a newer request is running (`status` loading) or failed. */
  readonly stale: boolean;
  /** For `no-primary`: true — there are no wallets at all (create one), false — assign a primary one. */
  readonly noWallets: boolean;
  readonly amounts: DashboardPositionAmounts | null;
  /** #138: the currency switch; null — not offered (no report yet, or the currency of the report is unknown). */
  readonly currency: DashboardPositionCurrency | null;
  /** Routes the block links to. */
  readonly links: { readonly wallets: string; readonly details: string };
}

/** `retry` — reload the position after an error; `select-currency` — show the card in another currency (#138). */
export type DashboardPositionIntent =
  | { readonly type: 'retry' }
  | { readonly type: 'select-currency'; readonly code: DashboardPositionCurrencyCode };
