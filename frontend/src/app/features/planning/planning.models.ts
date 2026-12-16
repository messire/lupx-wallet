import { LoanLinkState, OccurrenceStatus, PlannedOccurrence, Recurrence, RecurrenceFrequency } from '../../data-access/planning/planning-api.models';
import { Loan, LoanScheduleItem } from '../../data-access/debts/debts-api.models';
import { BadgeTone } from '@shared/ui/badge/badge.component';
import { formatDateText, monthGrid, splitIsoDate, toIsoDate } from '@shared/ui/date-input/calendar-date';

/** Screen-state helpers of the Planning feature — labels and derived display state, not API models. */

export const FREQUENCY_OPTIONS: ReadonlyArray<{ value: RecurrenceFrequency; label: string }> = [
  { value: 'Daily', label: 'Ежедневно' },
  { value: 'Weekly', label: 'Еженедельно' },
  { value: 'Monthly', label: 'Ежемесячно' },
  { value: 'Yearly', label: 'Ежегодно' },
];

const SINGLE: Record<RecurrenceFrequency, string> = {
  Daily: 'Каждый день',
  Weekly: 'Каждую неделю',
  Monthly: 'Каждый месяц',
  Yearly: 'Каждый год',
};

const UNIT: Record<RecurrenceFrequency, string> = {
  Daily: 'дн.',
  Weekly: 'нед.',
  Monthly: 'мес.',
  Yearly: 'г.',
};

/** Day of month 31 means «the last day of every month» (ADR-0010 §6): a missing day falls on the month's last day. */
export const LAST_DAY_OF_MONTH = 31;

/** Options of the «Число месяца» select (values are strings, as select values are): 1…30 and «Последний день» (31). */
export const DAY_OF_MONTH_OPTIONS: ReadonlyArray<{ value: string; label: string }> = Array.from({ length: LAST_DAY_OF_MONTH }, (_, i) => ({
  value: String(i + 1),
  label: i + 1 === LAST_DAY_OF_MONTH ? 'Последний день месяца' : `${i + 1}-е`,
}));

function daysInMonth(year: number, month: number): number {
  return new Date(Date.UTC(year, month, 0)).getUTCDate();
}

/** `dayOfMonth` in the given month (1..12), clamped to the month's last day. */
export function dayInMonth(year: number, month: number, dayOfMonth: number): string {
  return toIsoDate(year, month, Math.min(dayOfMonth, daysInMonth(year, month)));
}

/** The first date on or after `fromIsoDate` that falls on `dayOfMonth` (clamped to the month's last day). */
export function nextDateOnDayOfMonth(fromIsoDate: string, dayOfMonth: number): string {
  const { year, month } = splitIsoDate(fromIsoDate);
  const inThisMonth = dayInMonth(year, month, dayOfMonth);
  if (inThisMonth >= fromIsoDate) {
    return inThisMonth;
  }
  return month === 12 ? dayInMonth(year + 1, 1, dayOfMonth) : dayInMonth(year, month + 1, dayOfMonth);
}

/** Whether `isoDate` is the last day of its month. */
export function isLastDayOfMonth(isoDate: string): boolean {
  const { year, month, day } = splitIsoDate(isoDate);
  return day === daysInMonth(year, month);
}

/** "10-го", "в последний день". */
function monthlyDayLabel(dayOfMonth: number): string {
  return dayOfMonth >= LAST_DAY_OF_MONTH ? 'в последний день' : `${dayOfMonth}-го`;
}

/**
 * "Разово", "Каждый месяц, 10-го", "Каждые 2 нед., до 31.12.2026", "Каждый день, 10 раз". For Monthly the day comes
 * from `dayOfMonth`, otherwise from `startDate` when it is given.
 */
export function recurrenceLabel(recurrence: Recurrence | null | undefined, startDate?: string | null): string {
  if (!recurrence) {
    return 'Разово';
  }
  const interval = recurrence.interval ?? 1;
  let base = interval === 1 ? SINGLE[recurrence.frequency] : `Каждые ${interval} ${UNIT[recurrence.frequency]}`;
  if (recurrence.frequency === 'Monthly') {
    const day = recurrence.dayOfMonth ?? (startDate ? splitIsoDate(startDate).day : null);
    if (day) {
      base = `${base}, ${monthlyDayLabel(day)}`;
    }
  }
  if (recurrence.until) {
    return `${base}, до ${formatDateText(recurrence.until)}`;
  }
  if (recurrence.count) {
    return `${base}, ${recurrence.count} раз`;
  }
  return base;
}

