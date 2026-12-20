import { PlannedOccurrence } from '../../data-access/planning/planning-api.models';
import { Loan, LoanScheduleItem } from '../../data-access/debts/debts-api.models';
import {
  buildCalendarEvents,
  buildMonthWeeks,
  groupEventsByDate,
  isExecutable,
  isLoanItemOpen,
  loanItemStatusLabel,
  occurrenceDisplayStatus,
  nextDateOnDayOfMonth,
  recurrenceLabel,
} from './planning.models';

function occurrence(overrides: Partial<PlannedOccurrence>): PlannedOccurrence {
  return {
    plannedTransactionId: 'p-1',
    occurrenceDate: '2026-11-01',
    effectiveDate: '2026-11-01',
    operationTypeId: 't-1',
    direction: 'Expense',
    plannedAmount: { amount: '100', currencyId: 'c-1' },
    executedAmount: { amount: '0', currencyId: 'c-1' },
    expectedAmount: { amount: '100', currencyId: 'c-1' },
    status: 'Expected',
    isOverdue: false,
    isMoved: false,
    isAmountChanged: false,
    executions: [],
    ...overrides,
  };
}

describe('planning.models', () => {
  it('describes a recurrence rule in Russian', () => {
    expect(recurrenceLabel(null)).toBe('Разово');
    expect(recurrenceLabel({ frequency: 'Monthly', interval: 1 })).toBe('Каждый месяц');
    expect(recurrenceLabel({ frequency: 'Weekly', interval: 2, until: '2026-12-31' })).toBe('Каждые 2 нед., до 31.12.2026');
    expect(recurrenceLabel({ frequency: 'Daily', count: 10 })).toBe('Каждый день, 10 раз');
  });

  it('names the day of a monthly plan', () => {
    expect(recurrenceLabel({ frequency: 'Monthly', interval: 1, dayOfMonth: 10 })).toBe('Каждый месяц, 10-го');
    expect(recurrenceLabel({ frequency: 'Monthly', interval: 2, dayOfMonth: 31, count: 6 })).toBe('Каждые 2 мес., в последний день, 6 раз');
    expect(recurrenceLabel({ frequency: 'Monthly', interval: 1 }, '2026-11-20')).toBe('Каждый месяц, 20-го');
    expect(recurrenceLabel({ frequency: 'Weekly', interval: 1 }, '2026-11-20')).toBe('Каждую неделю');
  });

  it('finds the next date on a day of month, clamped to the month end', () => {
    expect(nextDateOnDayOfMonth('2026-11-12', 10)).toBe('2026-12-10');
    expect(nextDateOnDayOfMonth('2026-11-10', 10)).toBe('2026-11-10');
    expect(nextDateOnDayOfMonth('2026-11-12', 31)).toBe('2026-11-30');
    expect(nextDateOnDayOfMonth('2026-12-31', 30)).toBe('2027-01-30');
    expect(nextDateOnDayOfMonth('2027-01-31', 30)).toBe('2027-02-28');
  });

  it('shows an overdue expected occurrence as «Просрочено»', () => {
    expect(occurrenceDisplayStatus(occurrence({ isOverdue: true }))).toBe('Overdue');
    expect(occurrenceDisplayStatus(occurrence({ status: 'Skipped' }))).toBe('Skipped');
  });

  it('allows executing only expected or partially executed occurrences', () => {
    expect(isExecutable(occurrence({ status: 'Expected' }))).toBe(true);
    expect(isExecutable(occurrence({ status: 'PartiallyExecuted' }))).toBe(true);
    expect(isExecutable(occurrence({ status: 'Executed' }))).toBe(false);
    expect(isExecutable(occurrence({ status: 'Skipped' }))).toBe(false);
  });

  it('a plan confirmed as a loan payment is executed only by the loan payment (R1b)', () => {
    expect(isExecutable(occurrence({ status: 'Expected', loanLinkState: 'Confirmed' }))).toBe(false);
    expect(isExecutable(occurrence({ status: 'Expected', loanLinkState: 'Pending' }))).toBe(true);
    expect(isExecutable(occurrence({ status: 'Expected', loanLinkState: 'Rejected' }))).toBe(true);
  });
});

const money = (amount: string) => ({ amount, currencyId: 'c-1' });

function item(dueDate: string, status: LoanScheduleItem['status'] = 'Expected', position = 0): LoanScheduleItem {
  return {
    position,
    dueDate,
    amount: money('500'),
    paidAmount: money('0'),
    outstandingAmount: money('500'),
    status,
    canChangeAmount: status !== 'Paid',
    changeAmountUnavailableReason: status === 'Paid' ? 'ItemPaid' : null,
    isExecuted: false,
  };
}

