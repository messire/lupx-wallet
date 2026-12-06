import { DashboardBlockViewModel, DashboardRetryIntent } from './dashboard-block.view-model';

/**
 * Slot `dashboard.recent` — D09 «Последние операции» on «Обзор» (docs/design/v2/02-dashboard.md, ADR-0015 §4).
 * Owner: pages/dashboard-page/DashboardComponent. Default renderer:
 * components/dashboard-recent/DashboardRecentComponent.
 *
 * The newest active operations (transfers are not merged in — they are linked). Amounts are the server's values as
 * text with their sign (ADR-0005); `tone` tells income from expense.
 */

export interface DashboardRecentRowViewModel {
  readonly id: string;
  readonly title: string;
  /** «5 дек. · Кошелёк». */
  readonly meta: string;
  readonly amountText: string;
  readonly tone: 'positive' | 'negative' | 'neutral';
}

export interface DashboardRecentViewModel extends DashboardBlockViewModel {
  readonly rows: readonly DashboardRecentRowViewModel[];
  /** Look-back window searched, days (for the empty state). */
  readonly windowDays: number;
  readonly links: { readonly operations: string; readonly transfers: string };
}

export type DashboardRecentIntent = DashboardRetryIntent;
