import { DashboardBlockViewModel, DashboardRetryIntent } from './dashboard-block.view-model';

/**
 * Slot `dashboard.wallets` — D06 «Кошельки» on «Обзор» (docs/design/v2/02-dashboard.md, ADR-0015 §4).
 * Owner: pages/dashboard-page/DashboardComponent (the data is the free-funds summary of the page). Default renderer:
 * components/dashboard-wallets/DashboardWalletsComponent.
 *
 * `status` is the state of the free-funds summary. With a primary wallet the rows are its per-wallet amounts
 * (`rows`, the first ones; `moreCount` the rest); without one (`no-primary`) the active wallets are listed with their
 * own balances (`lookupRows`). Amounts are the server's values as text (ADR-0005).
 */

export interface DashboardWalletRowViewModel {
  readonly id: string;
  readonly name: string;
  readonly currencyCode: string;
  readonly balanceText: string;
  readonly negative: boolean;
  /** Free amount of the wallet, only when something of it is reserved. */
  readonly freeText: string | null;
  readonly isPrimary: boolean;
  /** False — «не в общей сумме». */
  readonly includeInTotal: boolean;
  /** The wallet is not counted for lack of a rate (reason from the server), or null. */
  readonly excludedReason: string | null;
  /** Some accounts of the wallet have no rate and are not in its amounts (ADR-0012). */
  readonly hasExcludedAccounts: boolean;
}

export interface DashboardWalletLookupRowViewModel {
  readonly id: string;
  readonly name: string;
  readonly currencyCode: string;
  readonly balanceText: string;
  readonly negative: boolean;
}

export interface DashboardWalletsViewModel extends DashboardBlockViewModel {
  /** Shown rows of the summary (with data: empty → «Нет активных кошельков»). */
  readonly rows: readonly DashboardWalletRowViewModel[];
  /** Wallets of the summary not shown in `rows` («Ещё N»). */
  readonly moreCount: number;
  /** `no-primary`: the active wallets with their own balances. */
  readonly lookupRows: readonly DashboardWalletLookupRowViewModel[];
  readonly links: { readonly wallets: string };
}

export type DashboardWalletsIntent = DashboardRetryIntent;
