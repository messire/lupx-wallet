import { DashboardBlockViewModel, DashboardRetryIntent } from './dashboard-block.view-model';

/**
 * Slot `dashboard.payments` — D04 «Ближайшие платежи» (30 days) on «Обзор» (docs/design/v2/02-dashboard.md,
 * ADR-0015 §4). Owner: pages/dashboard-page/DashboardComponent. Default renderer:
 * components/dashboard-payments/DashboardPaymentsComponent. Not rendered without a primary wallet.
 *
 * Amounts are the server's values as text (ADR-0005); the list is the first rows of the server answer, the total
 * and the count cover all of it.
 */

export interface DashboardPaymentRowViewModel {
  /** Stable track key. */
  readonly key: string;
  readonly kind: 'loan' | 'planned';
  /** Loan name and creditor, or the operation type of a planned expense. */
  readonly title: string;
  /** ISO date and its «5 дек.» text. */
  readonly date: string;
  readonly dateText: string;
  readonly isOverdue: boolean;
  readonly amountText: string;
}

export interface DashboardPaymentsSummaryViewModel {
  readonly totalText: string;
  /** «3 ожидаемых платежа» — count of all expected payments. */
  readonly countText: string;
  /** Overdue amount, or null when nothing is overdue. */
  readonly overdueText: string | null;
  /** Some payments have no exchange rate and are not in the total. */
  readonly incomplete: boolean;
}

export interface DashboardPaymentsViewModel extends DashboardBlockViewModel {
  /** Present when there is at least one expected payment. */
  readonly summary: DashboardPaymentsSummaryViewModel | null;
  readonly rows: readonly DashboardPaymentRowViewModel[];
  readonly links: { readonly calendar: string };
}

export type DashboardPaymentsIntent = DashboardRetryIntent;
