import {
  SpendingPlan,
  SpendingPlanDay,
  SpendingPlanPacing,
  SpendingPlanSummary,
} from '../../../data-access/spending-plans/spending-plans-api.models';

/**
 * Server answers of the ADR-0019 §6 oracle: B = 1000, N = 20, L = 50; five completed days spent 30, 65, 45, 60, 20;
 * today is day 6 (nothing spent yet), the rest are future.
 */
export const ORACLE_PLAN: SpendingPlan = {
  id: 'sp-1',
  name: 'Декабрь',
  currencyId: 'c-usd',
  amount: '1000.00',
  startDate: '2026-12-02',
  endDate: '2026-12-21',
  finishedOn: null,
  walletIds: [],
  operationTypeIds: [],
  status: 'Active',
  createdAt: '2026-12-02T00:00:00Z',
  updatedAt: '2026-12-02T00:00:00Z',
};

const SPENT = ['30', '65', '45', '60', '20'];
const CUMULATIVE = ['30', '95', '140', '200', '220'];
const DAILY_DEVIATION = ['20', '-15', '5', '-10', '30'];
const CUMULATIVE_DEVIATION = ['20', '5', '10', '0', '30'];
const DYNAMIC = ['51.0526315789', '50.2777777778', '50.5882352941', '50', '52'];

function isoDay(index: number): string {
  return `2026-12-${String(index + 1).padStart(2, '0')}`;
}

export const ORACLE_DAYS: SpendingPlanDay[] = Array.from({ length: 20 }, (_, i) => {
  const index = i + 1;
  const plannedCumulative = String(index * 50);
  if (i < 5) {
    return {
      date: isoDay(index),
      index,
      state: 'Completed',
      plan: '50',
      plannedCumulative,
      actual: SPENT[i],
      actualCumulative: CUMULATIVE[i],
      dailyDeviation: DAILY_DEVIATION[i],
      cumulativeDeviation: CUMULATIVE_DEVIATION[i],
      dynamicLimit: DYNAMIC[i],
      partial: false,
    };
  }
  if (i === 5) {
    return {
      date: isoDay(index),
      index,
      state: 'Current',
      plan: '50',
      plannedCumulative,
      actual: '0',
      actualCumulative: '220',
      dailyDeviation: '50',
      cumulativeDeviation: '80',
      dynamicLimit: null,
      partial: false,
    };
  }
  return {
    date: isoDay(index),
    index,
    state: 'Future',
    plan: '50',
    plannedCumulative,
    actual: null,
    actualCumulative: null,
    dailyDeviation: null,
    cumulativeDeviation: null,
    dynamicLimit: null,
    partial: false,
  };
});

export const ORACLE_SUMMARY: SpendingPlanSummary = {
  plan: ORACLE_PLAN,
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
};

export const ORACLE_PACING: SpendingPlanPacing = { asOf: '2026-12-07', summary: ORACLE_SUMMARY, days: ORACLE_DAYS, exclusions: [] };

/** A summary of another plan: status and amounts overridden. */
export function summaryOf(overrides: Partial<SpendingPlan>, values: Partial<Omit<SpendingPlanSummary, 'plan'>> = {}): SpendingPlanSummary {
  return { ...ORACLE_SUMMARY, ...values, plan: { ...ORACLE_PLAN, ...overrides } };
}
