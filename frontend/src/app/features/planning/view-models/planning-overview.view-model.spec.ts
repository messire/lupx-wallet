import { describe, expect, it } from 'vitest';
import {
  FinancialPlan,
  FinancialPlanAmount,
  FinancialPlanCoverageReason,
  FinancialPlanCoverageStatus,
  FinancialPlanExclusion,
  FinancialPlanMetric,
  FinancialPlanMetricCoverage,
} from '../../../data-access/reporting/financial-plan.models';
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

function reason(overrides: Partial<FinancialPlanCoverageReason>): FinancialPlanCoverageReason {
  return { code: 'Other', kind: 'Problem', scope: 'Metric', text: '', exclusionIds: [], rateCurrencyId: null, planId: null, entryId: null, ...overrides };
}

function withCoverage(
  plan: FinancialPlan,
  changes: Partial<Record<FinancialPlanMetric, [FinancialPlanCoverageStatus, FinancialPlanCoverageReason[]]>>,
): FinancialPlanMetricCoverage[] {
  return plan.totals.coverage.map((entry) => {
    const change = changes[entry.metric];
    return change ? { ...entry, status: change[0], reasons: change[1].map((detail) => detail.text), details: change[1] } : entry;
  });
}

function accountExclusion(id: number, amount: string): FinancialPlanExclusion {
  return {
    id,
    reasonCode: 'RateMissing',
    rate: { fromCurrencyId: FIXTURE_EUR, toCurrencyId: FIXTURE_USD, basis: 'Latest', date: null },
    sourceType: 'Account',
    walletId: FIXTURE_WALLET,
    accountId: `a-${id}`,
    amount: { amount, currencyId: FIXTURE_EUR },
    valuationDate: '2026-12-06',
    reason: 'Нет курса EUR → USD',
    metrics: ['CashBalance', 'FreeBalance'],
  };
}

