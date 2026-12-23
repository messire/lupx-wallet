import { describe, expect, it } from 'vitest';
import { FinancialPlan } from '../../../../data-access/reporting/financial-plan.models';
import {
  FIXTURE_EUR,
  FIXTURE_LOAN,
  FIXTURE_PLAN_RENT_EUR,
  FIXTURE_PLAN_USDT,
  FIXTURE_TYPE_RENT,
  FIXTURE_TYPE_SALARY,
  FIXTURE_USD,
  decemberFinancialPlan,
} from '../../../../data-access/reporting/financial-plan.testing';
import { PlanningMatrixMode, PlanningMatrixRowViewModel, PlanningMatrixViewModel } from '../../view-models/planning-matrix.view-model';
import { PlanningMatrixNames, buildPlanningMatrixViewModel } from './planning-matrix.builder';

const names: PlanningMatrixNames = {
  currencyCodes: new Map([
    [FIXTURE_USD, 'USD'],
    [FIXTURE_EUR, 'EUR'],
  ]),
  operationTypes: new Map([
    [FIXTURE_TYPE_SALARY, 'Зарплата'],
    [FIXTURE_TYPE_RENT, 'Аренда'],
  ]),
  plans: new Map([
    [FIXTURE_PLAN_RENT_EUR, 'Аренда EUR'],
    [FIXTURE_PLAN_USDT, 'Расход USDT'],
  ]),
  loans: new Map(),
};

function build(
  plan: FinancialPlan | null = decemberFinancialPlan(),
  overrides: { mode?: PlanningMatrixMode; expanded?: string[]; loading?: boolean; error?: string | null } = {},
): PlanningMatrixViewModel {
  return buildPlanningMatrixViewModel({
    plan,
    loading: overrides.loading ?? false,
    error: overrides.error ?? null,
    mode: overrides.mode ?? 'forecast',
    expanded: new Set(overrides.expanded ?? []),
    names,
  });
}

function row(vm: PlanningMatrixViewModel, key: string): PlanningMatrixRowViewModel {
  const found = vm.sections.flatMap((section) => section.rows).find((candidate) => candidate.key === key);
  if (!found) throw new Error(`no row ${key}`);
  return found;
}

const texts = (r: PlanningMatrixRowViewModel) => r.cells.map((cell) => cell.text);

