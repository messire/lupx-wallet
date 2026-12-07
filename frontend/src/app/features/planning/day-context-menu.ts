import { ContextMenuEntry } from '@shared/ui/context-menu/context-menu.models';

/** Items of the calendar day context menu (issue #65 §3) — only these two. */
export type DayContextAction = 'add-expense' | 'add-income';

export const FUTURE_DAY_REASON = 'Нельзя добавить операцию на будущую дату';

/**
 * «Добавить трату» / «Добавить доход» for a day of the month grid (any day: empty, of an adjacent month). The actual
 * operation may not be later than today (the existing rule of Operations): for a later day both items are disabled with
 * the reason — the menu never switches to a plan and never replaces the date. Dates are `yyyy-MM-dd` strings compared as
 * text (the day of the cell, no Date/time zone conversion); `today` is the server's «today» — `todayUtcIsoDate()`, the
 * same day the operation form defaults to and the server validates against (review #65 R1).
 */
export function dayContextMenuEntries(date: string, today: string): readonly ContextMenuEntry[] {
  const reason = date > today ? FUTURE_DAY_REASON : null;
  return [
    { id: 'add-expense', label: 'Добавить трату', disabled: reason !== null, disabledReason: reason },
    { id: 'add-income', label: 'Добавить доход', disabled: reason !== null, disabledReason: reason },
  ];
}

/** The regular form of an actual operation on /operations, with the date of the day (`?date=`). */
export function dayContextRoute(action: DayContextAction, date: string): { path: string; queryParams: Record<string, string> } {
  return { path: '/operations', queryParams: { create: 'operation', kind: action === 'add-income' ? 'Income' : 'Expense', date } };
}
