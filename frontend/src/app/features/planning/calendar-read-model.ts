import { FinancialPlan, FinancialPlanScheduleTotals } from '../../data-access/reporting/financial-plan.models';
import { Money, isZeroAmount } from '@shared/money/money';

/**
 * Money of the «Календарь» from the financial plan read model (ADR-0017 §11, ADR-0011 п. 9): the client never adds
 * amounts up — a day cell is a `scheduled.days[]` aggregate, the period total is `totals.schedule`; with the «один
 * план» filter a cell is the only item of that plan on the date (a plan has at most one occurrence per date) and the
 * total is its `scheduled.byPlan[]` row. Amounts are in the calculation currency, «ожидается» = `remaining*`.
 */

/** Expected (remaining) income and expense of a day or a period; null — nothing of that direction. */
export interface CalendarAmounts {
  readonly income: Money | null;
  readonly expense: Money | null;
  /** Some items have no rate to the calculation currency: the amounts are incomplete (see `exclusions`). */
  readonly incomplete: boolean;
}

export interface CalendarPeriodTotals {
  readonly income: Money;
  readonly expense: Money;
  readonly incomplete: boolean;
  /** The totals cover one plan only (the plan filter), not the whole schedule. */
  readonly subset: boolean;
}

function zero(currencyId: string): Money {
  return { amount: '0', currencyId };
}

function nonZeroMoney(value: Money): Money | null {
  return isZeroAmount(value.amount) ? null : value;
}

function remaining(totals: FinancialPlanScheduleTotals, incomplete: boolean): CalendarAmounts {
  return { income: nonZeroMoney(totals.remainingIncome), expense: nonZeroMoney(totals.remainingExpense), incomplete };
}

/** Expected amounts per date (`yyyy-MM-dd`); a date without anything expected is absent. */
export function calendarDayAmounts(plan: FinancialPlan | null, planId: string | null): ReadonlyMap<string, CalendarAmounts> {
  const result = new Map<string, CalendarAmounts>();
  if (!plan) {
    return result;
  }
  if (!planId) {
    for (const day of plan.scheduled.days) {
      const amounts = remaining(day.totals, day.excludedItemCount > 0);
      if (amounts.income || amounts.expense || amounts.incomplete) {
        result.set(day.date, amounts);
      }
    }
    return result;
  }
  for (const item of plan.scheduled.items) {
    if (item.sourceType !== 'PlannedOccurrence' || item.plannedTransactionId !== planId || !item.effectiveDate) {
      continue;
    }
    const converted = item.remaining.convertedAmount;
    const value = converted ? nonZeroMoney(converted) : null;
    if (!value && converted) {
      continue;
    }
    result.set(item.effectiveDate, {
      income: item.direction === 'Income' ? value : null,
      expense: item.direction === 'Expense' ? value : null,
      incomplete: converted === null,
    });
  }
  return result;
}

/** Expected totals of the period: the whole schedule, or the `byPlan` row of the filtered plan (zero when it has none). */
export function calendarPeriodTotals(plan: FinancialPlan | null, planId: string | null): CalendarPeriodTotals | null {
  if (!plan) {
    return null;
  }
  const currencyId = plan.currencyId;
  if (!planId) {
    const schedule = plan.totals.schedule;
    const coverage = plan.totals.coverage.find((entry) => entry.metric === 'Schedule');
    return {
      income: schedule.remainingIncome,
      expense: schedule.remainingExpense,
      incomplete: !!coverage && coverage.status !== 'Complete',
      subset: false,
    };
  }
  const row = plan.scheduled.byPlan.find((entry) => entry.plannedTransactionId === planId);
  return {
    income: row ? row.totals.remainingIncome : zero(currencyId),
    expense: row ? row.totals.remainingExpense : zero(currencyId),
    incomplete: !!row && row.excludedItemCount > 0,
    subset: true,
  };
}
