import { SavedPlan, SavedPlanMatrix, SavedPlanMatrixAmounts, SavedPlanMatrixMonth } from '../../../data-access/financial-plans/financial-plans-api.models';

/** Test fixtures of the saved plan cabinet (R5). */

export function savedPlanFixture(overrides: Partial<SavedPlan> = {}): SavedPlan {
  return {
    id: 'fp-1',
    name: 'Год',
    from: '2026-12-01',
    to: '2027-11-30',
    currencyId: 'c-usd',
    scope: 'SpendableIncluded',
    status: 'Open',
    version: 3,
    latestRevision: 3,
    archivedAt: null,
    createdAt: '2026-12-12T10:00:00Z',
    updatedAt: '2026-12-12T10:00:00Z',
    editFrom: '2026-12',
    isEmpty: false,
    parametersEditable: false,
    template: [
      { kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '600', operationTypeIds: ['t-food'], excluded: false },
      { kind: 'PlannedTransaction', sourceId: 'p-1', name: null, amount: null, operationTypeIds: [], excluded: false },
    ],
    overrides: [],
    months: [
      {
        month: '2026-12',
        closed: false,
        hasOverride: false,
        entries: [
          { kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '600', operationTypeIds: ['t-food'], excluded: false },
          { kind: 'PlannedTransaction', sourceId: 'p-1', name: null, amount: null, operationTypeIds: [], excluded: false },
        ],
      },
      {
        month: '2027-01',
        closed: false,
        hasOverride: true,
        entries: [{ kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '900', operationTypeIds: ['t-food'], excluded: false }],
      },
    ],
    history: [
      { number: 1, kind: 'Change', action: 'Created', recordedAt: '2026-12-12T10:00:00Z', asOf: '2026-12-12', planVersion: 1 },
      { number: 2, kind: 'Change', action: 'TemplateChanged', recordedAt: '2026-12-12T10:00:00Z', asOf: '2026-12-12', planVersion: 2 },
      { number: 3, kind: 'Change', action: 'MonthChanged', recordedAt: '2026-12-12T10:00:00Z', asOf: '2026-12-12', planVersion: 3 },
    ],
    overlaps: [],
    ...overrides,
  };
}

const KNOWN = { planned: null, actual: null, remaining: null, deviation: null, forecast: null, forecastDeviation: null };

export function amounts(overrides: Partial<SavedPlanMatrixAmounts> = {}): SavedPlanMatrixAmounts {
  return { planned: '0', actual: '0', remaining: '0', deviation: '0', forecast: '0', forecastDeviation: '0', unavailable: KNOWN, withoutPlan: null, ...overrides };
}

function offPlanLine() {
  return { amounts: amounts(), details: [] };
}

export function matrixMonthFixture(overrides: Partial<SavedPlanMatrixMonth> = {}): SavedPlanMatrixMonth {
  return {
    month: '2027-01',
    timeframe: 'Future',
    closed: false,
    opening: { cash: '8000', reserved: '1100', free: '6900' },
    closing: { cash: '10500', reserved: '2200', free: '8300' },
    actualAsOf: null,
    income: amounts({ planned: '6000', actual: '0', forecast: '6000' }),
    expense: amounts({ planned: '3500', actual: '0', forecast: '3500' }),
    reserve: amounts({ planned: '1100', actual: '0', forecast: '1100' }),
    groups: [],
    offPlan: { income: offPlanLine(), expense: offPlanLine() },
    effectiveAssigned: '4600',
    unallocated: '1400',
    factIncome: '0',
    factExpense: '0',
    reconciliation: { actualIncome: '0', actualExpense: '0', status: 'Complete', reasons: [], reserveOutsidePlan: { amount: '0', details: [] } },
    minCash: { amount: '8000', date: '2027-01-01' },
    minFree: { amount: '6900', date: '2027-01-01' },
    firstNegativeCashDate: null,
    firstNegativeFreeDate: null,
    deficit: '0',
    reserveShortfall: '0',
    coverage: { status: 'Complete', reasons: [] },
    items: [
      {
        kind: 'PlannedTransaction',
        sourceId: 'p-1',
        name: 'Аренда',
        direction: 'Expense',
        group: 'Payments',
        amounts: amounts({ planned: '1500', actual: '0', remaining: '1500', forecast: '1500' }),
        effectiveAssigned: '1500',
        status: 'Ok',
        reason: null,
        details: [{ type: 'Forecast', date: '2027-01-10', amount: '1500', status: null, operationId: null, label: null }],
        includedIn: null,
        hasOverride: false,
        excluded: false,
        closed: false,
      },
    ],
    ...overrides,
  };
}

export function matrixFixture(overrides: Partial<SavedPlanMatrix> = {}): SavedPlanMatrix {
  const january = matrixMonthFixture();
  const december = matrixMonthFixture({
    month: '2026-12',
    timeframe: 'Current',
    opening: { cash: '10000', reserved: null, free: null },
    closing: { cash: '8000', reserved: '1100', free: '6900' },
    actualAsOf: '2026-12-12',
    unallocated: '1400',
  });
  return {
    planId: 'fp-1',
    name: 'Год',
    status: 'Open',
    asOf: '2026-12-12',
    from: '2026-12-01',
    to: '2027-11-30',
    currencyId: 'c-usd',
    scope: 'SpendableIncluded',
    ratesAsOfDate: '2026-12-12',
    rateSource: 'Frankfurter',
    isEmpty: false,
    coverage: { status: 'Complete', reasons: [] },
    months: [december, january],
    totals: {
      income: amounts({ planned: '12000', actual: '0', forecast: '12000' }),
      expense: amounts({ planned: '7000', actual: '0', forecast: '7000' }),
      reserve: amounts({ planned: '2200', actual: '0', forecast: '2200' }),
      groups: [],
      effectiveAssigned: '9200',
      unallocated: '2800',
      factIncome: '0',
      factExpense: '0',
      closedMonths: {
        count: 0,
        income: null,
        expense: null,
        reserve: null,
        status: 'NotApplicable',
        reasons: [],
        unavailable: { income: 'NoClosedMonths', expense: 'NoClosedMonths', reserve: 'NoClosedMonths' },
      },
      currentMonth: { month: '2026-12', actualAsOf: '2026-12-12' },
      opening: december.opening,
      closing: january.closing,
      minFree: { amount: '6900', date: '2026-12-31' },
      firstNegativeCashDate: null,
      firstNegativeFreeDate: null,
      deficit: '0',
      reserveShortfall: '0',
    },
    rows: [],
    applicability: [],
    mainPage: {
      status: 'Comparable',
      month: '2026-12',
      matrixFreeEnd: '6900',
      freeEnd: '6900',
      availableToMonthEnd: '2000',
      currencyId: 'c-usd',
      matches: true,
      reason: null,
    },
    ...overrides,
  };
}

/** An editor row (#116) of the matrix. */
export function matrixRowFixture(overrides: Partial<import('../../../data-access/financial-plans/financial-plans-api.models').SavedPlanMatrixRow> = {}) {
  return {
    kind: 'PlannedTransaction' as const,
    sourceId: 'p-1',
    name: 'Аренда',
    group: 'Payments' as const,
    direction: 'Expense' as const,
    necessary: false,
    secondaryLabel: null,
    unavailableReason: null,
    template: { state: 'Amount' as const, amount: '1500' },
    editAction: { template: { action: 'EditAmountFrom' as const, reason: null }, month: { action: 'EditOccurrenceAmount' as const, reason: null } },
    ...overrides,
  };
}