describe('buildPlanningMatrixViewModel', () => {
  it('loading, error and empty states', () => {
    expect(build(null, { loading: true }).status).toBe('loading');
    const failed = build(null, { error: 'Нет связи' });
    expect(failed.status).toBe('error');
    expect(failed.errorMessage).toBe('Нет связи');
    const plan = decemberFinancialPlan();
    plan.months = [];
    expect(build(plan).status).toBe('empty');
  });

  it('keeps the previous plan on a failed reload and says so', () => {
    const vm = build(decemberFinancialPlan(), { error: 'Нет связи' });
    expect(vm.status).toBe('ready');
    expect(vm.staleError).toBe('Нет связи');
    expect(build(decemberFinancialPlan(), { loading: true }).refreshing).toBe(true);
  });

  it('columns are the months of the read model with a link to the calendar', () => {
    const vm = build();
    expect(vm.currencyCaption).toBe('Суммы в USD');
    expect(vm.columns).toEqual([
      {
        month: '2026-12',
        label: 'Дек 2026',
        timeframeLabel: 'Текущий',
        isCurrent: true,
        calendarLink: { path: '/planning/calendar', query: { month: '2026-12' } },
      },
    ]);
  });

  it('group rows and totals come from months[].rows and totals as is (December oracle)', () => {
    const forecast = build();
    expect(texts(row(forecast, `type:Income:${FIXTURE_TYPE_SALARY}`))).toEqual(['4 000']);
    expect(row(forecast, `type:Income:${FIXTURE_TYPE_SALARY}`).label).toBe('Зарплата');
    expect(texts(row(forecast, `type:Expense:${FIXTURE_TYPE_RENT}`))).toEqual(['1 515']);
    expect(texts(row(forecast, 'total:expense'))).toEqual(['1 815']);
    expect(texts(row(forecast, 'overdue:Expense'))).toEqual(['800']);
    expect(row(forecast, 'overdue:Expense').label).toBe('в т. ч. просрочено');

    const loan = row(forecast, `loan:${FIXTURE_LOAN}`);
    expect(loan.label).toBe('Кредит');
    expect(loan.link).toEqual({ path: '/obligations/loans', query: { loanId: FIXTURE_LOAN } });
    expect(texts(loan)).toEqual(['300']);

    const assigned = build(decemberFinancialPlan(), { mode: 'assigned' });
    expect(texts(row(assigned, 'total:income'))).toEqual(['4 000']);
    expect(row(assigned, 'overdue:Expense').label).toBe('в т. ч. просрочено');

    const actual = build(decemberFinancialPlan(), { mode: 'actual' });
    expect(texts(row(actual, 'total:expense'))).toEqual(['0']);
    expect(row(actual, 'total:expense').cells[0].tone).toBe('muted');
    expect(actual.sections.flatMap((s) => s.rows).some((r) => r.key.startsWith('overdue:'))).toBe(false);
  });

  it('balances, net, reserves, free and the minimum with its date', () => {
    const vm = build();
    expect(texts(row(vm, 'cash:start'))).toEqual(['1 200']);
    expect(texts(row(vm, 'cash:net'))).toEqual(['2 185']);
    expect(texts(row(vm, 'cash:expected-expense'))).toEqual(['1 815']);
    expect(texts(row(vm, 'cash:end'))).toEqual(['3 385']);
    const min = row(vm, 'cash:min').cells[0];
    expect(min).toEqual({ text: '-615', tone: 'negative', note: '27 дек' });
    expect(texts(row(vm, 'reserved:start'))).toEqual(['—']);
    expect(texts(row(vm, 'free:end'))).toEqual(['3 385']);
    expect(build(decemberFinancialPlan(), { mode: 'actual' }).sections.flatMap((s) => s.rows).some((r) => r.key === 'cash:expected-income')).toBe(
      false,
    );
  });

  it('a type row expands to its plans with links; several items are listed, never summed', () => {
    const key = `type:Expense:${FIXTURE_TYPE_RENT}`;
    const collapsed = build(decemberFinancialPlan(), { mode: 'assigned' });
    expect(row(collapsed, key).expandable).toBe(true);
    expect(row(collapsed, key).expanded).toBe(false);

    const vm = build(decemberFinancialPlan(), { mode: 'assigned', expanded: [key] });
    const rows = vm.sections.find((s) => s.key === 'expense')!.rows;
    const details = rows.filter((r) => r.kind === 'detail');
    expect(details.map((r) => [r.label, r.link?.query['planId'], texts(r)])).toEqual([
      ['Аренда EUR', FIXTURE_PLAN_RENT_EUR, ['715']],
      ['Расход USDT', FIXTURE_PLAN_USDT, ['800']],
    ]);

    const plan = decemberFinancialPlan();
    const second = structuredClone(plan.scheduled.items.find((i) => i.plannedTransactionId === FIXTURE_PLAN_RENT_EUR)!);
    second.effectiveDate = '2026-12-28';
    second.occurrenceDate = '2026-12-28';
    plan.scheduled.items.push(second);
    const listed = build(plan, { mode: 'assigned', expanded: [key] }).sections.flatMap((s) => s.rows).find((r) => r.label === 'Аренда EUR')!;
    expect(texts(listed)).toEqual(['715 · 715']);
  });

  it('an overdue occurrence from before the period is detailed under its own type by the movement type', () => {
    // Просроченное наступление до начала периода перенесено на asOf: в forecast.movements оно есть, в отфильтрованном
    // по периоду scheduled.items — нет (ревью PR #63).
    const plan = decemberFinancialPlan();
    const usdt = plan.forecast.movements.find((m) => m.plannedTransactionId === FIXTURE_PLAN_USDT)!;
    usdt.occurrenceDate = '2026-11-20';
    usdt.originalDate = '2026-11-20';
    usdt.effectiveDate = '2026-11-20';
    plan.scheduled.items = plan.scheduled.items.filter((i) => i.plannedTransactionId !== FIXTURE_PLAN_USDT);
    const key = `type:Expense:${FIXTURE_TYPE_RENT}`;
    const rows = build(plan, { expanded: [key] }).sections.find((s) => s.key === 'expense')!.rows;
    expect(rows.filter((r) => r.kind === 'detail').map((r) => [r.label, texts(r)])).toEqual([
      ['Аренда EUR', ['715']],
      ['Расход USDT', ['800']],
    ]);
    expect(rows.some((r) => r.key === 'type:Expense:null' || r.label === 'Без типа')).toBe(false);
  });

  it('forecast details follow the projection date; budget rows appear only in the forecast', () => {
    const plan = decemberFinancialPlan();
    plan.months[0].rows.push({
      groupKind: 'Budget',
      direction: 'Expense',
      operationTypeId: null,
      loanId: null,
      expenseCategoryId: 'cat-food',
      assigned: { amount: '0', currencyId: FIXTURE_USD },
      executed: { amount: '0', currencyId: FIXTURE_USD },
      remaining: { amount: '0', currencyId: FIXTURE_USD },
      actual: { amount: '0', currencyId: FIXTURE_USD },
      forecast: { amount: '400', currencyId: FIXTURE_USD },
    });
    plan.months[0].totals.forecast.budgetExpense = { amount: '400', currencyId: FIXTURE_USD };
    plan.budgets.months[0].budgets.push({
      budgetId: 'b-1',
      currencyId: FIXTURE_USD,
      unbudgetedActual: { amount: '0', currencyId: FIXTURE_USD },
      excludedOperationCount: 0,
      categories: [
        {
          expenseCategoryId: 'cat-food',
          name: 'Еда',
          limit: { amount: '500', currencyId: FIXTURE_USD },
          actual: { amount: '100', currencyId: FIXTURE_USD },
          remaining: { amount: '400', currencyId: FIXTURE_USD },
          remainingPlannedExpense: { amount: '0', currencyId: FIXTURE_USD },
          isOverspent: false,
          isPlanAboveRemaining: false,
          estimate: { amount: '400', currencyId: FIXTURE_USD },
          estimateFrom: '2026-12-06',
          estimateTo: '2026-12-31',
          estimateInForecast: true,
          remainingToSpend: { amount: '400', currencyId: FIXTURE_USD },
          remainingPerDay: { amount: '15.384615384615384615384615385', currencyId: FIXTURE_USD },
          remainingDays: 26,
        },
      ],
    });
    const vm = build(plan);
    const budgets = vm.sections.find((s) => s.key === 'budgets')!;
    expect(budgets.rows.map((r) => [r.label, texts(r)])).toEqual([
      ['Еда', ['400']],
      ['Итого по бюджетам', ['400']],
    ]);
    expect(budgets.rows[0].link).toEqual({ path: '/planning/budgets', query: {} });
    expect(build(plan, { mode: 'remaining' }).sections.some((s) => s.key === 'budgets')).toBe(false);
  });

  it('undated loan obligations and incompleteness are shown', () => {
    const plan = decemberFinancialPlan();
    const usd = (amount: string) => ({ amount: { amount, currencyId: FIXTURE_USD }, convertedAmount: { amount, currencyId: FIXTURE_USD }, valuationDate: null, rateBasis: 'Identity' as const });
    plan.scheduled.undatedLoanObligations = [
      { loanId: FIXTURE_LOAN, loanName: 'Авто', unscheduled: usd('300'), unscheduledPaid: usd('0'), unscheduledRemaining: usd('300'), overpaid: usd('0') },
    ];
    plan.exclusions = [
      {
        id: 1,
        reasonCode: 'RateMissing',
        rate: { fromCurrencyId: FIXTURE_EUR, toCurrencyId: FIXTURE_USD, basis: 'Latest', date: null },
        sourceType: 'Account',
        amount: { amount: '5', currencyId: FIXTURE_EUR },
        valuationDate: null,
        reason: 'NoRate',
        metrics: ['CashBalance'],
      },
    ];
    plan.totals.coverage = plan.totals.coverage.map((coverage) =>
      coverage.metric === 'Forecast'
        ? {
            ...coverage,
            status: 'Partial' as const,
            details: [{ code: 'LoanUnscheduled', kind: 'Problem' as const, scope: 'Metric' as const, text: 'Часть кредита без графика — не в прогнозе', exclusionIds: [], rateCurrencyId: null, planId: null, entryId: null }],
          }
        : coverage,
    );
    const vm = build(plan);
    expect(vm.undated).toEqual([
      { key: `undated:${FIXTURE_LOAN}`, label: 'Авто', amountText: '300', link: { path: '/obligations/loans', query: { loanId: FIXTURE_LOAN } } },
    ]);
    // #142: the note names the reasons — never a bare «Неполно».
    expect(vm.incompleteNote).toBe('Нет курса EUR → USD — не учтено: 1 · Часть кредита без графика — не в прогнозе');
    expect(build().incompleteNote).toBeNull();
  });

  it('an unavailable metric (no reconciliation of a future month, no reserve history) is not "Неполно"', () => {
    const plan = decemberFinancialPlan();
    for (const totals of [plan.totals, plan.months[0].totals]) {
      totals.coverage = totals.coverage.map((coverage) =>
        coverage.metric === 'Reconciliation' || coverage.metric === 'ReservedBalance' ? { ...coverage, status: 'Unavailable' as const } : coverage,
      );
    }
    expect(build(plan).incompleteNote).toBeNull();
  });

  it('#142: over several months the note names the months a reason touches — a month column carries no mark of its own', () => {
    const plan = decemberFinancialPlan();
    const detail = { code: 'RateMissing', kind: 'RateMissing' as const, scope: 'Metric' as const, text: 'Счета без курса не учтены', exclusionIds: [1], rateCurrencyId: null, planId: null, entryId: null };
    const loan = { code: 'LoanUnscheduled', kind: 'Problem' as const, scope: 'Metric' as const, text: 'Часть кредита без графика — не в прогнозе', exclusionIds: [], rateCurrencyId: null, planId: null, entryId: null };
    const withReasons = (totals: typeof plan.totals, cash: (typeof detail)[], forecast: (typeof loan)[]): typeof plan.totals => ({
      ...totals,
      coverage: totals.coverage.map((coverage) =>
        coverage.metric === 'CashBalance' && cash.length > 0
          ? { ...coverage, status: 'Partial' as const, details: cash }
          : coverage.metric === 'Forecast' && forecast.length > 0
            ? { ...coverage, status: 'Partial' as const, details: forecast }
            : coverage,
      ),
    });
    const december = plan.months[0];
    plan.months = [
      { ...december, totals: withReasons(december.totals, [detail], [loan]) },
      { ...december, month: '2027-01', from: '2027-01-01', to: '2027-01-31', timeframe: 'Future', totals: withReasons(december.totals, [], [loan]) },
    ];
    plan.totals = withReasons(plan.totals, [detail], [loan]);
    plan.exclusions = [
      {
        id: 1,
        reasonCode: 'RateMissing',
        rate: { fromCurrencyId: FIXTURE_EUR, toCurrencyId: FIXTURE_USD, basis: 'Latest', date: null },
        sourceType: 'Account',
        amount: { amount: '5', currencyId: FIXTURE_EUR },
        valuationDate: null,
        reason: 'NoRate',
        metrics: ['CashBalance'],
      },
    ];
    const vm = build(plan);
    expect(vm.incompleteNote).toBe('Нет курса EUR → USD — не учтено: 1 (Дек 2026) · Часть кредита без графика — не в прогнозе (Дек 2026, Янв 2027)');
    expect(vm.columns.every((column) => !('incomplete' in column))).toBe(true);
  });

  it('#142: a regular limit of the model (no reserve history) is not a reason of the note', () => {
    const plan = decemberFinancialPlan();
    plan.totals.coverage = plan.totals.coverage.map((coverage) =>
      coverage.metric === 'FreeBalance'
        ? {
            ...coverage,
            status: 'Unavailable' as const,
            details: [{ code: 'ReserveHistoryNotStored', kind: 'Limitation' as const, scope: 'Metric' as const, text: 'История резервов не хранится', exclusionIds: [], rateCurrencyId: null, planId: null, entryId: null }],
          }
        : coverage,
    );
    expect(build(plan).incompleteNote).toBeNull();
  });

  it('expanded rows list only in-scope plans: an unassigned plan of the same type is left out, as in the group total', () => {
    const key = `type:Expense:${FIXTURE_TYPE_RENT}`;
    const plan = decemberFinancialPlan();
    for (const item of plan.scheduled.items.filter((i) => i.plannedTransactionId === FIXTURE_PLAN_USDT)) item.scopeMembership = 'Unassigned';
    for (const movement of plan.forecast.movements.filter((m) => m.plannedTransactionId === FIXTURE_PLAN_USDT)) movement.scopeMembership = 'Unassigned';
    for (const mode of ['assigned', 'remaining', 'forecast'] as const) {
      const rows = build(plan, { mode, expanded: [key] }).sections.find((s) => s.key === 'expense')!.rows;
      expect(rows.filter((r) => r.kind === 'detail').map((r) => r.label), mode).toEqual(['Аренда EUR']);
    }
  });
});
