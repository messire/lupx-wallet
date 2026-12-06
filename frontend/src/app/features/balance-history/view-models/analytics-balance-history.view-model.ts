import { BalanceSnapshot } from '../../../data-access/balance-history/balance-history-api.models';

/**
 * Slot `analytics.balance-history` — «История за период» on «История баланса» (UC-20, ADR-0012 К5, docs/design/v2/03
 * §3.6 «Баланс», ADR-0015 §4): quick periods, the date range, the chart, the table and «Загрузить ещё».
 * Owner: pages/balance-history-page/BalanceHistoryComponent (wallet/account choice, range form value, validation,
 * requests with race protection, pagination, retry of the last request).
 * Default renderer: components/balance-history-panel/BalanceHistoryPanelComponent. Shown when a wallet is selected.
 *
 * This is the ACTUAL balance history (end of day), not free funds — the reserve history is not stored. Amounts are the
 * server's values formatted for display (ADR-0005); `chart` carries the server's snapshots for a theme that draws its
 * own chart (plot coordinates only; labels come from the texts).
 */

export interface BalanceHistoryPresetViewModel {
  readonly days: number;
  readonly label: string;
  /** The applied period is exactly this preset (ending today). */
  readonly active: boolean;
}

export interface BalanceHistoryRowViewModel {
  readonly date: string;
  readonly dateText: string;
  readonly balanceText: string;
  readonly negative: boolean;
  /** Before the accounting start — the balance is 0 by rule. */
  readonly beforeStart: boolean;
  /** Accounts without a rate on that date (currency codes), or null. */
  readonly noRateText: string | null;
}

export interface AnalyticsBalanceHistoryViewModel {
  /** «Показано: N», «—» while loading/failed, null before the first request. */
  readonly countLabel: string | null;
  readonly presets: readonly BalanceHistoryPresetViewModel[];
  /** The range fields (`YYYY-MM-DD`, '' when empty) — the owner keeps them; the fields report `range`. */
  readonly range: { readonly from: string; readonly to: string };
  /** A request (first page, «Загрузить ещё» or retry) is running. */
  readonly loading: boolean;
  /** Client-side range validation message, or null. */
  readonly validationError: string | null;
  /** The period actually requested: texts and the matching preset (days) or null; null before the first request. */
  readonly period: { readonly fromText: string; readonly toText: string; readonly presetDays: number | null } | null;
  /** Error of the last request (first page or next page), or null. */
  readonly loadError: string | null;
  /** Chart input; null without an applied period. */
  readonly chart: {
    readonly snapshots: readonly BalanceSnapshot[];
    readonly from: string;
    readonly to: string;
    readonly currencyCode: string;
    readonly accountingStartDate: string | null;
  } | null;
  /** Loaded days (may be a part of the period, see `hasMore`). */
  readonly rows: readonly BalanceHistoryRowViewModel[];
  readonly hasMore: boolean;
  /** Accessible name of the table region: wallet and account. */
  readonly tableLabel: string;
}

/**
 * `preset` — the last N days (sets the range and requests it); `range` — a range field changed; `show` — «Показать
 * историю»; `retry` — repeat the last failed request; `load-more` — «Загрузить ещё».
 */
export type AnalyticsBalanceHistoryIntent =
  | { readonly type: 'preset'; readonly days: number }
  | { readonly type: 'range'; readonly from: string; readonly to: string }
  | { readonly type: 'show' }
  | { readonly type: 'retry' }
  | { readonly type: 'load-more' };
