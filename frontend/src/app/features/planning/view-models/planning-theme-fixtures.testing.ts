import { PlanningCalendarViewModel } from './planning-calendar.view-model';
import { PlanningMatrixViewModel } from './planning-matrix.view-model';
import { PlanningOverviewViewModel } from './planning-overview.view-model';

/**
 * Representative view models of the planning slots added in issue #58 (`planning.overview`, `planning.matrix`, P3.8)
 * for the parametrized renderer contract (themes/theme-renderers.contract.spec.ts) and the theme specs, plus the
 * read-model fields of `planning.calendar` (day sums, subset, incomplete, totals error). Texts are server-like strings;
 * a renderer shows them as they are and never computes money.
 */

interface PlanningSlotFixture {
  readonly state: string;
  readonly vm: unknown;
  readonly intents: readonly string[];
}

const matrixLink = { path: '/planning/plan', query: { month: '2026-12' } };
const calendarLink = { path: '/planning/calendar', query: { month: '2026-12' } };

export const OVERVIEW_FIXTURE: PlanningOverviewViewModel = {
  panel: {
    month: '2026-12',
    isCurrentMonth: false,
    periods: [
      { value: 'month', label: 'Месяц', selected: true },
      { value: 3, label: '3 мес.', selected: false },
      { value: 6, label: '6 мес.', selected: false },
      { value: 12, label: '12 мес.', selected: false },
    ],
    periodText: '01.12.2026 — 31.12.2026',
    currencyId: null,
    currencies: [
      { value: 'c-usd', label: 'USD', selected: true },
      { value: 'c-eur', label: 'EUR', selected: false },
    ],
    currencyCode: 'USD',
    scopes: [
      { value: 'IncludedInTotal', label: 'В общей сумме', selected: true },
      { value: 'AllWallets', label: 'Все кошельки', selected: false },
      { value: 'Wallets', label: 'Выбранные', selected: false },
    ],
    scopeText: 'Кошельки «в общей сумме»',
    wallets: [
      { value: 'w-1', label: 'Карта', selected: false },
      { value: 'w-2', label: 'Наличные', selected: false },
    ],
    ratesText: 'Курсы на 06.12.2026',
  },
  status: 'ready',
  error: null,
  stale: false,
  empty: false,
  summary: {
    metrics: [
      { id: 'free-now', label: 'Свободно на дату расчёта', dateText: '06.12.2026', text: '1 500 USD', state: 'value', negative: false, note: null },
      { id: 'net-flow', label: 'Чистый плановый поток', dateText: '01.12.2026 — 31.12.2026', text: '+2 185 USD', state: 'value', negative: false, note: null },
      { id: 'free-end', label: 'Свободно на конец периода', dateText: '31.12.2026', text: '3 100 USD', state: 'value', negative: false, note: { key: 'free-end-note', text: 'не учтено 200 EUR — нет курса EUR → USD', tone: 'warning' } },
      { id: 'min-free', label: 'Минимум свободных средств', dateText: '18.12.2026', text: '-1 215 USD', state: 'value', negative: true, note: null },
    ],
    alerts: [
      { key: 'cash-gap', label: 'Кассовый разрыв', text: 'с 17.12.2026 · минимум денег -1 015 USD на 20.12.2026', link: { path: '/planning/calendar', query: { month: '2026-12' } } },
    ],
    detailsTitle: 'Расчёт и исполнение',
  },
  detailsOpen: true,
  cards: [
    {
      id: 'planned',
      title: 'Запланировано',
      notes: [],
      values: [
        { key: 'active-income', label: 'Доходы', text: '4 000 USD', negative: false, link: null },
        { key: 'active-expense', label: 'Расходы', text: '1 815 USD', negative: false, link: null },
      ],
      details: [{ key: 'cancelled-expense', label: 'Отменено расходов', text: '120 USD', negative: false, link: null }],
      link: { label: 'Финансовый план', target: matrixLink },
    },
    {
      id: 'end',
      title: 'На конец периода · 31.12.2026',
      notes: [{ key: 'note-0', text: 'Свободно: не учтено 200 EUR — нет курса EUR → USD', tone: 'warning' }],
      values: [{ key: 'net-flow', label: 'Чистый плановый поток', text: '+2 185 USD', negative: false, link: null }],
      details: [],
      link: null,
    },
    {
      id: 'gap',
      title: 'Минимум и кассовый разрыв',
      notes: [{ key: 'note-0', text: 'Свободно: история резервов не хранится', tone: 'info' }],
      values: [
        { key: 'min-cash', label: 'Минимум денег · 27.12.2026', text: '-615 USD', negative: true, link: null },
        { key: 'first-negative-cash', label: 'Кассовый разрыв', text: 'с 27.12.2026', negative: true, link: calendarLink },
      ],
      details: [{ key: 'reserve-shortfall', label: 'Отпуск', text: '300 EUR', negative: true, link: { path: '/funds', query: { fundId: 'f-1' } } }],
      link: { label: 'Календарь', target: calendarLink },
    },
  ],
  chart: {
    from: '2026-12-01',
    to: '2026-12-31',
    startDate: '2026-12-06',
    days: [
      { date: '2026-12-06', cash: '1200', free: '800', cashNegative: false },
      { date: '2026-12-15', cash: '2400', free: '1900', cashNegative: false },
      { date: '2026-12-27', cash: '-615', free: '-1015', cashNegative: true },
      { date: '2026-12-30', cash: '3385', free: '2985', cashNegative: false },
    ],
    negativePeriods: [{ from: '2026-12-27', to: '2026-12-29' }],
    minDate: '2026-12-27',
    firstNegativeDate: '2026-12-27',
    currencyCode: 'USD',
    minText: '-615 USD',
    startText: '1 200 USD',
    endText: '3 385 USD',
    summary: 'Деньги с 06.12.2026: 1 200 USD, минимум -615 USD 27.12.2026, на конец 3 385 USD.',
  },
  days: [
    { date: '2026-12-06', dateText: '06.12.2026', inflowText: '0 USD', outflowText: '0 USD', budgetText: '0 USD', reserveText: '0 USD', cashText: '1 200 USD', freeText: '800 USD', negative: false },
    { date: '2026-12-27', dateText: '27.12.2026', inflowText: '0 USD', outflowText: '1 500 USD', budgetText: '0 USD', reserveText: '0 USD', cashText: '-615 USD', freeText: '-1 015 USD', negative: true },
  ],
  issues: [
    {
      key: 'rate:c-eur:c-usd:latest',
      text: 'Нет курса EUR → USD',
      effects: ['Прогноз', 'Свободно на 31.12.2026'],
      items: [{ key: 'ex-1', label: 'Платёж по кредиту «Авто»', text: '200 EUR', link: { path: '/obligations/loans', query: { loanId: 'l-1' } } }],
      actions: [
        { id: 'refresh-rates', label: 'Обновить курсы', link: null },
        { id: 'enter-rate', label: 'Указать вручную', link: null },
      ],
      status: null,
      busy: false,
      rate: { fromCurrencyId: 'c-eur', toCurrencyId: 'c-usd', fromCode: 'EUR', toCode: 'USD', date: null },
    },
    {
      key: 'reason:LoanUnscheduled',
      text: 'Часть кредита без графика — не в прогнозе',
      effects: ['Прогноз'],
      items: [{ key: 'ul-1', label: 'Кредит у друга', text: '500 USD', link: { path: '/obligations/loans', query: { loanId: 'l-2' } } }],
      actions: [{ id: 'open:/obligations/loans', label: 'Кредиты', link: { path: '/obligations/loans', query: {} } }],
      status: null,
      busy: false,
      rate: null,
    },
  ],
  links: {
    matrix: matrixLink,
    calendar: calendarLink,
    wallets: { path: '/wallets', query: {} },
  },
};

