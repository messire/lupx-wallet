/**
 * Slot `budgets.list` — the «Бюджет месяца» tab of «Бюджеты» below its toolbar: the budget totals, the execution by
 * category (limit, actual, remaining or overspent), the «Без бюджета» row, applied rates and expenses left out for a
 * missing rate (docs/design/v2/03 §3.3, ADR-0010 §5, ADR-0015 §4).
 * Owner: pages/budgets-page/BudgetsComponent (month switch, budget currency switch, requests, the limit/create/confirm
 * dialogs and writes; the «Категории расходов» tab stays in the page). Default renderer:
 * components/budgets-list/BudgetsListComponent.
 *
 * Every amount and percentage comes from the server execution report, formatted for display in the budget currency
 * (ADR-0005); expenses in other currencies were converted by the server at the rate of the operation date. Overspent
 * is spelled out in text, never shown by colour only.
 */

/** A whole-percent bar: `percentText` is the real value, `meterWidth` the bar width clamped to 0–100. */
export interface BudgetMeterViewModel {
  readonly percentText: string;
  readonly meterWidth: number;
}

export interface BudgetCategoryRowViewModel {
  readonly categoryId: string;
  readonly name: string;
  /** False — the category was deactivated (still has a limit). */
  readonly active: boolean;
  readonly overspent: boolean;
  readonly limitText: string;
  readonly actualText: string;
  /** Null when the limit is zero (no meaningful percentage). */
  readonly meter: BudgetMeterViewModel | null;
  /** Remaining amount, or «Перерасход …». */
  readonly remainingText: string;
  /**
   * «осталось 400 USD · в день 15.38 USD» — the owner's rule (ADR-0017 §13): what is left of the limit by the fact,
   * max(0, limit − fact), spread over the remaining days of the month; both amounts come from the server
   * (`remainingToSpend`, `remainingPerDay` of GET /reporting/financial-plan), only formatted. Null for a past month,
   * without them or when nothing is left.
   */
  readonly remainingPerDayText: string | null;
  /** Accessible names of «Изменить» / «Убрать» (intents `edit-limit` / `remove-limit`). */
  readonly editLabel: string;
  readonly removeLabel: string;
}

export interface BudgetExecutionViewModel {
  /** Some expenses have no rate and are not in the sums: the warning text, else null. */
  readonly incompleteNotice: string | null;
  readonly limitText: string;
  readonly categoriesWithLimitCount: number;
  readonly budgetedActualText: string;
  /** Spent of the limit; null when the total limit is zero. */
  readonly budgetedMeter: BudgetMeterViewModel | null;
  readonly overspent: boolean;
  /** «Осталось» or «Перерасход». */
  readonly remainingTitle: string;
  /** Remaining amount, `−…` when overspent. */
  readonly remainingText: string;
  readonly remainingHint: string;
  /** Remaining in the totals row of the table: amount or «Перерасход …». */
  readonly remainingCellText: string;
  readonly actualText: string;
  /** Expenses outside the budget categories («Без бюджета»). */
  readonly unbudgetedActualText: string;
  readonly categories: readonly BudgetCategoryRowViewModel[];
  /** Source of the historical rates. */
  readonly rateSource: string;
  readonly appliedRates: readonly { readonly key: string; readonly text: string; readonly fallbackNote: string | null }[];
  readonly excludedOperations: readonly { readonly id: string; readonly text: string }[];
}

export interface BudgetsListViewModel {
  /**
   * `loading` — the month's budgets load; `error` — they failed (`errorMessage`, intent `retry`); `no-budget` — the
   * month has no budget (`noBudgetTitle`); `execution-loading` — the budget is known, its execution loads;
   * `execution-error` — the execution failed (`errorMessage`, intent `retry-execution`); `ready` — `execution`.
   */
  readonly status: 'loading' | 'error' | 'no-budget' | 'execution-loading' | 'execution-error' | 'ready';
  readonly errorMessage: string | null;
  readonly noBudgetTitle: string;
  /** Currency code of the selected budget. */
  readonly currencyCode: string;
  /** «Добавить лимит» is possible (an active category without a limit exists). */
  readonly canAddLimit: boolean;
  /** No categories at all: hint to create them on the «Категории расходов» tab. */
  readonly noCategoriesHint: boolean;
  readonly execution: BudgetExecutionViewModel | null;
}

/**
 * `retry` — reload the month's budgets; `retry-execution` — recalculate the execution; `add-limit` — «Добавить
 * лимит»; `edit-limit` / `remove-limit` — a category limit; `delete-budget` — «Удалить бюджет» (the page confirms).
 */
export type BudgetsListIntent =
  | { readonly type: 'retry' | 'retry-execution' | 'add-limit' | 'delete-budget' }
  | { readonly type: 'edit-limit' | 'remove-limit'; readonly categoryId: string };
