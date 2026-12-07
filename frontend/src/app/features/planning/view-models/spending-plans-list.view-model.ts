import { SpendingPlanStatus } from '../../../data-access/spending-plans/spending-plans-api.models';
import { SpendingTone } from '@shared/spending-plans/spending-plan-text';

/**
 * Slot `planning.spending-list` — «Планирование → Планы расходов» (`/planning/spending`, issue #67, ADR-0019 §11): the
 * plans grouped into active, future and completed, each row with its period, day progress, spent of the amount, the
 * remainder (a negative one is shown as is) and today's average limit.
 * Owner: pages/spending-plans-page/SpendingPlansPageComponent (request, create dialog). Default renderer:
 * components/spending-plans-list/SpendingPlansListComponent.
 *
 * Every amount is a server value formatted for display (ADR-0005); the client computes nothing.
 */

export interface SpendingPlanRowViewModel {
  readonly id: string;
  readonly name: string;
  /** Router link of the detail page. */
  readonly link: string;
  readonly status: SpendingPlanStatus;
  readonly periodText: string;
  /** «день 6 из 20», «20 дней». */
  readonly daysText: string;
  /** Period progress bar width 0–100 (completed days). */
  readonly daysWidth: number;
  readonly spentText: string;
  readonly amountText: string;
  readonly remainingText: string;
  readonly remainingNegative: boolean;
  /** «в среднем на день, включая сегодня» — only for an active plan. */
  readonly todayLimitText: string | null;
  /** Deviation to today with its sign, null for a future plan. */
  readonly deviationText: string | null;
  readonly deviationTone: SpendingTone;
  /** Some facts had no rate: the values are incomplete. */
  readonly partial: boolean;
}

export interface SpendingPlanGroupViewModel {
  readonly status: SpendingPlanStatus;
  /** «Активные», «Будущие», «Завершённые». */
  readonly title: string;
  readonly rows: readonly SpendingPlanRowViewModel[];
}

export interface SpendingPlansListViewModel {
  readonly status: 'loading' | 'error' | 'empty' | 'ready';
  readonly errorMessage: string | null;
  /** Non-empty groups in the order active, future, completed. */
  readonly groups: readonly SpendingPlanGroupViewModel[];
}

/** `retry` — reload the list; `create` — «Новый план» from the empty state. */
export type SpendingPlansListIntent = { readonly type: 'retry' | 'create' };
