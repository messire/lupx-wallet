import { BadgeTone } from '@shared/ui/badge/badge.component';

/**
 * Slot `planning.calendar` — the «Календарь» tab of «Календарь и планы» below its toolbar: month totals, notices,
 * the month grid with the day panel, or the list of days (docs/design/v2/03 §3.3, ADR-0010 §6, ADR-0015 §4).
 * Owner: pages/planning-page/PlanningComponent (month, view switch, plan filter, requests, the occurrence dialogs,
 * keyboard navigation of the grid and the drag-and-drop move). Default renderer:
 * components/planning-calendar/PlanningCalendarComponent.
 *
 * Amounts are server values formatted for display (ADR-0005): sums of days and of the month come from the financial plan
 * read model (ADR-0017 §11) — the client adds nothing up. A plan occurrence is a plan, not a fact: it changes no balance
 * until executed; loan payments are events of the loan schedules with a link to the loan.
 *
 * DOM contract the owner relies on (keep it in a theme renderer, or the feature degrades):
 * - the month grid element (`role="grid"`, class `month__grid`) forwards its `keydown` as `grid-keydown`; inside it
 *   every day is a focusable element with `data-date="<yyyy-MM-dd>"` and `tabindex` 0 only for `day.tabStop`, -1
 *   otherwise (the owner moves the roving Tab stop and focuses `[data-date]` inside the grid; Escape cancels a drag);
 * - every day `[data-date]` of the grid (adjacent months and empty days too) forwards its `contextmenu` as
 *   `day-context-menu` with its own `date` (required: the day context menu, issue #65 §3); the touch long press on a day
 *   is detected by the owner on `.month__grid [data-date]` (no extra intent), a move cancels it;
 * - drag-and-drop move is optional: forward the chip's pointer/touch/contextmenu events as `chip-*` intents to support
 *   it (the drop target is found with `elementFromPoint` → closest `.month__grid [data-date]`); without them an
 *   occurrence is moved through «Действия» → «Перенести…».
 */

export type PlanningCalendarView = 'month' | 'list';

/**
 * Not yet executed sums of the month («Осталось») in the calculation currency of the financial plan, signed for display
 * (`totals.schedule.remaining*`, or the `scheduled.byPlan[]` row with the plan filter — ADR-0017 §11). The same value
 * and the same label as «Осталось доходов / расходов» of the Обзор and the mode «Осталось» of the matrix.
 */
export interface PlanningPeriodTotalViewModel {
  readonly currencyId: string;
  readonly currencyCode: string;
  /** «Осталось» (glossary PLANNING_TERMS.remaining). */
  readonly label: string;
  /** Wallet scope of the shared state: «Кошельки «в общей сумме»» / «Все кошельки» / «Кошельки: A, B». */
  readonly scopeText: string;
  /** `+…` — expected income. */
  readonly incomeText: string;
  /** `−…` — expected expense. */
  readonly expenseText: string;
  /** The totals cover only the plan of the filter: label them as a subset («План «Аренда»»); null — the whole schedule. */
  readonly subsetLabel?: string | null;
  /** Some items have no rate to the calculation currency: the sums are incomplete. */
  readonly incomplete?: boolean;
}

/** Expected sums of a day from `scheduled.days[]` (or the filtered plan's item), signed for display. */
export interface PlanningCalendarDayAmountsViewModel {
  readonly incomeText: string | null;
  readonly expenseText: string | null;
  /** Some items of the day have no rate: the sums are incomplete. */
  readonly incomplete: boolean;
}

/** An event inside a month-grid day. */
export interface PlanningCalendarChipViewModel {
  readonly key: string;
  readonly title: string;
  readonly kind: 'income' | 'expense' | 'loan';
  /** Overdue occurrence / overdue loan payment. */
  readonly attention: boolean;
  /** Executed or skipped occurrence, paid loan payment. */
  readonly done: boolean;
  /** Can be moved by drag-and-drop (active plan, not skipped, not executed). */
  readonly draggable: boolean;
  /** Being dragged right now. */
  readonly dragging: boolean;
}

export interface PlanningCalendarDayViewModel {
  /** `yyyy-MM-dd`. */
  readonly date: string;
  /** Day of month. */
  readonly day: number;
  /** False for days of the adjacent months shown to complete the weeks. */
  readonly inMonth: boolean;
  readonly isToday: boolean;
  readonly selected: boolean;
  /** Holds the single Tab stop of the grid (roving tabindex). */
  readonly tabStop: boolean;
  /** The day under a dragged occurrence. */
  readonly dropTarget: boolean;
  /** Accessible name: the date and the number of events. */
  readonly ariaLabel: string;
  /** The first events of the day (the grid shows a few). */
  readonly chips: readonly PlanningCalendarChipViewModel[];
  /** Events of the day not in `chips` («+N»), 0 when none. */
  readonly moreCount: number;
  /** Expected sums of the day from the read model; null — nothing expected (or the read model is not loaded). */
  readonly amounts?: PlanningCalendarDayAmountsViewModel | null;
}