/** The status shown to the user: an overdue expected occurrence is «Просрочено», not «Ожидается». */
export type OccurrenceDisplayStatus = OccurrenceStatus | 'Overdue';

export function occurrenceDisplayStatus(occurrence: PlannedOccurrence): OccurrenceDisplayStatus {
  return occurrence.isOverdue ? 'Overdue' : occurrence.status;
}

export const OCCURRENCE_STATUS_LABELS: Record<OccurrenceDisplayStatus, string> = {
  Expected: 'Ожидается',
  PartiallyExecuted: 'Частично',
  Executed: 'Исполнено',
  Skipped: 'Пропущено',
  Overdue: 'Просрочено',
};

export const OCCURRENCE_STATUS_TONES: Record<OccurrenceDisplayStatus, BadgeTone> = {
  Expected: 'accent',
  PartiallyExecuted: 'warning',
  Executed: 'success',
  Skipped: 'neutral',
  Overdue: 'danger',
};

/** Can still be executed: expected, or partially executed with a remainder. */
export function isExecutable(occurrence: PlannedOccurrence): boolean {
  return (occurrence.status === 'Expected' || occurrence.status === 'PartiallyExecuted') && !isPaidByLoan(occurrence);
}

/** R1b: a plan confirmed as a view of a loan schedule is executed only by a loan payment (the server answers 409 otherwise). */
export function isPaidByLoan(occurrence: Pick<PlannedOccurrence, 'loanLinkState'>): boolean {
  return occurrence.loanLinkState === 'Confirmed';
}

/** R1b: labels of the loan link states (ADR-0020 §2). */
export const LOAN_LINK_STATE_LABELS: Record<LoanLinkState, string> = {
  Pending: 'Возможный дубль',
  Confirmed: 'Это платёж кредита',
  Rejected: 'Не дубль',
  Independent: 'Независимые',
};

export const LOAN_LINK_STATES: LoanLinkState[] = ['Pending', 'Confirmed', 'Rejected', 'Independent'];

/** A wallet offered by the plan and execute forms (any currency, ADR-0012). */
export interface PlanWalletOption {
  id: string;
  name: string;
  /** The wallet's display currency. */
  currencyId: string;
  /** The date an account created by the execution gets (К1, К4). */
  accountingStartDate: string;
  /** The wallet's accounts; absent — read as one account of `currencyId` starting at `accountingStartDate`. */
  accounts?: PlanAccountOption[];
}

export interface PlanAccountOption {
  id: string;
  currencyId: string;
  accountingStartDate: string;
  isArchived: boolean;
}

/** The earliest operation date on the wallet in `currencyId`: its account of that currency, else the wallet's date (a new account). */
export function accountingStartIn(wallet: PlanWalletOption, currencyId: string): string {
  return wallet.accounts?.find((account) => account.currencyId === currencyId)?.accountingStartDate ?? wallet.accountingStartDate;
}

/**
 * «Счёта в USD в кошельке нет — он будет создан при исполнении» (К1). К10 «Б» (ADR-0012 М18): an archived account of the
 * currency takes the operation and is returned from the archive — kept here so another answer changes only this.
 */
export function planAccountHint(wallet: PlanWalletOption | undefined, currencyId: string, currencyCode: string): string | null {
  if (!wallet || !wallet.accounts) {
    return null;
  }
  const account = wallet.accounts.find((candidate) => candidate.currencyId === currencyId);
  if (!account) {
    return `Счёта в ${currencyCode} в кошельке нет — он будет создан при исполнении`;
  }
  return account.isArchived ? `Счёт ${currencyCode} этого кошелька в архиве — он будет возвращён из архива, операция запишется на него` : null;
}

// ---------------------------------------------------------------------------------------------------------------
// Calendar (docs/design/v2/03-screen-specifications.md §3.3): plan occurrences and loan schedule items are two
// separate sources shown side by side. A loan payment is never a PlannedTransaction (ADR-0010 §3, §6), so the two
// lists never overlap and nothing is counted twice: period totals use plan occurrences only.
// ---------------------------------------------------------------------------------------------------------------

export type LoanItemStatus = LoanScheduleItem['status'];

