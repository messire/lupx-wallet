import { buildSpendingPlanDetailViewModel, buildSpendingPlansListViewModel } from './spending-plans.builder';
import { ORACLE_PACING, ORACLE_SUMMARY, summaryOf } from './spending-plans.testing';

const codeOf = (id: string) => (id === 'c-usd' ? 'USD' : id === 'c-eur' ? 'EUR' : '');
const MINUS = '−';

describe('spending plans view models', () => {
  it('list: loading, error and empty states', () => {
    expect(buildSpendingPlansListViewModel({ loading: true, error: null, report: null }, codeOf).status).toBe('loading');
    expect(buildSpendingPlansListViewModel({ loading: false, error: 'Сбой', report: null }, codeOf)).toEqual({
      status: 'error',
      errorMessage: 'Сбой',
      groups: [],
    });
    expect(buildSpendingPlansListViewModel({ loading: false, error: null, report: { asOf: '2026-12-07', items: [] } }, codeOf).status).toBe('empty');
  });

  it('list: groups active, future, completed and formats the server values of a row', () => {
    const report = {
      asOf: '2026-12-07',
      items: [
        summaryOf({ id: 'done', status: 'Completed' }, { remaining: '-40', deviationToDate: '-40', todayAverageLimit: null }),
        ORACLE_SUMMARY,
        summaryOf({ id: 'next', status: 'Future' }, { daysCompleted: 0, daysLeft: 20 }),
      ],
    };
    const vm = buildSpendingPlansListViewModel({ loading: false, error: null, report }, codeOf);
    expect(vm.groups.map((group) => group.title)).toEqual(['Активные', 'Будущие', 'Завершённые']);
    const active = vm.groups[0].rows[0];
    expect(active).toMatchObject({
      name: 'Декабрь',
      link: '/planning/spending/sp-1',
      daysText: 'день 6 из 20',
      daysWidth: 25,
      spentText: '220 USD',
      amountText: '1 000.00 USD',
      remainingText: '780 USD',
      remainingNegative: false,
      todayLimitText: '52 USD',
      deviationText: '+30 USD',
      deviationTone: 'saving',
    });
    const future = vm.groups[1].rows[0];
    expect(future.todayLimitText).toBeNull();
    expect(future.deviationText).toBeNull();
    const done = vm.groups[2].rows[0];
    expect(done.remainingText).toBe(`${MINUS}40 USD`);
    expect(done.remainingNegative).toBe(true);
    expect(done.deviationTone).toBe('overspend');
  });

  it('detail: the ADR-0019 oracle — metrics, day rows and the current day', () => {
    const vm = buildSpendingPlanDetailViewModel({ loading: false, error: null, pacing: ORACLE_PACING }, { codeOf });
    expect(vm.status).toBe('ready');
    const data = vm.data!;
    const metric = (key: string) => data.metrics.find((item) => item.key === key)!;
    expect(metric('spent').value).toBe('220 USD');
    expect(metric('remaining').value).toBe('780 USD');
    expect(metric('daily').value).toBe('50 USD');
    expect(metric('today')).toMatchObject({ value: '52 USD', note: 'в среднем на день, включая сегодня' });
    expect(metric('dynamic')).toMatchObject({ value: '52 USD', note: 'на конец 6 дек' });
    expect(metric('deviation')).toMatchObject({ value: '+30 USD', tone: 'saving', note: 'экономия' });
    expect(data.wallets).toEqual([{ key: 'all', label: 'Все кошельки', muted: false }]);
    expect(data.operationTypes).toEqual([{ key: 'all', label: 'Все расходы', muted: false }]);

    expect(data.rows.slice(0, 5).map((row) => row.dailyDeviationText)).toEqual(['+20 USD', `${MINUS}15 USD`, '+5 USD', `${MINUS}10 USD`, '+30 USD']);
    expect(data.rows.slice(0, 5).map((row) => row.cumulativeDeviationText)).toEqual(['+20 USD', '+5 USD', '+10 USD', '0 USD', '+30 USD']);
    expect(data.rows[3].cumulativeDeviationTone).toBe('zero');
    expect(data.rows[5].state).toBe('Current');
    expect(data.rows[6]).toMatchObject({ state: 'Future', actualText: '—', dailyDeviationText: '—', dynamicLimitText: '—' });
  });

  it('detail: a deficit, the scope with a deleted wallet and archived type, exclusions of an incomplete plan', () => {
    const summary = summaryOf(
      { walletIds: ['w-1', 'w-gone'], operationTypeIds: ['t-food'] },
      {
        remaining: '-120',
        deficit: '120',
        coverage: 'Partial',
        scope: {
          wallets: [
            { id: 'w-1', name: 'Карта', isDeleted: false },
            { id: 'w-gone', name: null, isDeleted: true },
          ],
          operationTypes: [{ id: 't-food', name: 'Еда', path: 'Быт / Еда', isArchived: true }],
        },
      },
    );
    const pacing = {
      ...ORACLE_PACING,
      summary,
      exclusions: [{ operationId: 'op-1', date: '2026-12-03', amount: '12.5', currencyId: 'c-eur', reason: 'нет курса' }],
    };
    const data = buildSpendingPlanDetailViewModel({ loading: false, error: null, pacing }, { codeOf }).data!;
    const remaining = data.metrics.find((item) => item.key === 'remaining')!;
    expect(remaining).toMatchObject({ value: `${MINUS}120 USD`, tone: 'overspend', note: 'дефицит 120 USD' });
    expect(data.wallets.map((chip) => chip.label)).toEqual(['Карта', 'удалённый кошелёк']);
    expect(data.operationTypes).toEqual([{ key: 't-food', label: 'Быт / Еда · в архиве', muted: true }]);
    expect(data.typesWithSubtypes).toBe(true);
    expect(data.partial).toBe(true);
    expect(data.exclusions).toEqual([{ id: 'op-1', text: '3 дек · 12.5 EUR · нет курса' }]);
  });

  it('detail: a future plan has no fact metrics', () => {
    const pacing = { ...ORACLE_PACING, summary: summaryOf({ status: 'Future' }, { daysCompleted: 0, daysLeft: 20 }) };
    const keys = buildSpendingPlanDetailViewModel({ loading: false, error: null, pacing }, { codeOf }).data!.metrics.map((item) => item.key);
    expect(keys).toEqual(['amount', 'spent', 'remaining', 'daily']);
  });

  it('a plan finished early: the same period in the list and in the detail, no «today» row', () => {
    const summary = summaryOf({ status: 'Completed', finishedOn: '2026-12-06' }, { todayAverageLimit: null });
    const report = { asOf: '2026-12-07', items: [summary] };
    const row = buildSpendingPlansListViewModel({ loading: false, error: null, report }, codeOf).groups[0].rows[0];
    const data = buildSpendingPlanDetailViewModel({ loading: false, error: null, pacing: { ...ORACLE_PACING, summary } }, { codeOf }).data!;
    expect(row.periodText).toBe('2 дек – 6 дек 2026 · план до 21 дек');
    expect(data.periodText).toBe(row.periodText);
    expect(data.statusLabel).toBe('Завершён досрочно');
    expect(data.rows.some((day) => day.state === 'Current')).toBe(false);
    expect(data.charts.days.some((day) => day.state === 'Current')).toBe(false);
  });

  it('amounts are rounded to 2 decimals while the currency code is unknown', () => {
    const summary = summaryOf({ currencyId: 'c-unknown' }, { dailyLimit: '52.631578947368421052631578947', deviationToDate: '-0.0004' });
    const data = buildSpendingPlanDetailViewModel({ loading: false, error: null, pacing: { ...ORACLE_PACING, summary } }, { codeOf }).data!;
    expect(data.metrics.find((item) => item.key === 'daily')!.value).toBe('52.63');
    expect(data.metrics.find((item) => item.key === 'deviation')).toMatchObject({ value: '0.00', tone: 'zero' });
  });
});