/** One event (plan occurrence or loan payment) in the day panel and in the list view. */
export interface PlanningCalendarEventViewModel {
  readonly key: string;
  readonly kind: 'plan' | 'loan';
  readonly title: string;
  /** Kind and type, and for a plan the wallet: «Расход · Аренда · Карта». */
  readonly subtitle: string;
  /** Extra lines: moved from…, amount changed, partially executed / paid. */
  readonly notes: readonly string[];
  /** Signed amount (`+` income, `−` expense or loan payment). */
  readonly amountText: string;
  /** Income (positive tone). */
  readonly positive: boolean;
  readonly statusLabel: string;
  readonly statusTone: BadgeTone;
  /** Plan occurrence: accessible name of «Действия» (intent `occurrence-actions`); null for a loan payment. */
  readonly actionsLabel: string | null;
  /** Loan payment: link to the loan (its payment form when payable); null for a plan occurrence. */
  readonly loanLink: { readonly label: string; readonly path: string; readonly query: Readonly<Record<string, string>> } | null;
  /**
   * Loan payment: «Изменить сумму платежа» of this exact item (#121, ADR-0026 §3–§4) — the loans page opens the shared
   * dialog by `loanId` + `position`; null for a plan occurrence or an item whose amount cannot be changed.
   */
  readonly loanAmountLink: { readonly label: string; readonly path: string; readonly query: Readonly<Record<string, string>> } | null;
}

export interface PlanningCalendarDayGroupViewModel {
  readonly date: string;
  /** «5 декабря, суббота». */
  readonly title: string;
  readonly isToday: boolean;
  readonly events: readonly PlanningCalendarEventViewModel[];
}

export interface PlanningCalendarViewModel {
  readonly view: PlanningCalendarView;
  /**
   * `loading` — first load of the month (nothing to show yet); `error` — the month failed to load (`errorMessage`,
   * intent `retry`); `ready` — `weeks`/`dayGroups` are filled.
   */
  readonly status: 'loading' | 'error' | 'ready';
  readonly errorMessage: string | null;
  /** The month is being reloaded while the previous data is still shown. */
  readonly refreshing: boolean;
  /** «Декабрь 2026» — accessible name of the grid. */
  readonly monthLabel: string;

  /** Empty while the financial plan has not loaded (`totalsError` — it failed, intent `retry-totals`). */
  readonly totals: readonly PlanningPeriodTotalViewModel[];
  readonly totalsError?: string | null;
  readonly overdueCount: number;
  /** Overdue sums of the month from the read model (`schedule.overdue*`): «−800 USD»; '' — none or a plan filter. */
  readonly overdueHint: string;
  /** Loan payments of the month; null when the calendar is filtered by a plan (loans are hidden then). */
  readonly loanPayments: { readonly count: number; readonly openCount: number } | null;
  /** Loan schedules failed to load: plan occurrences are complete, loan payments are missing (intent `retry-loans`). */
  readonly loansError: string | null;
  /** Overdue payments of other months (intent `go-to-month`). */
  readonly overdueElsewhere: readonly { readonly month: string; readonly label: string; readonly count: number }[];

  /** Weekday headers, Monday first. */
  readonly weekdays: readonly string[];
  readonly weeks: readonly (readonly PlanningCalendarDayViewModel[])[];
  /** The selected day with all its events, or null when no day is selected. */
  readonly selectedDay: { readonly date: string; readonly title: string; readonly events: readonly PlanningCalendarEventViewModel[] } | null;
  /** Dragged occurrence: the ghost near the pointer and the target date text (null over the original date or outside). */
  readonly drag: { readonly title: string; readonly x: number; readonly y: number; readonly targetText: string | null } | null;

  /** List view: days with events. */
  readonly dayGroups: readonly PlanningCalendarDayGroupViewModel[];
  /** List view without events: the empty state text (differs with a plan filter). */
  readonly empty: { readonly title: string; readonly description: string } | null;
}

export type PlanningChipPointerPhase = 'down' | 'move' | 'up' | 'cancel';

/**
 * `select-day` — a click on a day; `day-context-menu` — the day's `contextmenu` event (right click, the browser's long
 * press, ContextMenu key / Shift+F10): the owner opens «Добавить трату» / «Добавить доход» for that date (issue #65 §3);
 `grid-keydown` — a key in the month grid (arrows/Home/End move the Tab stop,
 * Escape cancels a drag; raw event, the owner decides); `chip-pointer`/`chip-touch-move`/`chip-context-menu` — the
 * gestures of drag-and-drop move (raw DOM events); `occurrence-actions` — «Действия» of a plan occurrence;
 * `go-to-month` — open a month with overdue payments; `retry` — reload the month; `retry-loans` — reload loan schedules;
 * `retry-totals` — reload the financial plan (sums of the days and the month).
 */
export type PlanningCalendarIntent =
  | { readonly type: 'select-day'; readonly date: string }
  | { readonly type: 'day-context-menu'; readonly date: string; readonly event: MouseEvent }
  | { readonly type: 'grid-keydown'; readonly event: KeyboardEvent }
  | { readonly type: 'chip-pointer'; readonly phase: PlanningChipPointerPhase; readonly eventKey: string; readonly event: PointerEvent }
  | { readonly type: 'chip-touch-move'; readonly event: TouchEvent }
  | { readonly type: 'chip-context-menu'; readonly eventKey: string; readonly event: MouseEvent }
  | { readonly type: 'occurrence-actions'; readonly eventKey: string }
  | { readonly type: 'go-to-month'; readonly month: string }
  | { readonly type: 'retry' }
  | { readonly type: 'retry-loans' }
  | { readonly type: 'retry-totals' };