export const LOAN_ITEM_STATUS_LABELS: Record<LoanItemStatus, string> = {
  Paid: 'Оплачен',
  Partial: 'Частично',
  Overdue: 'Просрочен',
  Expected: 'Ожидается',
};

export const LOAN_ITEM_STATUS_TONES: Record<LoanItemStatus, BadgeTone> = {
  Paid: 'success',
  Partial: 'warning',
  Overdue: 'danger',
  Expected: 'neutral',
};

/** ADR-0026 §10: an executed loan item (settled at creation without payments) is «Исполнен», otherwise by its status. */
export function loanItemStatusLabel(item: Pick<LoanScheduleItem, 'status' | 'isExecuted'>): string {
  return item.isExecuted ? 'Исполнен' : LOAN_ITEM_STATUS_LABELS[item.status];
}

/** One entry of the calendar: a plan occurrence (on its effectiveDate) or a loan schedule item (on its dueDate). */
export type CalendarEvent =
  | { kind: 'plan'; key: string; date: string; occurrence: PlannedOccurrence }
  | { kind: 'loan'; key: string; date: string; loan: Loan; item: LoanScheduleItem };

/**
 * Events of a period sorted by date: plan occurrences by effectiveDate (a moved occurrence shows on its new date),
 * loan schedule items of not cancelled loans by dueDate within [from, to]. Plans come before loan payments of the
 * same day; the server order is kept otherwise.
 */
export function buildCalendarEvents(
  occurrences: readonly PlannedOccurrence[],
  loans: readonly Loan[],
  from: string,
  to: string,
): CalendarEvent[] {
  const events: CalendarEvent[] = occurrences.map((occurrence) => ({
    kind: 'plan',
    key: `plan:${occurrence.plannedTransactionId}:${occurrence.occurrenceDate}`,
    date: occurrence.effectiveDate,
    occurrence,
  }));
  for (const loan of loans) {
    if (loan.status === 'Cancelled') {
      continue;
    }
    for (const item of loan.schedule) {
      if (item.dueDate >= from && item.dueDate <= to) {
        // The item's stable position (ADR-0026 §4), not its index in the array.
        events.push({ kind: 'loan', key: `loan:${loan.id}:${item.position}`, date: item.dueDate, loan, item });
      }
    }
  }
  return events
    .map((event, index) => ({ event, index }))
    .sort((a, b) => a.event.date.localeCompare(b.event.date) || kindOrder(a.event) - kindOrder(b.event) || a.index - b.index)
    .map(({ event }) => event);
}

function kindOrder(event: CalendarEvent): number {
  return event.kind === 'plan' ? 0 : 1;
}

/** Events grouped by date, in date order (the list view and the selected day). */
export function groupEventsByDate(events: readonly CalendarEvent[]): Array<{ date: string; events: CalendarEvent[] }> {
  const groups: Array<{ date: string; events: CalendarEvent[] }> = [];
  for (const event of events) {
    const last = groups[groups.length - 1];
    if (last && last.date === event.date) {
      last.events.push(event);
    } else {
      groups.push({ date: event.date, events: [event] });
    }
  }
  return groups;
}

export interface CalendarDay {
  date: string;
  day: number;
  inMonth: boolean;
  isToday: boolean;
  events: CalendarEvent[];
}

/**
 * Monday-first weeks of a `yyyy-MM` month with the events of each day. Trailing weeks that lie entirely in the next
 * month are dropped (a month needs 4–6 rows, not always 6).
 */
export function buildMonthWeeks(month: string, today: string, events: readonly CalendarEvent[]): CalendarDay[][] {
  const byDate = new Map<string, CalendarEvent[]>();
  for (const event of events) {
    const list = byDate.get(event.date) ?? [];
    list.push(event);
    byDate.set(event.date, list);
  }
  return monthGrid(`${month}-01`)
    .filter((week) => week.some((date) => date.startsWith(month)))
    .map((week) =>
      week.map((date) => ({
        date,
        day: Number(date.slice(8, 10)),
        inMonth: date.startsWith(month),
        isToday: date === today,
        events: byDate.get(date) ?? [],
      })),
    );
}

/** A loan item still waits for money: expected, partial or overdue (the server status). */
export function isLoanItemOpen(item: LoanScheduleItem): boolean {
  return item.status !== 'Paid';
}