export const MATRIX_FIXTURE: PlanningMatrixViewModel = {
  status: 'ready',
  errorMessage: null,
  refreshing: false,
  staleError: 'Не удалось обновить финансовый план',
  currencyCaption: 'Суммы в USD',
  mode: 'forecast',
  modes: [
    { id: 'actual', label: 'Факт' },
    { id: 'assigned', label: 'План' },
    { id: 'remaining', label: 'Осталось' },
    { id: 'forecast', label: 'Прогноз' },
  ],
  columns: [
    { month: '2026-12', label: 'Дек 2026', timeframeLabel: 'Сейчас', isCurrent: true, calendarLink },
    { month: '2027-01', label: 'Янв 2027', timeframeLabel: 'Прогноз', isCurrent: false, calendarLink: { path: '/planning/calendar', query: { month: '2027-01' } } },
  ],
  sections: [
    {
      key: 'income',
      title: 'Доходы',
      rows: [
        {
          key: 'income:salary',
          kind: 'group',
          label: 'Зарплата',
          expandable: true,
          expanded: true,
          link: null,
          cells: [
            { text: '4 000 USD', tone: 'positive', note: null },
            { text: '4 000 USD', tone: 'positive', note: null },
          ],
        },
        {
          key: 'income:salary:p-1',
          kind: 'detail',
          label: 'Аванс',
          expandable: false,
          expanded: false,
          link: { path: '/planning/plans', query: { planId: 'p-1' } },
          cells: [
            { text: '2 000 USD · 2 000 USD', tone: 'default', note: null },
            { text: '—', tone: 'muted', note: null },
          ],
        },
        { key: 'income:total', kind: 'total', label: 'Итого доходы', expandable: false, expanded: false, link: null, cells: [{ text: '4 000 USD', tone: 'positive', note: null }, { text: '4 000 USD', tone: 'positive', note: null }] },
      ],
    },
    {
      key: 'expense',
      title: 'Расходы',
      rows: [
        { key: 'expense:rent', kind: 'group', label: 'Аренда', expandable: true, expanded: false, link: null, cells: [{ text: '−1 500 USD', tone: 'negative', note: null }, { text: '−1 500 USD', tone: 'negative', note: null }] },
        { key: 'expense:overdue', kind: 'subtotal', label: 'в т. ч. просрочено', expandable: false, expanded: false, link: null, cells: [{ text: '800 USD', tone: 'negative', note: null }, { text: '—', tone: 'muted', note: null }] },
      ],
    },
    {
      key: 'cash',
      title: 'Деньги',
      rows: [
        { key: 'cash:min', kind: 'balance', label: 'Минимум', expandable: false, expanded: false, link: null, cells: [{ text: '-615 USD', tone: 'negative', note: '27 дек' }, { text: '1 200 USD', tone: 'default', note: '02 янв' }] },
      ],
    },
  ],
  noMovements: false,
  undated: [{ key: 'u-1', label: 'Кредит у друга', amountText: '500 USD', link: { path: '/obligations/loans', query: { loanId: 'l-2' } } }],
  incompleteNote: 'Нет курса EUR → USD — не учтено: 1 (Дек 2026)',
};

