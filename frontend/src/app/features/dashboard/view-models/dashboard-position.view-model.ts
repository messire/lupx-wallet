/**
 * Slot `dashboard.position` — D01 «Финансовое положение» on «Обзор» (docs/design/v2/02-dashboard.md, ADR-0015 §4).
 * Owner: FinancialSummaryComponent (reads the page's DashboardFacade, builds this view model, handles intents).
 * Default renderer: components/financial-position/FinancialPositionComponent.
 *
 * Everything is already formatted for display: amounts are the server's values as text (ADR-0005 — the client
 * computes no money), flags tell what is negative. A renderer must show every state below (loading, no primary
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

export interface DashboardPositionAmounts {
  /** Currency code of the primary wallet ('' when unknown). */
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
  /** Routes the block links to. */
  readonly links: { readonly wallets: string; readonly details: string };
}

/** `retry` — reload the position after an error. */
export type DashboardPositionIntent = { readonly type: 'retry' };
