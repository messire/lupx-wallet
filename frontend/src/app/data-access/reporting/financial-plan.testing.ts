// Test fixtures of GET /reporting/financial-plan built strictly from the contract (docs/api/openapi.yaml, FinancialPlan)
// and the December oracle of ADR-0017 §12 п. 1: asOf 2026-12-06, calculation currency USD, scope IncludedInTotal.
// Plans: income 4000 USD on 31.12; expense 650 EUR (715 USD at 1.10) on 27.12; expense 800 USDT (800 USD at 1.00)
// on 02.12, not executed (overdue → carried to asOf); loan payment 300 USD on 17.12.
// activeIncome 4000, activeExpense 1815, netPlannedFlow +2185. Only for specs — never imported by the app.

import { Money } from '../../shared/money/money';
import {
  FinancialPlan,
  FinancialPlanAmount,
  FinancialPlanForecastDay,
  FinancialPlanScheduleItem,
  FinancialPlanScheduleTotals,
  FinancialPlanTotals,
} from './financial-plan.models';

export const FIXTURE_USD = '00000000-0000-0000-0000-0000000000d1';
export const FIXTURE_EUR = '00000000-0000-0000-0000-0000000000e1';
export const FIXTURE_USDT = '00000000-0000-0000-0000-0000000000a1';
export const FIXTURE_WALLET = '00000000-0000-0000-0000-00000000c001';
export const FIXTURE_LOAN = '00000000-0000-0000-0000-00000000f001';
export const FIXTURE_PLAN_SALARY = '00000000-0000-0000-0000-00000000b001';
export const FIXTURE_PLAN_RENT_EUR = '00000000-0000-0000-0000-00000000b002';
export const FIXTURE_PLAN_USDT = '00000000-0000-0000-0000-00000000b003';
export const FIXTURE_TYPE_SALARY = '00000000-0000-0000-0000-00000000a001';
export const FIXTURE_TYPE_RENT = '00000000-0000-0000-0000-00000000a002';

const usd = (amount: string): Money => ({ amount, currencyId: FIXTURE_USD });

function valued(amount: string, currencyId: string, converted: string | null, valuationDate = '2026-12-06'): FinancialPlanAmount {
  if (currencyId === FIXTURE_USD) {
    return { amount: { amount, currencyId }, convertedAmount: usd(amount), valuationDate: null, rateBasis: 'Identity' };
  }
  return {
    amount: { amount, currencyId },
    convertedAmount: converted === null ? null : usd(converted),
    valuationDate: converted === null ? null : valuationDate,
    rateBasis: 'Latest',
  };
}

/** Schedule totals with every field zero, then the given overrides. */
export function scheduleTotals(overrides: Partial<Record<keyof FinancialPlanScheduleTotals, string>> = {}): FinancialPlanScheduleTotals {
  const keys: (keyof FinancialPlanScheduleTotals)[] = [
    'assignedIncome',
    'assignedExpense',
    'cancelledIncome',
    'cancelledExpense',
    'loanOverLimit',
    'activeIncome',
    'activeExpense',
    'netPlannedFlow',
    'executedIncome',
    'executedExpense',
    'overpaidIncome',
    'overpaidExpense',
    'remainingIncome',
    'remainingExpense',
    'overdueIncome',
    'overdueExpense',
  ];
  return Object.fromEntries(keys.map((key) => [key, usd(overrides[key] ?? '0')])) as unknown as FinancialPlanScheduleTotals;
}

function item(
  partial: Pick<FinancialPlanScheduleItem, 'sourceType' | 'direction' | 'effectiveDate' | 'status' | 'isOverdue'> & {
    amount: FinancialPlanAmount;
    plannedTransactionId?: string;
    loanId?: string;
    loanName?: string;
    position?: number;
    operationTypeId?: string;
    walletId?: string | null;
    projectionDate: string;
  },
): FinancialPlanScheduleItem {
  const zero: FinancialPlanAmount = { ...partial.amount, amount: { ...partial.amount.amount, amount: '0' }, convertedAmount: usd('0') };
  return {
    sourceType: partial.sourceType,
    direction: partial.direction,
    plannedTransactionId: partial.plannedTransactionId ?? null,
    occurrenceDate: partial.plannedTransactionId ? partial.effectiveDate : null,
    loanId: partial.loanId ?? null,
    loanName: partial.loanName ?? null,
    position: partial.position ?? null,
    operationTypeId: partial.operationTypeId ?? null,
    walletId: partial.walletId ?? null,
    scopeMembership: 'InScope',
    originalDate: partial.effectiveDate,
    effectiveDate: partial.effectiveDate,
    projectionDate: partial.projectionDate,
    status: partial.status,
    originalStatus: partial.sourceType === 'LoanScheduleItem' ? 'Expected' : null,
    isOverdue: partial.isOverdue,
    planFinished: false,
    isMoved: false,
    isAmountChanged: false,
    originalAmount: partial.amount,
    assigned: partial.amount,
    executed: zero,
    remaining: partial.amount,
    cancelled: zero,
    overpaid: zero,
    overLimit: zero,
    executions: [],
  };
}