export const PLANNING_SLOT_FIXTURES: Readonly<Record<string, readonly PlanningSlotFixture[]>> = {
  'planning.overview': [
    { state: 'ready', vm: OVERVIEW_FIXTURE, intents: ['shift-month', 'current-month', 'period', 'scope'] },
    { state: 'stale', vm: { ...OVERVIEW_FIXTURE, stale: true }, intents: ['period'] },
    { state: 'empty, no chart', vm: { ...OVERVIEW_FIXTURE, empty: true, chart: null, days: [], issues: [] }, intents: ['period'] },
    { state: 'loading', vm: { ...OVERVIEW_FIXTURE, status: 'loading', cards: [], chart: null, days: [] }, intents: ['period'] },
    { state: 'error', vm: { ...OVERVIEW_FIXTURE, status: 'error', error: 'Нет связи с сервером', cards: [], chart: null, days: [] }, intents: ['retry'] },
  ],
  'planning.matrix': [
    { state: 'ready, stale error', vm: MATRIX_FIXTURE, intents: ['set-mode', 'toggle-row', 'retry'] },
    { state: 'refreshing, no movements', vm: { ...MATRIX_FIXTURE, refreshing: true, staleError: null, incompleteNote: null, noMovements: true, undated: [] }, intents: ['set-mode'] },
    { state: 'loading', vm: { ...MATRIX_FIXTURE, status: 'loading', columns: [], sections: [] }, intents: [] },
    { state: 'empty', vm: { ...MATRIX_FIXTURE, status: 'empty', columns: [], sections: [] }, intents: [] },
    { state: 'error', vm: { ...MATRIX_FIXTURE, status: 'error', errorMessage: 'Нет связи с сервером', columns: [], sections: [] }, intents: ['retry'] },
  ],
};

/** `planning.calendar` with the read-model fields: a plan subset, incomplete sums and the sums of a day. */
export function calendarWithReadModel(base: PlanningCalendarViewModel): PlanningCalendarViewModel {
  const weeks = base.weeks.map((week, w) =>
    week.map((day, d) => (w === 0 && d === 0 ? { ...day, amounts: { incomeText: '+4 000 USD', expenseText: '−1 500 USD', incomplete: true } } : day)),
  );
  return {
    ...base,
    weeks,
    totals: [{ currencyId: 'c-usd', currencyCode: 'USD', label: 'Осталось', scopeText: 'Кошельки «в общей сумме»', incomeText: '+4 000 USD', expenseText: '−1 815 USD', subsetLabel: 'План «Аренда»', incomplete: true }],
    totalsError: null,
  };
}

/** `planning.calendar` whose financial plan failed: no totals, intent `retry-totals`. */
export function calendarWithTotalsError(base: PlanningCalendarViewModel): PlanningCalendarViewModel {
  return { ...base, totals: [], totalsError: 'Не удалось загрузить итоги' };
}
