/**
 * Slot `dashboard.alerts` — D02 «Предупреждения» on «Обзор» (docs/design/v2/02-dashboard.md, ADR-0015 §4).
 * Owner: pages/dashboard-page/DashboardComponent (builds the list from the server answers, decides when the block
 * is shown). Default renderer: components/dashboard-alerts/DashboardAlertsComponent.
 *
 * The owner renders the slot only when there is something to say: at least one warning or an incomplete check
 * (`incomplete`). «Предупреждений нет» and «Проверяем данные…» stay a quiet status in the page header.
 * Warnings are derived from server fields only (no recalculation); texts are ready to show.
 */

export interface DashboardAlertViewModel {
  readonly id: string;
  /** `danger` — money is already short (deficit, overdue, negative forecast); `warning` — incomplete or upcoming. */
  readonly tone: 'warning' | 'danger';
  readonly text: string;
  /** Route of the screen where the user resolves it, and the link text. */
  readonly link: string;
  readonly linkLabel: string;
}

export interface DashboardAlertsViewModel {
  readonly items: readonly DashboardAlertViewModel[];
  /** Some reporting source failed — the list may be incomplete. */
  readonly incomplete: boolean;
  /** At least one item has tone `danger` (the block takes the danger tone). */
  readonly hasDanger: boolean;
}

/** The block has no actions of its own: its links are routes in the view model. */
export type DashboardAlertsIntent = never;
