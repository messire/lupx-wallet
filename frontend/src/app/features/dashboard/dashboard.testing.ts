// Test fixtures for the dashboard specs (shaped like the API, values chosen per case — not demo data in runtime).

import { DailyFinance } from '../../data-access/reporting/daily-finance.models';
import { SpendingPlanSummary } from '../../data-access/spending-plans/spending-plans-api.models';
import { BudgetExecution } from '../../data-access/budgeting/budgeting-api.models';
import { Operation } from '../../data-access/operations/operations-api.models';
import { FinancialPlan, FinancialPlanBalances } from '../../data-access/reporting/financial-plan.models';
import { decemberFinancialPlan } from '../../data-access/reporting/financial-plan.testing';
import { CashFlowForecast, DebtsSummaryReport, FreeFunds, UpcomingPayments } from '../../data-access/reporting/reporting-api.models';

export const usd = (amount: string) => ({ amount, currencyId: 'c-usd', currencyCode: 'USD' });

export function freeFundsFixture(overrides: Partial<FreeFunds> = {}): FreeFunds {
  return {
    actualAmount: usd('8450.00'),
    reservedAmount: usd('5200.00'),
    freeAmount: usd('3250.00'),
    deficitAmount: usd('0.00'),
    ratesAsOfDate: '2026-11-30',
    rateSource: 'Frankfurter',
    rates: [],
    excludedWallets: [],
    excludedAccounts: [],
    wallets: [
      {
        walletId: 'w-1',
        displayCurrencyId: 'c-usd',
        includeInTotal: true,
        isPrimary: true,
        balance: usd('6000.00'),
        reserved: usd('3200.00'),
        free: usd('2800.00'),
        deficit: usd('0.00'),
        accounts: [
          { accountId: 'w-1', currencyId: 'c-usd', isArchived: false, balance: usd('6000.00'), reserved: usd('3200.00'), free: usd('2800.00'), deficit: usd('0.00') },
        ],
        excludedAccountIds: [],
      },
    ],
    ...overrides,
  };
}

export function upcomingFixture(overrides: Partial<UpcomingPayments> = {}): UpcomingPayments {
  return {
    from: '2026-11-30',
    to: '2026-12-30',
    totalAmount: usd('750.00'),
    overdueAmount: usd('0'),
    ratesAsOfDate: '2026-11-30',
    rateSource: 'Frankfurter',
    rates: [],
    missingRates: [],
    items: [
      { kind: 'PlannedExpense', date: '2026-12-01', isOverdue: false, amount: usd('750.00'), convertedAmount: usd('750.00'), operationTypeId: 'ot-rent' },
    ],
    ...overrides,
  };
}

export function debtsFixture(overrides: Partial<DebtsSummaryReport> = {}): DebtsSummaryReport {
  return {
    totalLoanRemainingAmount: usd('3000.00'),
    loanCount: 1,
    loans: [],
    ratesAsOfDate: '2026-11-30',
    rateSource: 'Frankfurter',
    rates: [],
    missingRates: [],
    ...overrides,
  };
}

export function forecastFixture(overrides: Partial<CashFlowForecast> = {}): CashFlowForecast {
  return {
    from: '2026-11-30',
    to: '2026-12-30',
    horizonMonths: 1,
    startBalance: usd('1000.00'),
    endBalance: usd('-200.00'),
    minBalance: usd('-200.00'),
    minBalanceDate: '2026-12-10',
    firstNegativeDate: '2026-12-10',
    negativePeriods: [{ from: '2026-12-10', to: '2026-12-30' }],
    days: [
      { date: '2026-11-30', netChange: usd('0'), expectedBalance: usd('1000.00'), isNegative: false, movements: [] },
      { date: '2026-12-10', netChange: usd('-1200.00'), expectedBalance: usd('-200.00'), isNegative: true, movements: [] },
    ],
    ratesAsOfDate: '2026-11-30',
    rateSource: 'Frankfurter',
    rates: [],
    assumptions: [],
    excludedWallets: [],
    missingRates: [],
    ...overrides,
  };
}

