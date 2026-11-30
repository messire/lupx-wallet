import { OccurrenceStatus, PlannedOccurrence, Recurrence, RecurrenceFrequency } from '../../data-access/planning/planning-api.models';
import { Loan, LoanScheduleItem } from '../../data-access/debts/debts-api.models';
import { BadgeTone } from '@shared/ui/badge/badge.component';
import { formatDateText, monthGrid } from '@shared/ui/date-input/calendar-date';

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

/** "Разово", "Каждый месяц", "Каждые 2 нед., до 31.12.2026", "Каждый день, 10 раз". */
export function recurrenceLabel(recurrence: Recurrence | null | undefined): string {
  if (!recurrence) {
    return 'Разово';
  }
  const interval = recurrence.interval ?? 1;
  const base = interval === 1 ? SINGLE[recurrence.frequency] : `Каждые ${interval} ${UNIT[recurrence.frequency]}`;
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
  return occurrence.status === 'Expected' || occurrence.status === 'PartiallyExecuted';
}

/** A wallet offered by the plan and execute forms. */
export interface PlanWalletOption {
  id: string;
  name: string;
  currencyId: string;
  accountingStartDate: string;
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
    loan.schedule.forEach((item, index) => {
      if (item.dueDate >= from && item.dueDate <= to) {
        events.push({ kind: 'loan', key: `loan:${loan.id}:${index}`, date: item.dueDate, loan, item });
      }
    });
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