function day(date: string, inflow: string, outflow: string, cashClose: string): FinancialPlanForecastDay {
  const negative = cashClose.startsWith('-');
  return {
    date,
    inflow: usd(inflow),
    outflow: usd(outflow),
    budgetOutflow: usd('0'),
    plannedReserve: usd('0'),
    cashClose: usd(cashClose),
    reservedClose: usd('0'),
    freeClose: usd(cashClose),
    isCashNegative: negative,
    isFreeNegative: negative,
  };
}

function decemberTotals(): FinancialPlanTotals {
  return {
    schedule: scheduleTotals({
      assignedIncome: '4000',
      assignedExpense: '1815',
      activeIncome: '4000',
      activeExpense: '1815',
      netPlannedFlow: '2185',
      remainingIncome: '4000',
      remainingExpense: '1815',
      overdueExpense: '800',
    }),
    actual: { income: usd('0'), expense: usd('0'), incomeHistorical: usd('0'), expenseHistorical: usd('0') },
    forecast: {
      income: usd('4000'),
      expense: usd('1815'),
      budgetExpense: usd('0'),
      expectedIncome: usd('4000'),
      expectedExpense: usd('1815'),
      carriedOverdueIncome: usd('0'),
      carriedOverdueExpense: usd('800'),
      plannedReserve: usd('0'),
      plannedReserveShortfall: usd('0'),
    },
    balances: {
      startBasis: 'HistoricalClose',
      endBasis: 'ProjectedClose',
      cashStart: usd('1200'),
      cashEnd: usd('3385'),
      reservedStart: null,
      reservedEnd: usd('0'),
      freeStart: null,
      freeEnd: usd('3385'),
      otherCashChanges: usd('0'),
      minCash: { amount: usd('-615'), date: '2026-12-27' },
      minFree: { amount: usd('-615'), date: '2026-12-27' },
      firstNegativeCashDate: '2026-12-27',
      firstNegativeFreeDate: '2026-12-27',
    },
    coverage: (['Schedule', 'Actual', 'ActualHistorical', 'Forecast', 'CashBalance', 'ReservedBalance', 'FreeBalance', 'Reconciliation', 'Budgets'] as const).map(
      (metric) => ({ metric, status: 'Complete' as const, reasons: [] }),
    ),
  };
}