/** D05 source: the December oracle of GET /reporting/financial-plan (ADR-0017 §12) with optional balance overrides. */
export function financialPlanFixture(balances: Partial<FinancialPlanBalances> = {}, overrides: Partial<FinancialPlan> = {}): FinancialPlan {
  const plan = decemberFinancialPlan();
  return { ...plan, totals: { ...plan.totals, balances: { ...plan.totals.balances, ...balances } }, ...overrides };
}

export function executionFixture(totals: BudgetExecution['totals'], overrides: Partial<BudgetExecution> = {}): BudgetExecution {
  return {
    budgetId: 'b-usd',
    month: '2026-11',
    currencyId: 'c-usd',
    categories: [],
    unbudgeted: { actual: '0' },
    totals,
    rateSource: 'Frankfurter',
    appliedRates: [],
    excludedOperations: [],
    ...overrides,
  };
}

export function operationFixture(id: string, overrides: Partial<Operation> = {}): Operation {
  return {
    id,
    walletId: 'w-1',
    kind: 'Expense',
    accountId: 'w-1',
    postings: [
      { role: 'Main', walletId: 'w-1', accountId: 'w-1', amount: usd('-45.00'), coveredAmount: null, rate: null, isManualRate: false },
    ],
    operationTypeId: 'ot-food',
    amount: usd('45.00'),
    operationDate: '2026-11-29',
    adjustmentMode: null,
    statedBalance: null,
    transfer: null,
    isDeleted: false,
    deletedAt: null,
    createdAt: '2026-11-29T10:00:00Z',
    updatedAt: '2026-11-29T10:00:00Z',
    ...overrides,
  };
}

export const emptyPage = { data: [], pagination: { nextCursor: null, hasMore: false } };

/** An active spending plan summary of GET /reporting/spending-plans (ADR-0019 §6 oracle values) with overrides. */
export function spendingSummaryFixture(
  plan: Partial<SpendingPlanSummary['plan']>,
  values: Partial<Omit<SpendingPlanSummary, 'plan'>> = {},
): SpendingPlanSummary {
  return {
    plan: {
      id: 'sp-1',
      name: 'Декабрь',
      currencyId: 'c-usd',
      amount: '1000',
      startDate: '2026-12-02',
      endDate: '2026-12-21',
      finishedOn: null,
      walletIds: [],
      operationTypeIds: [],
      status: 'Active',
      createdAt: '',
      updatedAt: '',
      ...plan,
    },
    daysTotal: 20,
    daysCompleted: 5,
    daysLeft: 15,
    dailyLimit: '50',
    spent: '220',
    remaining: '780',
    deficit: '0',
    plannedToDate: '250',
    deviationToDate: '30',
    dynamicLimit: '52',
    todayAverageLimit: '52',
    todaySpent: '0',
    coverage: 'Complete',
    scope: { wallets: [], operationTypes: [] },
    ...values,
  };
}

const complete = { status: 'Complete' as const, reasons: [] as string[] };

/** GET /reporting/daily-finance (R2): free 1600 USD, 20 days, nothing planned → the limit 80. */
export function dailyFinanceFixture(overrides: Partial<DailyFinance> = {}): DailyFinance {
  return {
    asOf: '2026-12-12',
    monthEnd: '2026-12-31',
    daysLeft: 20,
    currencyId: 'c-usd',
    scope: 'SpendableIncluded',
    balances: {
      total: usd('1750.00'),
      totalCoverage: complete,
      cash: usd('1700.00'),
      reserved: usd('100.00'),
      free: usd('1600.00'),
      deficit: usd('0'),
      freeCoverage: complete,
    },
    spending: { weekStart: '2026-12-07', monthStart: '2026-12-01', today: usd('100.00'), week: usd('250.00'), month: usd('900.00'), coverage: complete },
    freeEnd: usd('1200.00'),
    freeEndCoverage: complete,
    availableToMonthEnd: usd('1600.00'),
    availableCoverage: complete,
    dailyLimit: { amount: usd('80'), coverage: complete, limitingFactor: 'Trajectory', limitingDate: '2026-12-31', deficit: usd('0') },
    ratesAsOfDate: '2026-12-12',
    rateSource: 'Frankfurter',
    assignedBudget: { status: 'NoPlan', planId: null, planName: null, amount: null, reasons: [] },
    conversion: { reportCurrencyId: 'c-usd', status: 'Native', reasons: [] },
    ...overrides,
  };
}
