import {
  FIXTURE_PLAN_RENT_EUR,
  FIXTURE_PLAN_SALARY,
  FIXTURE_USD,
  decemberFinancialPlan,
  scheduleTotals,
} from '../../data-access/reporting/financial-plan.testing';
import { calendarDayAmounts, calendarPeriodTotals } from './calendar-read-model';

describe('calendar sums from the financial plan read model (ADR-0017 §11)', () => {
  it('takes each day cell from scheduled.days[] (remaining, calculation currency), loans included', () => {
    const days = calendarDayAmounts(decemberFinancialPlan(), null);

    expect([...days.keys()]).toEqual(['2026-12-02', '2026-12-17', '2026-12-27', '2026-12-31']);
    expect(days.get('2026-12-17')).toEqual({ income: null, expense: { amount: '300', currencyId: FIXTURE_USD }, incomplete: false });
    expect(days.get('2026-12-31')?.income?.amount).toBe('4000');
    expect(days.get('2026-12-31')?.expense).toBeNull();
  });

  it('shows the server value of a day even when it is not the sum of its items (no client arithmetic)', () => {
    const plan = decemberFinancialPlan();
    plan.scheduled.days[1] = { ...plan.scheduled.days[1], totals: scheduleTotals({ remainingExpense: '123.45' }), excludedItemCount: 1 };

    expect(calendarDayAmounts(plan, null).get('2026-12-17')).toEqual({
      income: null,
      expense: { amount: '123.45', currencyId: FIXTURE_USD },
      incomplete: true,
    });
  });

  it('with the plan filter a cell is the only item of that plan on the date; loans and other plans are left out', () => {
    const days = calendarDayAmounts(decemberFinancialPlan(), FIXTURE_PLAN_RENT_EUR);

    expect([...days.keys()]).toEqual(['2026-12-27']);
    expect(days.get('2026-12-27')?.expense?.amount).toBe('715');
  });

  it('marks a filtered cell without a rate as incomplete instead of guessing an amount', () => {
    const plan = decemberFinancialPlan();
    const rent = plan.scheduled.items.find((item) => item.plannedTransactionId === FIXTURE_PLAN_RENT_EUR)!;
    rent.remaining = { ...rent.remaining, convertedAmount: null };

    expect(calendarDayAmounts(plan, FIXTURE_PLAN_RENT_EUR).get('2026-12-27')).toEqual({ income: null, expense: null, incomplete: true });
  });

  it('takes the month totals from totals.schedule, not from the days', () => {
    const plan = decemberFinancialPlan();
    plan.totals.schedule = { ...plan.totals.schedule, remainingExpense: { amount: '9999', currencyId: FIXTURE_USD } };

    expect(calendarPeriodTotals(plan, null)).toEqual({
      income: { amount: '4000', currencyId: FIXTURE_USD },
      expense: { amount: '9999', currencyId: FIXTURE_USD },
      incomplete: false,
      subset: false,
    });
  });

  it('with the plan filter the totals are the byPlan row and marked as a subset', () => {
    const totals = calendarPeriodTotals(decemberFinancialPlan(), FIXTURE_PLAN_SALARY);

    expect(totals?.subset).toBe(true);
    expect(totals?.income.amount).toBe('4000');
    expect(totals?.expense.amount).toBe('0');
  });

  it('a filtered plan without a byPlan row has zero totals; incomplete coverage is reported', () => {
    const plan = decemberFinancialPlan();
    expect(calendarPeriodTotals(plan, 'unknown')).toEqual({
      income: { amount: '0', currencyId: FIXTURE_USD },
      expense: { amount: '0', currencyId: FIXTURE_USD },
      incomplete: false,
      subset: true,
    });

    plan.totals.coverage = [{ metric: 'Schedule', status: 'Partial', reasons: ['MissingRate'] }];
    expect(calendarPeriodTotals(plan, null)?.incomplete).toBe(true);
    expect(calendarPeriodTotals(null, null)).toBeNull();
    expect(calendarDayAmounts(null, null).size).toBe(0);
  });
});