function loan(overrides: Partial<Loan>): Loan {
  return {
    id: 'l-1',
    creditorName: 'Банк',
    name: 'Ипотека',
    currencyId: 'c-1',
    amountToRepay: money('1500'),
    paidAmount: money('0'),
    remainingAmount: money('1500'),
    scheduledAmount: money('1500'),
    startDate: '2026-10-01',
    status: 'Active',
    nextPayment: null,
    schedule: [item('2026-10-15', 'Overdue', 0), item('2026-11-15', 'Expected', 1), item('2026-12-15', 'Expected', 2)],
    payments: [],
    cancelledAt: null,
    createdAt: '2026-10-01T00:00:00Z',
    updatedAt: '2026-10-01T00:00:00Z',
    scheduleRevision: 'rev-1',
    isLegacy: false,
    legacyKind: null,
    executedAmount: money('0'),
    ...overrides,
  };
}

describe('planning.models — calendar (A12)', () => {
  it('keys a loan event by the item position, not its array index — equal dates stay distinct and stable (#121)', () => {
    const schedule = [item('2026-11-15', 'Expected', 4), item('2026-11-15', 'Expected', 7)];
    const events = buildCalendarEvents([], [loan({ schedule })], '2026-11-01', '2026-11-30');
    expect(events.map((event) => event.key)).toEqual(['loan:l-1:4', 'loan:l-1:7']);
    // Another read of the same loan (another array, a filtered window) gives the same keys.
    const again = buildCalendarEvents([], [loan({ schedule: [item('2026-10-01', 'Paid', 3), ...schedule] })], '2026-11-01', '2026-11-30');
    expect(again.map((event) => event.key)).toEqual(['loan:l-1:4', 'loan:l-1:7']);
  });

  it('puts a moved occurrence on its effective date and keeps loan items as a separate kind', () => {
    const events = buildCalendarEvents(
      [
        occurrence({ occurrenceDate: '2026-11-01', effectiveDate: '2026-11-20', isMoved: true }),
        occurrence({ plannedTransactionId: 'p-2', occurrenceDate: '2026-11-15', effectiveDate: '2026-11-15', status: 'Skipped' }),
        occurrence({ plannedTransactionId: 'p-3', occurrenceDate: '2026-11-03', effectiveDate: '2026-11-03', isOverdue: true }),
      ],
      [loan({})],
      '2026-11-01',
      '2026-11-30',
    );
    expect(events.map((event) => `${event.kind}:${event.date}`)).toEqual([
      'plan:2026-11-03',
      'plan:2026-11-15',
      'loan:2026-11-15',
      'plan:2026-11-20',
    ]);
  });

  it('shows each loan schedule item once and only inside the period; cancelled loans are left out', () => {
    const events = buildCalendarEvents([], [loan({}), loan({ id: 'l-2', status: 'Cancelled' })], '2026-11-01', '2026-11-30');
    expect(events).toHaveLength(1);
    expect(events[0]).toMatchObject({ kind: 'loan', date: '2026-11-15', key: 'loan:l-1:1' });
  });

  it('builds Monday-first weeks without trailing weeks of the next month', () => {
    const weeks = buildMonthWeeks('2027-02', '2027-02-10', []);
    expect(weeks).toHaveLength(4);
    expect(weeks[0][0].date).toBe('2027-02-01');
    expect(weeks[1][2]).toMatchObject({ date: '2027-02-10', isToday: true, inMonth: true });

    const november = buildMonthWeeks('2026-11', '2026-11-30', buildCalendarEvents([], [loan({})], '2026-11-01', '2026-11-30'));
    expect(november).toHaveLength(6);
    expect(november[0][0]).toMatchObject({ date: '2026-10-26', inMonth: false });
    const day15 = november.flat().find((day) => day.date === '2026-11-15');
    expect(day15?.events).toHaveLength(1);
  });

  it('groups events by date in order', () => {
    const events = buildCalendarEvents(
      [occurrence({ effectiveDate: '2026-11-15' }), occurrence({ plannedTransactionId: 'p-2', effectiveDate: '2026-11-02' })],
      [loan({})],
      '2026-11-01',
      '2026-11-30',
    );
    expect(groupEventsByDate(events).map((group) => [group.date, group.events.length])).toEqual([
      ['2026-11-02', 1],
      ['2026-11-15', 2],
    ]);
  });

  it('treats only a paid loan item as closed', () => {
    expect(isLoanItemOpen(item('2026-11-15', 'Paid'))).toBe(false);
    expect(isLoanItemOpen(item('2026-11-15', 'Partial'))).toBe(true);
    expect(isLoanItemOpen(item('2026-11-15', 'Overdue'))).toBe(true);
  });
});

describe('planning.models — executed loan items (ADR-0026 §10)', () => {
  it('an executed item is «Исполнен», closed, and still a calendar event', () => {
    const executed = { ...item('2026-10-15', 'Paid', 0), isExecuted: true, canChangeAmount: false, changeAmountUnavailableReason: 'ItemExecuted' as const };
    expect(loanItemStatusLabel(executed)).toBe('Исполнен');
    expect(loanItemStatusLabel(item('2026-10-15', 'Paid', 0))).toBe('Оплачен');
    expect(isLoanItemOpen(executed)).toBe(false);
    const events = buildCalendarEvents([], [loan({ schedule: [executed] })], '2026-10-01', '2026-10-31');
    expect(events.map((event) => event.key)).toEqual(['loan:l-1:0']);
  });
});
