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

export function amounts(overrides: Partial<SavedPlanMatrixAmounts> = {}): SavedPlanMatrixAmounts {
  return { baseline: null, planned: '0', actual: '0', remaining: '0', forecast: '0', deviation: null, ...overrides };
}

export function matrixMonthFixture(overrides: Partial<SavedPlanMatrixMonth> = {}): SavedPlanMatrixMonth {
  return {
    month: '2027-01',
    timeframe: 'Future',
    closed: false,
    opening: { cash: '8000', reserved: '1100', free: '6900' },
    closing: { cash: '10500', reserved: '2200', free: '8300' },
    income: amounts({ planned: '6000', actual: '0', forecast: '6000' }),
    assigned: amounts({ planned: '4600', actual: '0', forecast: '4600' }),
    unallocatedBaseline: null,
    unallocated: '1400',
    factIncome: '0',
    factExpense: '0',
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
        amounts: amounts({ planned: '1500', actual: '0', remaining: '1500', forecast: '1500' }),
        status: 'Ok',
        reason: null,
        details: [{ type: 'Forecast', date: '2027-01-10', amount: '1500', status: null, operationId: null }],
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
    baseline: null,
    coverage: { status: 'Complete', reasons: [] },
    months: [december, january],
    totals: {
      income: amounts({ planned: '12000', actual: '0', forecast: '12000' }),
      assigned: amounts({ planned: '9200', actual: '0', forecast: '9200' }),
      unallocatedBaseline: null,
      unallocated: '2800',
      factIncome: '0',
      factExpense: '0',
      opening: december.opening,
      closing: january.closing,
      minFree: { amount: '6900', date: '2026-12-31' },
      firstNegativeCashDate: null,
      firstNegativeFreeDate: null,
      deficit: '0',
      reserveShortfall: '0',
    },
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
