import { DashboardBlockViewModel, DashboardRetryIntent } from './dashboard-block.view-model';

/**
 * Slot `dashboard.budget` — D07 «Бюджет месяца» on «Обзор» (docs/design/v2/02-dashboard.md, ADR-0015 §4).
 * Owner: pages/dashboard-page/DashboardComponent (keeps the chosen budget). Default renderer:
 * components/dashboard-budget/DashboardBudgetComponent.
 *
 * Amounts are the server's values as text (ADR-0005). Budgets of different currencies are never summed: with
 * several budgets of the month the user switches between them (`select-budget`).
 */

export interface DashboardBudgetCategoryViewModel {
  readonly id: string;
  readonly name: string;
  /** «actual / limit». */
  readonly text: string;
  readonly isOverspent: boolean;
}

export interface DashboardBudgetCurrencyViewModel {
  /** Budget id to pass with `select-budget`. */
  readonly id: string;
  readonly code: string;
  readonly selected: boolean;
}

export interface DashboardBudgetSummaryViewModel {
  readonly budgetedActualText: string;
  readonly limitText: string;
  readonly remainingText: string;
  readonly isOverspent: boolean;
  readonly unbudgetedText: string;
  /** Execution percent as text (e.g. «120»), or null when no limits are set (no percent is computed). */
  readonly percent: string | null;
  /** Bar width clamped to 0–100. */
  readonly width: number;
  /** The first categories of the budget. */
  readonly categories: readonly DashboardBudgetCategoryViewModel[];
  /** «2 категории» not listed, or null. */
  readonly moreCategoriesText: string | null;
  /** «3 операции» without a rate not counted, or null. */
  readonly excludedOperationsText: string | null;
  /** Budgets of the month (one per currency); a switch only when there are several. */
  readonly currencies: readonly DashboardBudgetCurrencyViewModel[];
}

export interface DashboardBudgetViewModel extends DashboardBlockViewModel {
  /** Present when the month has a budget. */
  readonly budget: DashboardBudgetSummaryViewModel | null;
  readonly links: { readonly budgets: string };
}

/** `select-budget` — show the budget of another currency of the same month. */
export type DashboardBudgetIntent = DashboardRetryIntent | { readonly type: 'select-budget'; readonly budgetId: string };