const amountOf = (amount: string): FinancialPlanAmount => ({
  amount: { amount, currencyId: FIXTURE_USD },
  convertedAmount: { amount, currencyId: FIXTURE_USD },
  valuationDate: '2026-12-06',
  rateBasis: 'Identity',
});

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

  it('#142: the current month without exclusions has no issues and no notes — an unknown reserve at the start is not a warning', () => {
    const plan = decemberFinancialPlan();
    plan.totals.balances.reservedStart = null;
    plan.totals.balances.freeStart = null;
    plan.totals.balances.reservedStartReason = reason({ code: 'ReserveHistoryNotStored', kind: 'Limitation', scope: 'Start', text: 'История резервов не хранится' });
    const vm = buildPlanningOverviewViewModel(source({ plan }));
    expect(vm.issues).toEqual([]);
    expect(vm.cards.flatMap((entry) => entry.notes)).toEqual([]);
    expect('warnings' in vm).toBe(false);
  });

  it('#142: no history — a null balance is «недоступно», never 0, with the limit said at the card and no issue', () => {
    const plan = decemberFinancialPlan();
    plan.timeframe = 'Past';
    plan.totals.balances.freeEnd = null;
    plan.totals.balances.reservedEnd = null;
    const noHistory = reason({ code: 'ReserveHistoryNotStored', kind: 'Limitation', text: 'История резервов не хранится' });
    plan.totals.coverage = withCoverage(plan, { ReservedBalance: ['Unavailable', [noHistory]], FreeBalance: ['Unavailable', [noHistory]] });
    const vm = buildPlanningOverviewViewModel(source({ plan }));
    expect(value(card(vm.cards, 'end'), 'free-end')?.text).toBe('недоступно');
    expect(card(vm.cards, 'end').notes).toEqual([{ key: 'note-0', text: 'Свободно: история резервов не хранится', tone: 'info' }]);
    expect(card(vm.cards, 'reserves').notes).toEqual([{ key: 'note-0', text: 'история резервов не хранится', tone: 'info' }]);
    expect(card(vm.cards, 'planned').notes).toEqual([]);
    expect(vm.issues).toEqual([]);
  });

  it('#142: one missing rate is one issue with the account, its amount and both metrics it leaves incomplete', () => {
    const plan = decemberFinancialPlan();
    plan.exclusions = [accountExclusion(1, '350')];
    const rate = reason({ code: 'RateMissing', kind: 'RateMissing', text: 'Счета без курса не учтены', exclusionIds: [1] });
    plan.totals.coverage = withCoverage(plan, { CashBalance: ['Partial', [rate]], FreeBalance: ['Partial', [rate]] });
    const vm = buildPlanningOverviewViewModel(source({ plan, wallets: [{ id: FIXTURE_WALLET, name: 'Deel' }] }));
    expect(vm.issues).toHaveLength(1);
    expect(vm.issues[0]).toMatchObject({
      key: `rate:${FIXTURE_EUR}:${FIXTURE_USD}:latest`,
      text: 'Нет курса EUR → USD',
      effects: ['Деньги на 31.12.2026', 'Свободно на 31.12.2026'],
      items: [{ label: 'Счёт «Deel · EUR»', text: '350 EUR', link: { path: '/wallets', query: { walletId: FIXTURE_WALLET } } }],
      rate: { fromCode: 'EUR', toCode: 'USD', date: null },
      status: null,
      busy: false,
    });
    // The last known rate: a refresh may bring it; no date is invented for the manual entry.
    expect(vm.issues[0].actions.map((action) => action.id)).toEqual(['refresh-rates', 'enter-rate']);
    expect(card(vm.cards, 'end').notes).toEqual([{ key: 'note-0', text: 'Деньги, Свободно: не учтено 350 EUR — нет курса EUR → USD', tone: 'warning' }]);
    expect(card(vm.cards, 'planned').notes).toEqual([]);
  });

  it('#142: two accounts without rates — every object and amount is listed; a historical rate has its date and no refresh', () => {
    const plan = decemberFinancialPlan();
    plan.exclusions = [
      accountExclusion(1, '350'),
      { ...accountExclusion(2, '90'), walletId: 'w-2', amount: { amount: '90', currencyId: FIXTURE_EUR } },
      {
        ...accountExclusion(3, '10'),
        amount: { amount: '10', currencyId: FIXTURE_USDT },
        valuationDate: '2026-11-30',
        rate: { fromCurrencyId: FIXTURE_USDT, toCurrencyId: FIXTURE_USD, basis: 'Historical', date: '2026-11-30' },
        metrics: ['CashBalance'],
      },
    ];
    plan.totals.coverage = withCoverage(plan, {
      CashBalance: [
        'Partial',
        [
          reason({ code: 'RateMissing', kind: 'RateMissing', text: 'Счета без курса не учтены', exclusionIds: [1, 2] }),
          reason({ code: 'RateMissing', kind: 'RateMissing', scope: 'Start', text: 'Остаток на начало без курса', exclusionIds: [3] }),
        ],
      ],
      FreeBalance: ['Partial', [reason({ code: 'RateMissing', kind: 'RateMissing', text: 'Счета без курса не учтены', exclusionIds: [1, 2] })]],
    });
    const vm = buildPlanningOverviewViewModel(source({ plan, wallets: [{ id: FIXTURE_WALLET, name: 'Deel' }, { id: 'w-2', name: 'Wise' }] }));
    expect(vm.issues.map((issue) => issue.text)).toEqual(['Нет курса EUR → USD', 'Нет курса USDT → USD на 30.11.2026']);
    expect(vm.issues[0].items.map((item) => `${item.label} — ${item.text}`)).toEqual(['Счёт «Deel · EUR» — 350 EUR', 'Счёт «Wise · EUR» — 90 EUR']);
    expect(vm.issues[1].effects).toEqual(['Деньги на начало']);
    expect(vm.issues[1].rate).toMatchObject({ date: '2026-11-30' });
    expect(vm.issues[1].actions.map((action) => action.id)).toEqual(['enter-rate']);
    // The start balance without a rate does not mark the reliable end-of-period values.
    expect(card(vm.cards, 'end').notes.map((note) => note.text)).toEqual(['Деньги, Свободно: не учтено сумм: 2 — нет курса EUR → USD']);
  });

  it('#142: a combination of reasons — a missing rate and a loan without a schedule are two issues, the derived reason is not a third', () => {
    const plan = decemberFinancialPlan();
    plan.exclusions = [
      {
        id: 1,
        reasonCode: 'RateMissing',
        rate: { fromCurrencyId: FIXTURE_EUR, toCurrencyId: FIXTURE_USD, basis: 'Latest', date: null },
        sourceType: 'PlannedOccurrence',
        plannedTransactionId: 'p-x',
        occurrenceDate: '2026-12-19',
        amount: { amount: '800', currencyId: FIXTURE_EUR },
        valuationDate: null,
        reason: 'Нет курса',
        metrics: ['Schedule', 'Forecast', 'CashBalance', 'FreeBalance'],
      },
    ];
    const rate = reason({ code: 'RateMissing', kind: 'RateMissing', text: 'Движения без курса: 1', exclusionIds: [1] });
    const loan = reason({ code: 'LoanUnscheduled', kind: 'Problem', text: 'Часть кредита без графика — не в прогнозе' });
    const derived = reason({ code: 'ForecastIncomplete', kind: 'Derived', text: 'Прогноз остатка неполный', exclusionIds: [1] });
    plan.totals.coverage = withCoverage(plan, {
      Schedule: ['Partial', [rate]],
      Forecast: ['Partial', [rate, loan]],
      CashBalance: ['Partial', [rate, loan, derived]],
      FreeBalance: ['Partial', [rate, loan, derived]],
    });
    plan.scheduled.undatedLoanObligations = [
      {
        loanId: 'l-2',
        loanName: 'Долг другу',
        unscheduled: amountOf('500'),
        unscheduledPaid: amountOf('0'),
        unscheduledRemaining: amountOf('500'),
        overpaid: amountOf('0'),
      },
    ];
    const vm = buildPlanningOverviewViewModel(source({ plan, plannedTransactions: [{ id: 'p-x', name: 'Аренда' }] }));
    expect(vm.issues.map((issue) => issue.text)).toEqual(['Нет курса EUR → USD', 'Часть кредита без графика — не в прогнозе']);
    expect(vm.issues[0].effects).toEqual(['Расписание', 'Прогноз', 'Деньги на 31.12.2026', 'Свободно на 31.12.2026']);
    expect(vm.issues[0].items[0]).toMatchObject({ label: 'Плановая операция «Аренда» · 19.12.2026', text: '800 EUR', link: { path: '/planning/plans', query: { planId: 'p-x' } } });
    expect(vm.issues[1]).toMatchObject({
      effects: ['Прогноз', 'Деньги на 31.12.2026', 'Свободно на 31.12.2026'],
      items: [{ label: 'Долг другу · без даты', text: 'осталось 500 USD' }],
      actions: [{ id: 'open:/obligations/loans', label: 'Кредиты', link: { path: '/obligations/loans', query: {} } }],
      rate: null,
    });
  });

  it('#142: the outcome of an attempt stays at the issue that is still there; a running command marks it busy', () => {
    const plan = decemberFinancialPlan();
    plan.exclusions = [accountExclusion(1, '350')];
    const key = `rate:${FIXTURE_EUR}:${FIXTURE_USD}:latest`;
    const failed = buildPlanningOverviewViewModel(source({ plan, issueState: { busyKey: null, feedback: { [key]: 'Курсы обновлены, курса EUR → USD в источнике нет', other: 'x' } } }));
    expect(failed.issues[0]).toMatchObject({ status: 'Курсы обновлены, курса EUR → USD в источнике нет', busy: false });
    // The exclusion names its metrics itself when no coverage reason refers to it.
    expect(failed.issues[0].effects).toEqual(['Деньги на 31.12.2026', 'Свободно на 31.12.2026']);
    expect(buildPlanningOverviewViewModel(source({ plan, issueState: { busyKey: key, feedback: {} } })).issues[0].busy).toBe(true);
    // Fixed: the reason is gone with the next answer, and so is its outcome.
    expect(buildPlanningOverviewViewModel(source({ issueState: { busyKey: null, feedback: { [key]: 'x' } } })).issues).toEqual([]);
  });

  it('#139: planned reserves are the plan item estimates in their own currency, the shortfall total stays negative', () => {
    const plan = decemberFinancialPlan();
    plan.totals.forecast.plannedReserveShortfall = { amount: '250', currencyId: FIXTURE_USD };
    plan.reserves.plannedReserves = [
      {
        reservePlanId: 'be-1',
        fundId: 'f-1',
        fundName: 'Отпуск',
        accountId: null,
        walletId: null,
        date: '2026-12-10',
        amount: { amount: { amount: '300', currencyId: FIXTURE_EUR }, convertedAmount: { amount: '330', currencyId: FIXTURE_USD }, valuationDate: '2026-12-06', rateBasis: 'Latest' },
        reserved: null,
        shortfall: null,
        status: 'Estimated',
        originalDate: '2026-12-10',
        strategy: 'PlanBudget',
        priority: 0,
      },
    ];
    const reserves = card(buildPlanningOverviewViewModel(source({ plan })).cards, 'reserves');
    expect(value(reserves, 'planned-reserve-shortfall')).toMatchObject({ text: '250 USD', negative: true });
    expect(reserves.details[0]).toMatchObject({
      label: 'Отпуск · 10.12.2026',
      text: '300 EUR · оценка',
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

  // ------------------------------------------------------------------------------------------------ #164 summary

  const metricOf = (vm: ReturnType<typeof buildPlanningOverviewViewModel>, id: string) => vm.summary!.metrics.find((entry) => entry.id === id)!;

  it('#164: four values in order — free now, net flow, free at the end, minimum of free funds with its date; collapsed by default', () => {
    const vm = buildPlanningOverviewViewModel(source());
    expect(vm.detailsOpen).toBe(false);
    expect(vm.cards).toHaveLength(8);
    expect(vm.summary!.metrics.map((entry) => [entry.id, entry.label, entry.dateText, entry.text])).toEqual([
      ['free-now', 'Свободно на дату расчёта', '06.12.2026', '1 200 USD'],
      ['net-flow', 'Чистый плановый поток', '01.12.2026 — 31.12.2026', '+2 185 USD'],
      ['free-end', 'Свободно на конец периода', '31.12.2026', '3 385 USD'],
      ['min-free', 'Минимум свободных средств', '27.12.2026', '-615 USD'],
    ]);
    expect(metricOf(vm, 'min-free').negative).toBe(true);
    expect(buildPlanningOverviewViewModel(source({ detailsOpen: true })).detailsOpen).toBe(true);
  });

  it('#164: the end of the period is the server value, never free now + net flow', () => {
    const plan = decemberFinancialPlan();
    plan.totals.balances.freeEnd = { amount: '2900', currencyId: FIXTURE_USD };
    expect(metricOf(buildPlanningOverviewViewModel(source({ plan })), 'free-end').text).toBe('2 900 USD');
  });

  it('#164: minimum of cash and of free funds differ — the summary shows min-free, the cash gap alert min-cash, each with its date', () => {
    const plan = decemberFinancialPlan();
    plan.totals.balances.minCash = { amount: { amount: '-615', currencyId: FIXTURE_USD }, date: '2026-12-27' };
    plan.totals.balances.minFree = { amount: { amount: '-1015', currencyId: FIXTURE_USD }, date: '2026-12-20' };
    plan.totals.balances.firstNegativeFreeDate = '2026-12-18';
    const vm = buildPlanningOverviewViewModel(source({ plan }));
    expect(metricOf(vm, 'min-free')).toMatchObject({ text: '-1 015 USD', dateText: '20.12.2026' });
    expect(vm.summary!.alerts.map((alert) => [alert.key, alert.label, alert.text])).toEqual([
      ['cash-gap', 'Кассовый разрыв', 'с 27.12.2026 · минимум денег -615 USD на 27.12.2026'],
      ['free-negative', 'Свободные уходят в минус', 'с 18.12.2026'],
    ]);
    expect(vm.summary!.alerts[0].link?.path).toBe('/planning/calendar');
  });

  it('#164: zero is «0 USD», no value is «недоступно» (never 0), no risks — no alerts', () => {
    const plan = decemberFinancialPlan();
    plan.totals.balances.freeEnd = null;
    plan.totals.balances.minFree = { amount: null, date: null };
    plan.totals.balances.minCash = { amount: { amount: '0', currencyId: FIXTURE_USD }, date: '2026-12-06' };
    plan.totals.balances.firstNegativeCashDate = null;
    plan.totals.balances.firstNegativeFreeDate = null;
    plan.position = { ...plan.position, free: { amount: '0', currencyId: FIXTURE_USD } };
    const vm = buildPlanningOverviewViewModel(source({ plan }));
    expect(metricOf(vm, 'free-now')).toMatchObject({ text: '0 USD', state: 'value', negative: false });
    expect(metricOf(vm, 'free-end')).toMatchObject({ text: 'недоступно', state: 'unavailable' });
    expect(metricOf(vm, 'min-free')).toMatchObject({ text: 'недоступно', state: 'unavailable', dateText: null });
    expect(vm.summary!.alerts).toEqual([]);
  });

  it('#164: an incomplete value keeps its amount and names the missing rate with the amount left out', () => {
    const plan = decemberFinancialPlan();
    const missing = reason({ code: 'RateMissing', kind: 'RateMissing', text: 'Счета без курса не учтены', exclusionIds: [1] });
    plan.totals.coverage = withCoverage(plan, { CashBalance: ['Partial', [missing]], FreeBalance: ['Partial', [missing]] });
    plan.exclusions = [accountExclusion(1, '350')];
    const vm = buildPlanningOverviewViewModel(source({ plan }));
    const freeEnd = metricOf(vm, 'free-end');
    expect(freeEnd.text).toBe('3 385 USD');
    expect(freeEnd.note).toMatchObject({ tone: 'warning' });
    expect(freeEnd.note!.text).toContain('350 EUR');
    expect(freeEnd.note!.text).toContain('нет курса EUR → USD');
    expect(metricOf(vm, 'net-flow').note).toBeNull();
  });

  it('#164: the shortfall of fund top-ups is a risk of the period (shown while collapsed)', () => {
    const plan = decemberFinancialPlan();
    plan.totals.forecast.plannedReserveShortfall = { amount: '150', currencyId: FIXTURE_USD };
    const alert = buildPlanningOverviewViewModel(source({ plan })).summary!.alerts.find((entry) => entry.key === 'reserve-shortfall');
    expect(alert).toMatchObject({ label: 'Дефицит · пополнения фондов', text: '150 USD' });
  });
});
