import { describe, expect, it } from 'vitest';
import { FinancialPlan } from '../../../data-access/reporting/financial-plan.models';
import { FIXTURE_EUR, FIXTURE_USD, FIXTURE_USDT, FIXTURE_WALLET, decemberFinancialPlan } from '../../../data-access/reporting/financial-plan.testing';
import {
  PlanningOverviewCard,
  PlanningOverviewSource,
  buildPlanningOverviewViewModel,
  formatSignedMoney,
  negativePeriodsOf,
} from './planning-overview.view-model';

const currencies = [
  { id: FIXTURE_USD, code: 'USD' },
  { id: FIXTURE_EUR, code: 'EUR' },
  { id: FIXTURE_USDT, code: 'USDT' },
];

function source(overrides: Partial<PlanningOverviewSource> = {}): PlanningOverviewSource {
  return {
    plan: decemberFinancialPlan(),
    loading: false,
    error: null,
    month: '2026-12',
    currentMonth: '2026-12',
    period: 'month',
    currencyId: null,
    scope: 'IncludedInTotal',
    walletIds: [],
    currencies,
    wallets: [{ id: FIXTURE_WALLET, name: 'Основной' }],
    sharedQuery: {},
    ...overrides,
  };
}

const card = (cards: readonly PlanningOverviewCard[], id: string) => cards.find((entry) => entry.id === id)!;
const value = (entry: PlanningOverviewCard, key: string) => [...entry.values, ...entry.details].find((line) => line.key === key);

