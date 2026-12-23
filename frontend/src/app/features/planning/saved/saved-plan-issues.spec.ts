import { describe, expect, it } from 'vitest';
import { FinancialPlanCoverageReason, FinancialPlanExclusion } from '../../../data-access/reporting/financial-plan.models';
import { PlanIssueNames } from '../view-models/plan-issues.view-model';
import { buildSavedPlanIssueView } from './saved-plan-issues';
import { matrixFixture, matrixMonthFixture } from './saved-plans.testing';

const names: PlanIssueNames = {
  currencyCode: (id) => ({ 'c-usd': 'USD', 'c-eur': 'EUR' })[id] ?? '',
  wallet: () => null,
  plannedTransaction: () => null,
  loan: () => null,
  fund: (id) => (id === 'f-debts' ? 'Долги' : id === 'f-goal' ? 'Отпуск' : null),
  category: () => null,
};

function reason(overrides: Partial<FinancialPlanCoverageReason>): FinancialPlanCoverageReason {
  return { code: 'Other', kind: 'Problem', scope: 'Metric', text: '', exclusionIds: [], rateCurrencyId: null, planId: null, entryId: null, ...overrides };
}

const complete = { status: 'Complete' as const, reasons: [], details: [] };

describe('saved plan issues (#142, ADR-0031)', () => {
  it('500 USD a month to debts without an account or a day, the rates known: no issue and no note in this or the next months', () => {
    const matrix = matrixFixture({
      currencyId: 'c-usd',
      exclusions: [],
      months: ['2026-12', '2027-01', '2027-02'].map((month) => matrixMonthFixture({ month, coverage: complete, closingFreeCoverage: complete })),
    });
    const view = buildSavedPlanIssueView(matrix, names);
    expect(view.issues).toEqual([]);
    expect(view.freeNotes.size).toBe(0);
  });

  it('a past month without the reserve history says so at the free balance and raises no issue', () => {
    const noHistory = reason({ code: 'ReserveHistoryNotStored', kind: 'Limitation', text: 'История резервов не хранится' });
    const matrix = matrixFixture({
      currencyId: 'c-usd',
      months: [
        matrixMonthFixture({ month: '2026-11', timeframe: 'Past', coverage: complete, closingFreeCoverage: { status: 'Unavailable', reasons: [noHistory.text], details: [noHistory] } }),
        matrixMonthFixture({ month: '2026-12', coverage: complete, closingFreeCoverage: complete }),
      ],
    });
    const view = buildSavedPlanIssueView(matrix, names);
    expect(view.issues).toEqual([]);
    expect([...view.freeNotes]).toEqual([['2026-11', { text: 'история резервов не хранится', tone: 'info' }]]);
  });

  it('an unrelated reconciliation gap of the month is its own issue and does not touch the free balance of the month', () => {
    const gap = reason({ code: 'RowsNotReconciled', text: 'Строки расходятся с итогами месяца' });
    const matrix = matrixFixture({
      currencyId: 'c-usd',
      months: [matrixMonthFixture({ month: '2026-12', coverage: { status: 'Partial', reasons: [gap.text], details: [gap] }, closingFreeCoverage: complete })],
    });
    const view = buildSavedPlanIssueView(matrix, names);
    expect(view.issues).toHaveLength(1);
    expect(view.issues[0]).toMatchObject({ text: 'Строки расходятся с итогами месяца', effects: ['План/факт: дек 2026'], items: [], rate: null });
    expect(view.freeNotes.size).toBe(0);
  });

  it('a real missing rate of a goal saving is named once with the fund, the amounts and every month whose total it affects', () => {
    const exclusion = (id: number, date: string): FinancialPlanExclusion => ({
      id,
      reasonCode: 'RateMissing',
      rate: { fromCurrencyId: 'c-eur', toCurrencyId: 'c-usd', basis: 'Latest', date: null },
      sourceType: 'FundReservePlan',
      fundId: 'f-goal',
      reservePlanId: 'be-1',
      occurrenceDate: date,
      amount: { amount: '200', currencyId: 'c-eur' },
      valuationDate: null,
      reason: 'Нет курса',
      metrics: ['ReservedBalance', 'FreeBalance'],
    });
    const free = (ids: number[]) => {
      const detail = reason({ code: 'RateMissing', kind: 'RateMissing', text: 'Плановые резервы без курса: 1', exclusionIds: ids });
      return { status: 'Partial' as const, reasons: [detail.text], details: [detail] };
    };
    const matrix = matrixFixture({
      currencyId: 'c-usd',
      exclusions: [exclusion(1, '2026-12-31'), exclusion(2, '2027-01-31')],
      months: [
        matrixMonthFixture({ month: '2026-12', coverage: free([1]), closingFreeCoverage: free([1]) }),
        matrixMonthFixture({ month: '2027-01', coverage: free([1, 2]), closingFreeCoverage: free([1, 2]) }),
      ],
    });
    const view = buildSavedPlanIssueView(matrix, names, { busyKey: null, feedback: { 'rate:c-eur:c-usd:latest': 'Курсы обновлены, курса EUR → USD в источнике нет' } });
    expect(view.issues).toHaveLength(1);
    expect(view.issues[0]).toMatchObject({
      text: 'Нет курса EUR → USD',
      effects: ['Прогноз свободного остатка: дек 2026, янв 2027', 'План/факт: дек 2026, янв 2027'],
      status: 'Курсы обновлены, курса EUR → USD в источнике нет',
    });
    expect(view.issues[0].items.map((item) => `${item.label} — ${item.text}`)).toEqual([
      'Взнос статьи плана «Отпуск» · 31.12.2026 — 200 EUR',
      'Взнос статьи плана «Отпуск» · 31.01.2027 — 200 EUR',
    ]);
    expect(view.issues[0].actions.map((action) => action.id)).toEqual(['refresh-rates', 'enter-rate']);
    expect(view.freeNotes.get('2026-12')).toEqual({ text: 'не учтено 200 EUR — нет курса EUR → USD', tone: 'warning' });
    expect(view.freeNotes.get('2027-01')).toEqual({ text: 'не учтено сумм: 2 — нет курса EUR → USD', tone: 'warning' });
  });

  it('a reason that names the currency without a rate (an assignment) offers both the refresh and the manual rate of that pair', () => {
    const assignment = reason({ code: 'AssignmentRateMissing', text: 'Назначение «Еда» без курса — не в прогнозе', rateCurrencyId: 'c-eur', planId: 'fp-1', entryId: 'e-1' });
    const coverage = { status: 'Partial' as const, reasons: [assignment.text], details: [assignment] };
    const matrix = matrixFixture({ currencyId: 'c-usd', months: [matrixMonthFixture({ month: '2026-12', coverage, closingFreeCoverage: coverage })] });
    const [issue] = buildSavedPlanIssueView(matrix, names).issues;
    expect(issue.actions.map((action) => action.id)).toEqual(['refresh-rates', 'enter-rate']);
    expect(issue.rate).toEqual({ fromCurrencyId: 'c-eur', toCurrencyId: 'c-usd', fromCode: 'EUR', toCode: 'USD', date: null });

    // The calculation currency itself is never a pair to enter.
    const own = reason({ ...assignment, rateCurrencyId: 'c-usd' });
    const ownCoverage = { status: 'Partial' as const, reasons: [own.text], details: [own] };
    const [same] = buildSavedPlanIssueView(matrixFixture({ currencyId: 'c-usd', months: [matrixMonthFixture({ month: '2026-12', coverage: ownCoverage, closingFreeCoverage: ownCoverage })] }), names).issues;
    expect(same.rate).toBeNull();
    expect(same.actions.map((action) => action.id)).toEqual(['refresh-rates']);
  });

  it('an answer older than the fields (no closingFreeCoverage, no details) gives no notes and no issues', () => {
    const matrix = matrixFixture({ months: [matrixMonthFixture({ coverage: { status: 'Partial', reasons: ['x'] } })] });
    const view = buildSavedPlanIssueView(matrix, names);
    expect(view.issues).toEqual([]);
    expect(view.freeNotes.size).toBe(0);
  });
});
