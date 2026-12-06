import { DashboardBlockViewModel, DashboardRetryIntent } from './dashboard-block.view-model';

/**
 * Slot `dashboard.funds` — D08 «Фонды» on «Обзор» (docs/design/v2/02-dashboard.md, ADR-0010, ADR-0015 §4).
 * Owner: pages/dashboard-page/DashboardComponent. Default renderer: components/dashboard-funds/DashboardFundsComponent.
 *
 * Amounts are the server's values as text (ADR-0005). Semantics a theme must keep (ADR-0010): the percent is the
 * coverage of the goal by expenses and reserve; `isReached` is «цель достигнута расходами», not «резерв покрыт».
 */

export interface DashboardFundRowViewModel {
  readonly id: string;
  readonly name: string;
  /** «отложено … · ещё отложить …» and, once something was spent, «потрачено … · осталось до цели …». */
  readonly text: string;
  readonly isReached: boolean;
  /** Coverage percent as text (server progress, e.g. «60»), and the 0–100 bar width. */
  readonly percent: string;
  readonly width: number;
  /** Reserve coverage deficit, or null. */
  readonly deficitText: string | null;
}

export interface DashboardFundsViewModel extends DashboardBlockViewModel {
  readonly rows: readonly DashboardFundRowViewModel[];
  /** The server has more active funds than shown. */
  readonly hasMore: boolean;
  readonly links: { readonly funds: string };
}

export type DashboardFundsIntent = DashboardRetryIntent;
