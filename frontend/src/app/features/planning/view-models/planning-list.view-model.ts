import { BadgeTone } from '@shared/ui/badge/badge.component';

/**
 * Slot `planning.list` — the «Планы» tab of «Планирование» (`/planning/plans`) below its status and kind filters: the planned transactions
 * with their amount, recurrence, start, wallet and status (docs/design/v2/03 §3.3, ADR-0010 §6, ADR-0015 §4).
 * Owner: pages/planning-page/PlanningComponent (status and one-off/recurring filters, paging, `?planId=`, the plan dialogs and writes).
 * Default renderer: components/plans-list/PlansListComponent.
 *
 * Amounts are server values formatted for display (ADR-0005). A plan is an expectation, not a fact: it changes no
 * balance until an occurrence is executed.
 */

export interface PlanRowViewModel {
  readonly id: string;
  /** Description, else the operation type name. */
  readonly title: string;
  /** «Доход · Зарплата». */
  readonly subtitle: string;
  /** Signed amount of the plan (`+` income, `−` expense). */
  readonly amountText: string;
  /** Income (positive tone). */
  readonly positive: boolean;
  readonly recurrenceText: string;
  /** «Разовый» / «Повторяющийся» — the kind of the plan (ADR-0017 §11: «Планы» — one-off and recurring). */
  readonly kindLabel?: string;
  /** A one-off plan (no recurrence): `recurrenceText` repeats the kind. */
  readonly once?: boolean;
  readonly startText: string;
  /** Wallet name or «Не выбран». */
  readonly walletText: string;
  readonly statusLabel: string;
  readonly statusTone: BadgeTone;
  /** Accessible name of the «···» button (intent `actions`). */
  readonly actionsLabel: string;
}

export interface PlanningListViewModel {
  /**
   * `loading` — first load (nothing to show yet); `error` — the list or its next page failed (`errorMessage`, intent
   * `retry`); `empty` — no plans (`empty` holds the text, it differs with a status filter); `ready` — `plans`.
   */
  readonly status: 'loading' | 'error' | 'empty' | 'ready';
  readonly errorMessage: string | null;
  readonly empty: { readonly title: string; readonly description: string } | null;
  readonly plans: readonly PlanRowViewModel[];
  /** More pages exist (intent `load-more`). */
  readonly hasMore: boolean;
  /** A page is loading while the list is shown. */
  readonly loadingMore: boolean;
}

/** `details` — open the plan detail; `actions` — the plan's actions; `retry` — reload the list; `load-more` — next page. */
export type PlanningListIntent =
  | { readonly type: 'details' | 'actions'; readonly planId: string }
  | { readonly type: 'retry' }
  | { readonly type: 'load-more' };
