/**
 * Slot `planning.matrix` — «Планирование → Финансовый план» (`/planning/plan`, ADR-0017 §5, §11, §13, §14): the month
 * matrix of the read model GET /reporting/financial-plan below the page toolbar (month, horizon).
 * Owner: pages/matrix-page/PlanningMatrixComponent (period, the request, the mode, expanded rows, name lookups).
 * Default renderer: components/planning-matrix/PlanningMatrixTableComponent.
 *
 * Every amount is a server value formatted for display (ADR-0011 п. 9): a group row shows `months[].rows`, a total —
 * `months[].totals`; a detail row lists the amounts of its items one by one, nothing is summed on the client.
 *
 * Layout contract: only the matrix scrolls horizontally (never the page); the month headers and the row titles stay
 * visible (sticky) while it scrolls.
 */

/**
 * What the money cells show: `actual` — fact by operation date; `assigned` — the full schedule by effective date;
 * `remaining` — still to execute by effective date; `forecast` — expected by projection date (overdue carried to
 * today, budget estimates).
 */
export type PlanningMatrixMode = 'actual' | 'assigned' | 'remaining' | 'forecast';

export interface PlanningMatrixLink {
  readonly path: string;
  readonly query: Readonly<Record<string, string>>;
}

/** A month column. */
export interface PlanningMatrixColumnViewModel {
  /** `YYYY-MM`. */
  readonly month: string;
  /** «Дек 2026». */
  readonly label: string;
  /** «Факт» / «Сейчас» / «Прогноз» (timeframe of the month). */
  readonly timeframeLabel: string;
  readonly isCurrent: boolean;
  /** The month in the calendar. */
  readonly calendarLink: PlanningMatrixLink;
}

export type PlanningMatrixTone = 'default' | 'positive' | 'negative' | 'muted';

export interface PlanningMatrixCellViewModel {
  /** Formatted amount(s); «—» when the month has nothing for the row or the value is unavailable. */
  readonly text: string;
  readonly tone: PlanningMatrixTone;
  /** Date note under the amount (minimum of the balance): «27 дек». */
  readonly note: string | null;
}

/**
 * `group` — a matrix row of the read model (type, loan, budget category); `detail` — a plan / source inside an
 * expanded group; `total` — a section total; `subtotal` — «в т. ч.» line; `balance` — a balance line.
 */
export type PlanningMatrixRowKind = 'group' | 'detail' | 'total' | 'subtotal' | 'balance';

export interface PlanningMatrixRowViewModel {
  readonly key: string;
  readonly kind: PlanningMatrixRowKind;
  readonly label: string;
  /** Has detail rows (intent `toggle-row`). */
  readonly expandable: boolean;
  readonly expanded: boolean;
  /** The source of the row: plan, loan, budgets. */
  readonly link: PlanningMatrixLink | null;
  /** One per column, in column order. */
  readonly cells: readonly PlanningMatrixCellViewModel[];
}

export interface PlanningMatrixSectionViewModel {
  readonly key: 'income' | 'expense' | 'budgets' | 'cash' | 'reserves' | 'free';
  readonly title: string;
  readonly rows: readonly PlanningMatrixRowViewModel[];
}

/** A loan obligation without a date (`scheduled.undatedLoanObligations`): not in any month. */
export interface PlanningMatrixUndatedViewModel {
  readonly key: string;
  readonly label: string;
  /** Remaining in the calculation currency (or in the loan currency when there is no rate). */
  readonly amountText: string;
  readonly link: PlanningMatrixLink;
}

export interface PlanningMatrixViewModel {
  /**
   * `loading` — the first load (nothing to show yet); `error` — it failed (`errorMessage`, intent `retry`);
   * `empty` — the period has no months; `ready` — `columns`/`sections` are filled.
   */
  readonly status: 'loading' | 'error' | 'empty' | 'ready';
  readonly errorMessage: string | null;
  /** A reload is running while the previous data is still shown. */
  readonly refreshing: boolean;
  /** A reload failed: the previous data stays, the message is shown with `retry`. */
  readonly staleError: string | null;
  /** «Суммы в USD». */
  readonly currencyCaption: string;
  readonly mode: PlanningMatrixMode;
  readonly modes: readonly { readonly id: PlanningMatrixMode; readonly label: string }[];
  readonly columns: readonly PlanningMatrixColumnViewModel[];
  readonly sections: readonly PlanningMatrixSectionViewModel[];
  /** No income/expense rows in the period (only totals and balances). */
  readonly noMovements: boolean;
  readonly undated: readonly PlanningMatrixUndatedViewModel[];
  /**
   * The real reasons of missing amounts with the months they touch (#142: «Нет курса EUR → USD — не учтено: 1 (Дек 2026)»),
   * null when complete. It is the only mark of incompleteness: the month columns carry none.
   */
  readonly incompleteNote: string | null;
}

/** `set-mode` — switch the cells; `toggle-row` — expand/collapse a group (`key`); `retry` — reload. */
export type PlanningMatrixIntent =
  | { readonly type: 'set-mode'; readonly mode: PlanningMatrixMode }
  | { readonly type: 'toggle-row'; readonly key: string }
  | { readonly type: 'retry' };