/** A fresh copy of the December example (ADR-0017 §12 п. 1); tests may mutate it freely. */
export function decemberFinancialPlan(): FinancialPlan {
  const items: FinancialPlanScheduleItem[] = [
    item({
      sourceType: 'PlannedOccurrence',
      direction: 'Expense',
      plannedTransactionId: FIXTURE_PLAN_USDT,
      operationTypeId: FIXTURE_TYPE_RENT,
      walletId: FIXTURE_WALLET,
      effectiveDate: '2026-12-02',
      projectionDate: '2026-12-06',
      status: 'Overdue',
      isOverdue: true,
      amount: valued('800', FIXTURE_USDT, '800'),
    }),
    item({
      sourceType: 'LoanScheduleItem',
      direction: 'Expense',
      loanId: FIXTURE_LOAN,
      loanName: 'Кредит',
      position: 1,
      effectiveDate: '2026-12-17',
      projectionDate: '2026-12-17',
      status: 'Expected',
      isOverdue: false,
      amount: valued('300', FIXTURE_USD, '300'),
    }),
    item({
      sourceType: 'PlannedOccurrence',
      direction: 'Expense',
      plannedTransactionId: FIXTURE_PLAN_RENT_EUR,
      operationTypeId: FIXTURE_TYPE_RENT,
      walletId: FIXTURE_WALLET,
      effectiveDate: '2026-12-27',
      projectionDate: '2026-12-27',
      status: 'Expected',
      isOverdue: false,
      amount: valued('650', FIXTURE_EUR, '715'),
    }),
    item({
      sourceType: 'PlannedOccurrence',
      direction: 'Income',
      plannedTransactionId: FIXTURE_PLAN_SALARY,
      operationTypeId: FIXTURE_TYPE_SALARY,
      walletId: FIXTURE_WALLET,
      effectiveDate: '2026-12-31',
      projectionDate: '2026-12-31',
      status: 'Expected',
      isOverdue: false,
      amount: valued('4000', FIXTURE_USD, '4000'),
    }),
  ];
  const expenseDay = (amount: string, overdue = '0') =>
    scheduleTotals({ assignedExpense: amount, activeExpense: amount, netPlannedFlow: `-${amount}`, remainingExpense: amount, overdueExpense: overdue });
  const totals = decemberTotals();
  return {
    asOf: '2026-12-06',
    from: '2026-12-01',
    to: '2026-12-31',
    timeframe: 'Current',
    currencyId: FIXTURE_USD,
    scope: { kind: 'IncludedInTotal', walletIds: [FIXTURE_WALLET], outsideWalletIds: [], usesCurrentInclusionFlags: false },
    position: { date: '2026-12-06', cash: usd('1200'), reserved: usd('0'), free: usd('1200') },
    totals,
    months: [
      {
        month: '2026-12',
        from: '2026-12-01',
        to: '2026-12-31',
        timeframe: 'Current',
        totals: decemberTotals(),
        rows: [
          {
            groupKind: 'OperationType',
            direction: 'Income',
            operationTypeId: FIXTURE_TYPE_SALARY,
            loanId: null,
            expenseCategoryId: null,
            assigned: usd('4000'),
            executed: usd('0'),
            remaining: usd('4000'),
            actual: usd('0'),
            forecast: usd('4000'),
          },
          {
            groupKind: 'OperationType',
            direction: 'Expense',
            operationTypeId: FIXTURE_TYPE_RENT,
            loanId: null,
            expenseCategoryId: null,
            assigned: usd('1515'),
            executed: usd('0'),
            remaining: usd('1515'),
            actual: usd('0'),
            forecast: usd('1515'),
          },
          {
            groupKind: 'Loan',
            direction: 'Expense',
            operationTypeId: null,
            loanId: FIXTURE_LOAN,
            expenseCategoryId: null,
            assigned: usd('300'),
            executed: usd('0'),
            remaining: usd('300'),
            actual: usd('0'),
            forecast: usd('300'),
          },
        ],
      },
    ],
    scheduled: {
      items,
      days: [
        { date: '2026-12-02', totals: expenseDay('800', '800'), itemCount: 1, excludedItemCount: 0 },
        { date: '2026-12-17', totals: expenseDay('300'), itemCount: 1, excludedItemCount: 0 },
        { date: '2026-12-27', totals: expenseDay('715'), itemCount: 1, excludedItemCount: 0 },
        {
          date: '2026-12-31',
          totals: scheduleTotals({ assignedIncome: '4000', activeIncome: '4000', netPlannedFlow: '4000', remainingIncome: '4000' }),
          itemCount: 1,
          excludedItemCount: 0,
        },
      ],
      byPlan: [
        { plannedTransactionId: FIXTURE_PLAN_USDT, totals: expenseDay('800', '800'), excludedItemCount: 0 },
        { plannedTransactionId: FIXTURE_PLAN_RENT_EUR, totals: expenseDay('715'), excludedItemCount: 0 },
        {
          plannedTransactionId: FIXTURE_PLAN_SALARY,
          totals: scheduleTotals({ assignedIncome: '4000', activeIncome: '4000', netPlannedFlow: '4000', remainingIncome: '4000' }),
          excludedItemCount: 0,
        },
      ],
      outsideScope: scheduleTotals(),
      unassigned: scheduleTotals(),
      undatedLoanObligations: [],
    },
    actual: { items: [] },
    forecast: {
      startDate: '2026-12-06',
      movements: items.map((scheduleItem) => ({
        sourceType: scheduleItem.sourceType as 'PlannedOccurrence' | 'LoanScheduleItem',
        direction: scheduleItem.direction,
        plannedTransactionId: scheduleItem.plannedTransactionId,
        occurrenceDate: scheduleItem.occurrenceDate,
        loanId: scheduleItem.loanId,
        position: scheduleItem.position,
        operationTypeId: scheduleItem.operationTypeId,
        walletId: scheduleItem.walletId,
        scopeMembership: scheduleItem.walletId ? ('InScope' as const) : ('Unassigned' as const),
        originalDate: scheduleItem.originalDate!,
        effectiveDate: scheduleItem.effectiveDate!,
        projectionDate: scheduleItem.projectionDate!,
        isOverdue: scheduleItem.isOverdue,
        amount: scheduleItem.remaining,
        reserveRelease: { status: 'NotLinked' as const, releases: [] },
      })),
      days: [
        day('2026-12-06', '0', '800', '400'),
        day('2026-12-17', '0', '300', '100'),
        day('2026-12-27', '0', '715', '-615'),
        day('2026-12-31', '4000', '0', '3385'),
      ],
    },
    reserves: { available: true, funds: [], plannedReserves: [], uncertainReleases: [], reserveNotReleasedAssumption: false },
    budgets: { months: [{ month: '2026-12', budgets: [] }] },
    reconciliation: {
      from: '2026-12-01',
      to: '2026-12-06',
      opening: usd('1200'),
      closing: usd('1200'),
      income: usd('0'),
      expense: usd('0'),
      lines: [],
    },
    exclusions: [],
    latestRatesAsOfDate: '2026-12-06',
    rateSource: 'Frankfurter',
    rates: [
      { fromCurrencyId: FIXTURE_EUR, toCurrencyId: FIXTURE_USD, rate: '1.10', rateDate: '2026-12-06', basis: 'Latest', source: 'Frankfurter' },
      { fromCurrencyId: FIXTURE_USDT, toCurrencyId: FIXTURE_USD, rate: '1', rateDate: '2026-12-06', basis: 'Latest', source: 'Frankfurter' },
    ],
    assumptions: [],
  };
}
