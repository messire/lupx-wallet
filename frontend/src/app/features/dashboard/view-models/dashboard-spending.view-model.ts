import { SpendingTone } from '@shared/spending-plans/spending-plan-text';
import { DashboardBlockViewModel, DashboardRetryIntent } from './dashboard-block.view-model';

/**
 * Slot `dashboard.spending` — the compact card of an active spending plan on «Обзор» (issue #67, ADR-0019 §11).
 * Owner: pages/dashboard-page/DashboardComponent (keeps the chosen plan in localStorage). Default renderer:
 * components/dashboard-spending/DashboardSpendingComponent. The page leaves the block out only once loaded without
 * active plans (loading and error are shown). Amounts are server values as text (ADR-0005).
 */

export interface DashboardSpendingOptionViewModel {
  readonly id: string;
  readonly name: string;
  readonly selected: boolean;
}

export interface DashboardSpendingPlanViewModel {
  readonly id: string;
  readonly name: string;
  readonly link: string;
  readonly periodText: string;
  readonly daysText: string;
  readonly daysWidth: number;
  readonly remainingText: string;
  readonly remainingNegative: boolean;
  /** «в среднем на день, включая сегодня»; null when the server has none. */
  readonly todayLimitText: string | null;
  readonly todayLimitLabel: string;
  readonly deviationText: string;
  readonly deviationTone: SpendingTone;
  /** «экономия» / «перерасход» / «в графике». */
  readonly deviationLabel: string;
  readonly partial: boolean;
}

export interface DashboardSpendingViewModel extends DashboardBlockViewModel {
  /** Active plans to choose from (a selector only when there are several). */
  readonly options: readonly DashboardSpendingOptionViewModel[];
  readonly plan: DashboardSpendingPlanViewModel | null;
  readonly links: { readonly list: string };
}

/** `select-plan` — show another active plan (remembered). */
export type DashboardSpendingIntent = DashboardRetryIntent | { readonly type: 'select-plan'; readonly planId: string };