describe('planning overview view model (ADR-0017 §5, §11)', () => {
  it('shows the December oracle as the server sent it: planned 4000 / 1815, net +2185', () => {
    const vm = buildPlanningOverviewViewModel(source());
    expect(vm.status).toBe('ready');
    const planned = card(vm.cards, 'planned');
    expect(value(planned, 'active-income')?.text).toBe('4 000 USD');
    expect(value(planned, 'active-expense')?.text).toBe('1 815 USD');
    expect(value(planned, 'net-flow')).toMatchObject({ label: 'Чистый плановый поток', text: '+2 185 USD' });
    // UX-05: the forecast end balance right after «Запланировано» (first screen on a phone).
    expect(vm.cards.map((entry) => entry.id)).toEqual(['planned', 'end', 'execution', 'now', 'expected', 'actual', 'reserves', 'gap']);
    expect(value(card(vm.cards, 'execution'), 'remaining-expense')?.text).toBe('1 815 USD');
    expect(value(card(vm.cards, 'execution'), 'overdue-expense')?.text).toBe('800 USD');
  });

  it('cash now, end, minimum and the cash gap date; free end and reserves', () => {
    const vm = buildPlanningOverviewViewModel(source());
    expect(card(vm.cards, 'now').title).toBe('Сейчас · 06.12.2026');
    expect(value(card(vm.cards, 'now'), 'cash-now')?.text).toBe('1 200 USD');
    expect(value(card(vm.cards, 'end'), 'cash-end')?.text).toBe('3 385 USD');
    const gap = card(vm.cards, 'gap');
    expect(value(gap, 'min-cash')).toMatchObject({ label: 'Минимум денег · 27.12.2026', text: '-615 USD', negative: true });
    expect(value(gap, 'first-negative-cash')).toMatchObject({ text: 'с 27.12.2026', negative: true });
  });

  it('expected expenses keep the separate «по бюджетам» line', () => {
    const plan = decemberFinancialPlan();
    plan.totals.forecast.budgetExpense = { amount: '400', currencyId: FIXTURE_USD };
    plan.totals.forecast.expectedExpense = { amount: '2215', currencyId: FIXTURE_USD };
    const expected = card(buildPlanningOverviewViewModel(source({ plan })).cards, 'expected');
    expect(value(expected, 'expected-expense')?.text).toBe('2 215 USD');
    expect(value(expected, 'expected-expense-budgets')?.text).toBe('400 USD');
    expect(value(expected, 'expected-expense-forecast')?.text).toBe('1 815 USD');
  });

  it('a null balance is «недоступно», never 0; Partial coverage is a short mark: no server reasons, no assumptions (UX-02)', () => {
    const plan = decemberFinancialPlan();
    plan.totals.balances.freeEnd = null;
    plan.totals.coverage = plan.totals.coverage.map((entry) =>
      entry.metric === 'Schedule' ? { ...entry, status: 'Partial', reasons: ['Нет курса XXX'] } : entry,
    );
    plan.exclusions = [
      {
        sourceType: 'PlannedOccurrence',
        plannedTransactionId: 'p-x',
        occurrenceDate: '2026-12-02',
        amount: { amount: '800', currencyId: 'c-xxx', currencyCode: 'XXX' },
        valuationDate: null,
        reason: 'Нет курса',
        metrics: ['Schedule', 'Forecast'],
      },
    ];
    const vm = buildPlanningOverviewViewModel(source({ plan }));
    expect(value(card(vm.cards, 'end'), 'free-end')?.text).toBe('недоступно');
    expect(card(vm.cards, 'planned')).toMatchObject({ coverage: 'Partial', coverageText: 'неполно' });
    expect(card(vm.cards, 'actual').coverageText).toBeNull();
    expect(vm.warnings.coverage).toEqual([{ metric: 'Schedule', text: 'Расписание: неполно' }]);
    expect('assumptions' in vm.warnings).toBe(false);
    expect(vm.warnings.exclusions[0]).toMatchObject({
      label: 'Плановая операция · 02.12.2026',
      text: '800 XXX · нет курса',
      link: { path: '/planning/plans', query: { planId: 'p-x' } },
    });
  });

  it('planned reserves show their own currency in the details and the shortfall as negative', () => {
    const plan = decemberFinancialPlan();
    plan.totals.forecast.plannedReserveShortfall = { amount: '250', currencyId: FIXTURE_USD };
    plan.reserves.plannedReserves = [
      {
        reservePlanId: 'rp-1',
        fundId: 'f-1',
        fundName: 'Отпуск',
        accountId: 'a-1',
        walletId: FIXTURE_WALLET,
        date: '2026-12-10',
        amount: { amount: { amount: '300', currencyId: FIXTURE_EUR }, convertedAmount: { amount: '330', currencyId: FIXTURE_USD }, valuationDate: '2026-12-06', rateBasis: 'Latest' },
        reserved: { amount: '50', currencyId: FIXTURE_EUR },
        shortfall: { amount: '250', currencyId: FIXTURE_EUR },
        status: 'PartiallyCovered',
        revision: 1,
        originalDate: '2026-12-10',
        strategy: 'Manual',
        priority: 0,
        occurrenceStatus: 'Planned',
      },
    ];
    const reserves = card(buildPlanningOverviewViewModel(source({ plan })).cards, 'reserves');
    expect(value(reserves, 'planned-reserve-shortfall')).toMatchObject({ text: '250 USD', negative: true });
    expect(reserves.details[0]).toMatchObject({
      label: 'Отпуск · 10.12.2026',
      text: '300 EUR · покрыто частично · дефицит 250 EUR',
      link: { path: '/funds', query: { fundId: 'f-1' } },
    });
  });

  it('the chart starts at the first server day and marks the negative run until the next day', () => {
    const vm = buildPlanningOverviewViewModel(source());
    expect(vm.chart).toMatchObject({ from: '2026-12-01', to: '2026-12-31', startDate: '2026-12-06', minDate: '2026-12-27' });
    expect(vm.chart?.negativePeriods).toEqual([{ from: '2026-12-27', to: '2026-12-30' }]);
    expect(vm.days).toHaveLength(4);
    expect(vm.days[2]).toMatchObject({ dateText: '27.12.2026', cashText: '-615 USD', negative: true });
  });

  it('a past period has no daily forecast: no chart instead of a made-up line', () => {
    const plan = decemberFinancialPlan();
    plan.forecast.days = [];
    expect(buildPlanningOverviewViewModel(source({ plan })).chart).toBeNull();
  });

  it('an error is an error state, not zeros; the first load is loading', () => {
    const failed = buildPlanningOverviewViewModel(source({ error: 'Нет основного кошелька' }));
    expect(failed.status).toBe('error');
    expect(failed.cards).toEqual([]);
    const loading = buildPlanningOverviewViewModel(source({ plan: null, loading: true }));
    expect(loading.status).toBe('loading');
    expect(buildPlanningOverviewViewModel(source({ loading: true })).stale).toBe(true);
  });

  it('empty period; explicit scope label; links carry the shared params', () => {
    const plan: FinancialPlan = decemberFinancialPlan();
    plan.scheduled.items = [];
    plan.forecast.movements = [];
    const vm = buildPlanningOverviewViewModel(
      source({ plan, scope: 'Wallets', walletIds: [FIXTURE_WALLET], sharedQuery: { month: '2027-01', scope: 'Wallets', walletIds: [FIXTURE_WALLET] } }),
    );
    expect(vm.empty).toBe(true);
    expect(vm.panel.scopeText).toBe('Кошельки: Основной');
    expect(vm.panel.currencies.find((currency) => currency.selected)?.label).toBe('USD');
    expect(vm.links.matrix).toEqual({ path: '/planning/plan', query: { month: '2027-01', scope: 'Wallets', walletIds: [FIXTURE_WALLET] } });
    expect(buildPlanningOverviewViewModel(source()).panel.scopeText).toBe('Кошельки «в общей сумме»');
  });

  it('scope selector offers SpendableIncluded first and marks it as the UI default (ADR-0020 §3)', () => {
    const vm = buildPlanningOverviewViewModel(source({ scope: 'SpendableIncluded' }));
    expect(vm.panel.scopes.map((option) => option.value)).toEqual(['SpendableIncluded', 'IncludedInTotal', 'AllWallets', 'Wallets']);
    expect(vm.panel.scopes.find((option) => option.selected)?.value).toBe('SpendableIncluded');
    expect(vm.panel.scopes[0].label).toBe('Доступные счета');
    expect(vm.panel.scopeText).toBe('Доступные счета');
  });

  it('formatting helpers never compute: sign from the string, periods from dates', () => {
    expect(formatSignedMoney({ amount: '-5', currencyId: FIXTURE_USD }, () => 'USD')).toBe('-5 USD');
    expect(formatSignedMoney({ amount: '0', currencyId: FIXTURE_USD }, () => 'USD')).toBe('0 USD');
    expect(
      negativePeriodsOf(
        [
          { date: '2026-12-06', isCashNegative: true },
          { date: '2026-12-08', isCashNegative: false },
          { date: '2026-12-20', isCashNegative: true },
        ],
        '2026-12-31',
      ),
    ).toEqual([
      { from: '2026-12-06', to: '2026-12-07' },
      { from: '2026-12-20', to: '2026-12-31' },
    ]);
  });
});
