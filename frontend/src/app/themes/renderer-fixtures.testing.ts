import { ShellLayoutViewModel } from '../layout/shell/view-models/shell-layout.view-model';
import { DashboardForecastViewModel } from '../features/dashboard/view-models/dashboard-forecast.view-model';
import { DashboardFundsViewModel } from '../features/dashboard/view-models/dashboard-funds.view-model';
import { DashboardPaymentsViewModel } from '../features/dashboard/view-models/dashboard-payments.view-model';
import { DashboardPositionViewModel } from '../features/dashboard/view-models/dashboard-position.view-model';
import { DashboardRecentViewModel } from '../features/dashboard/view-models/dashboard-recent.view-model';
import { DashboardWalletsViewModel } from '../features/dashboard/view-models/dashboard-wallets.view-model';
import { FundCardViewModel, FundsListViewModel } from '../features/funds/view-models/funds-list.view-model';
import { OperationJournalRowViewModel, OperationsJournalViewModel } from '../features/operations/view-models/operations-journal.view-model';
import { PlanningCalendarDayViewModel, PlanningCalendarViewModel } from '../features/planning/view-models/planning-calendar.view-model';
import { ForecastDataViewModel, ForecastViewModel } from '../features/reporting/view-models/analytics-forecast.view-model';
import { TransfersListViewModel } from '../features/transfers/view-models/transfers-list.view-model';
import { WalletCardViewModel, WalletsListViewModel } from '../features/wallets/view-models/wallets-list.view-model';

/**
 * Representative view models of every themable slot a theme overrides, in each state the slot contract names
 * (03-theme-system.md «Слоты: контракт»), for the parametrized renderer contract spec (review RECOMMENDED-5).
 * Texts are server-like strings; a theme renders them as they are.
 */

/** Wallet colour of the fixtures — must never become a text colour (ADR-0015 §6). */
export const FIXTURE_WALLET_HEX = '#2DE2F0';
export const FIXTURE_WALLET_RGB = 'rgb(45, 226, 240)';

export interface SlotFixture {
  /** State name for the test title. */
  readonly state: string;
  readonly vm: unknown;
  /** Intent types that clicking every enabled button of this state must produce (at least these). */
  readonly intents: readonly string[];
}

const usd = (amount: string) => ({ amount, currencyId: 'c-usd', currencyCode: 'USD' });
const block = { status: 'success' as const, error: null, stale: false, hasData: true };
const loading = { status: 'loading' as const, error: null, stale: false, hasData: false };
const failed = { status: 'error' as const, error: 'Нет связи с сервером', stale: false, hasData: false };

// `activePath` (the current section) is set as the shell owner fills it; the assertion keeps the fixture valid
// whether or not the contract version at hand declares it.
const shell = {
  mainNav: [
    { path: '/dashboard', label: 'Обзор', icon: 'dashboard' },
    { path: '/wallets', label: 'Кошельки', icon: 'wallet' },
    { path: '/funds', label: 'Фонды', icon: 'fund' },
    { path: '/operations', label: 'Операции', icon: 'arrows' },
  ],
  settingsNav: { path: '/settings', label: 'Настройки', icon: 'settings' },
  bottomNav: [
    { path: '/dashboard', label: 'Обзор', icon: 'dashboard' },
    { path: '/wallets', label: 'Кошельки', icon: 'wallet' },
  ],
  moreNav: [
    { path: '/funds', label: 'Фонды', icon: 'fund' },
    { path: '/operations', label: 'Операции', icon: 'arrows' },
  ],
  moreActive: false,
  activePath: '/dashboard',
  addActions: [{ label: 'Операция', hint: 'Доход или расход', path: '/operations', create: 'operation', icon: 'plus' }],
  themes: [
    {
      id: 'indigo-glass',
      label: 'Indigo Glass',
      description: 'Базовая',
      preview: { background: '#222', navigation: '#111', panel: '#333', accent: '#d3c6ff', free: '#8fddc3', reserve: '#9a8ad5', line: '#4a4f7d' },
    },
  ],
  currentThemeId: 'indigo-glass',
  currentThemeLabel: 'Indigo Glass',
  openMenu: null,
  collapsed: false,
} as ShellLayoutViewModel;

const position: DashboardPositionViewModel = {
  status: 'success',
  error: null,
  stale: false,
  noWallets: false,
  amounts: {
    currencyCode: 'USD',
    free: { integer: '−1 645', fraction: '.30', code: 'USD' },
    freeText: '−1 645.30 USD',
    freeNegative: true,
    actualText: '4 200.00 USD',
    reservedText: '5 845.30 USD',
    deficitText: '1 645.30 USD',
    composition: { kind: 'deficit', freeShare: 0, reservedShare: 100 },
    excluded: [{ id: 'w-9', name: 'Крипто', reason: 'нет курса' }],
    ratesAsOf: '30 ноября',
    rateSource: 'Frankfurter',
  },
  links: { wallets: '/wallets', details: '/dashboard/liquidity' },
};

const dashboardWallets: DashboardWalletsViewModel = {
  ...block,
  rows: [
    { id: 'w-1', name: 'Основная карта', currencyCode: 'USD', balanceText: '6 120.75 USD', negative: false, freeText: '2 920.75 USD', isPrimary: true, includeInTotal: true, excludedReason: null, hasExcludedAccounts: false },
    { id: 'w-2', name: 'Кредитка', currencyCode: 'EUR', balanceText: '−120.00 EUR', negative: true, freeText: null, isPrimary: false, includeInTotal: false, excludedReason: 'нет курса', hasExcludedAccounts: true },
  ],
  moreCount: 2,
  lookupRows: [],
  links: { wallets: '/wallets' },
};

const dashboardFunds: DashboardFundsViewModel = {
  ...block,
  rows: [
    { id: 'f-1', name: 'Отпуск', text: '1 800.00 из 3 000.00 EUR', isReached: false, percent: '60', width: 60, deficitText: '200.00 EUR' },
    { id: 'f-2', name: 'Ремонт', text: '500.00 из 500.00 USD', isReached: true, percent: '100', width: 100, deficitText: null },
  ],
  hasMore: true,
  links: { funds: '/funds' },
};

const forecastDays = [
  { date: '2026-12-01', netChange: usd('0.00'), expectedBalance: usd('1200.00'), isNegative: false, movements: [] },
  { date: '2026-12-05', netChange: usd('-1500.00'), expectedBalance: usd('-300.00'), isNegative: true, movements: [{ kind: 'PlannedExpense' as const, date: '2026-12-05', originalDate: '2026-12-05', isOverdue: false, amount: usd('-1500.00'), convertedAmount: usd('-1500.00') }] },
  { date: '2026-12-09', netChange: usd('0.00'), expectedBalance: usd('-300.00'), isNegative: true, movements: [] },
  { date: '2026-12-20', netChange: usd('2000.00'), expectedBalance: usd('1700.00'), isNegative: false, movements: [{ kind: 'PlannedIncome' as const, date: '2026-12-20', originalDate: '2026-12-20', isOverdue: false, amount: usd('2000.00'), convertedAmount: usd('2000.00') }] },
];

const dashboardForecast: DashboardForecastViewModel = {
  ...block,
  forecast: {
    endText: '1 700.00 USD',
    endNegative: false,
    freeEndText: '1 200.00 USD',
    freeEndNegative: false,
    toText: '31 дек.',
    minText: '−300.00 USD',
    minNegative: true,
    minDateText: '9 дек.',
    firstNegativeDateText: '5 дек.',
    incomplete: true,
    // The server minimum is the later of two equal lows: themes must mark exactly this date.
    chart: { days: forecastDays, from: '2026-12-01', to: '2026-12-31', negativePeriods: [{ from: '2026-12-05', to: '2026-12-19' }], currencyCode: 'USD', minBalanceDate: '2026-12-09', firstNegativeDate: '2026-12-05' },
  },
  links: { forecast: '/planning', planning: '/planning' },
};

const dashboardPayments: DashboardPaymentsViewModel = {
  ...block,
  summary: { totalText: '1 820.00 USD', countText: '2 ожидаемых платежа', overdueText: '320.00 USD', incomplete: false },
  rows: [
    { key: 'l-1', kind: 'loan', title: 'Ипотека', date: '2026-12-03', dateText: '3 дек.', isOverdue: true, amountText: '320.00 USD' },
    { key: 'p-1', kind: 'planned', title: 'Аренда', date: '2026-12-10', dateText: '10 дек.', isOverdue: false, amountText: '1 500.00 USD' },
  ],
  links: { calendar: '/planning/calendar' },
};

const dashboardRecent: DashboardRecentViewModel = {
  ...block,
  rows: [
    { id: 'o-1', title: 'Продукты', meta: 'Карта · 29 ноя.', amountText: '−64.20 USD', tone: 'negative' },
    { id: 't-1', title: 'Перевод', meta: 'Карта → Наличные', amountText: '300.00 USD', tone: 'neutral' },
  ],
  windowDays: 7,
  links: { operations: '/operations', transfers: '/operations/transfers' },
};

const wallet: WalletCardViewModel = {
  id: 'w-1',
  name: 'Основная карта',
  typeName: 'Карта',
  displayCurrencyCode: 'USD',
  icon: 'wallet',
  color: FIXTURE_WALLET_HEX,
  isPrimary: true,
  isArchived: false,
  includeInTotal: true,
  editing: false,
  selected: false,
  detailQueryParams: { wallet: 'w-1' },
  balanceText: '6 120.75 USD',
  balanceNegative: false,
  accounts: [
    { id: 'a-1', currencyCode: 'USD', archived: false, balanceText: '6 000.00 USD', negative: false },
    { id: 'a-2', currencyCode: 'EUR', archived: true, balanceText: '−10.00 EUR', negative: true },
  ],
  excludedAccountCodes: ['EUR'],
  funds: { freeText: '−2 920.75 USD', freeNegative: true, reservedText: '9 041.50 USD', deficitText: '2 920.75 USD' },
  menuOpen: false,
  drag: { draggable: true, source: false, dropTarget: false, dropBlocked: false },
};

const walletsList: WalletsListViewModel = {
  wallets: [wallet, { ...wallet, id: 'w-2', name: 'Архив', color: null, isPrimary: false, isArchived: true, includeInTotal: false, funds: null, drag: { draggable: false, source: false, dropTarget: false, dropBlocked: false } }],
  dragging: false,
};

const fund: FundCardViewModel = {
  id: 'f-1',
  name: 'Отпуск',
  active: true,
  reached: false,
  creditorName: null,
  link: null,
  reservedText: '1 800.00 EUR',
  toReserveText: '1 200.00 EUR',
  percentText: '60',
  progress: 60,
  targetText: '3 000.00 EUR',
  spending: { spentText: '0.00 EUR', remainingText: '3 000.00 EUR' },
  deficitText: '200.00 EUR',
  ratesNote: { text: 'Курс на 30 ноября', missing: false },
  canSpend: true,
  canReserve: true,
  loanPayment: null,
};

const fundsList: FundsListViewModel = {
  funds: [
    fund,
    { ...fund, id: 'f-2', name: 'Ремонт', reached: true, progress: 100, percentText: '100', canReserve: false, deficitText: null, ratesNote: { text: 'Нет курса EUR', missing: true } },
    { ...fund, id: 'f-3', name: 'Кредит', active: false, creditorName: 'Банк', canSpend: false, canReserve: false, loanPayment: { path: '/obligations/loans', query: { loanId: 'l-1' } } },
  ],
};

const operationRow: OperationJournalRowViewModel = {
  key: 'o-1',
  operationId: 'o-1',
  kind: 'operation',
  date: '2026-11-29',
  groupStart: true,
  typeLabel: 'Продукты',
  typeTone: 'neutral',
  note: 'Изменение на сумму',
  walletText: 'Основная карта',
  amountText: '−64.20 USD',
  amountDirection: 'expense',
  amountCategory: 'расход',
  partsText: null,
  system: null,
  deleted: null,
  actionsLabel: 'Действия с операцией: 2026-11-29, Продукты, −64.20 USD',
  canEdit: true,
  canDelete: true,
  canRestore: false,
  transferLink: null,
  historyLink: null,
};

const journal: OperationsJournalViewModel = {
  state: 'list',
  errorMessage: null,
  rows: [
    operationRow,
    { ...operationRow, key: 'o-2', operationId: 'o-2', deleted: { title: 'Удалена 30.11' }, canEdit: false, canDelete: false, canRestore: true, actionsLabel: 'Действия с операцией: удалена' },
    { ...operationRow, key: 'c-1', operationId: 'c-1', kind: 'correction', system: { title: 'Системная корректировка' }, actionsLabel: null, canEdit: false, canDelete: false },
    { ...operationRow, key: 't-1', operationId: 't-1', kind: 'transfer', actionsLabel: null, canEdit: false, canDelete: false, amountDirection: 'neutral', transferLink: { path: '/operations/transfers', query: { transferId: 't-1' } } },
  ],
  hasMore: true,
  loadingMore: false,
};

const transfers: TransfersListViewModel = {
  state: 'list',
  errorMessage: null,
  hasMore: true,
  loadingMore: false,
  rows: [
    { id: 't-1', date: '2026-11-24', groupStart: true, sourceWalletName: 'Карта', targetWalletName: 'Наличные', amountText: '300.00 USD', rateText: '1 USD = 0.92 EUR', deleted: false, actionsLabel: 'Действия с переводом Карта → Наличные' },
    { id: 't-2', date: '2026-11-20', groupStart: true, sourceWalletName: 'Карта', targetWalletName: 'Вклад', amountText: '50.00 USD', rateText: null, deleted: true, actionsLabel: 'Действия с переводом Карта → Вклад' },
  ],
};

const day = (date: string, extra: Partial<PlanningCalendarDayViewModel> = {}): PlanningCalendarDayViewModel => ({
  date,
  day: Number(date.slice(-2)),
  inMonth: true,
  isToday: false,
  selected: false,
  tabStop: false,
  dropTarget: false,
  ariaLabel: date,
  chips: [],
  moreCount: 0,
  ...extra,
});

const calendar: PlanningCalendarViewModel = {
  view: 'month',
  status: 'ready',
  errorMessage: null,
  refreshing: false,
  monthLabel: 'Ноябрь 2026',
  totals: [{ currencyId: 'c-usd', currencyCode: 'USD', incomeText: '+0.00 USD', expenseText: '−225.00 USD' }],
  overdueCount: 2,
  overdueHint: 'Исполните или пропустите эти наступления',
  loanPayments: { count: 1, openCount: 1 },
  loansError: null,
  overdueElsewhere: [],
  weekdays: ['пн', 'вт', 'ср', 'чт', 'пт', 'сб', 'вс'],
  weeks: [
    [
      day('2026-11-02', { tabStop: true, isToday: true, chips: [{ key: 'e-1', title: 'Закупка продуктов', kind: 'expense', attention: true, done: false, draggable: true, dragging: false }], moreCount: 1 }),
      day('2026-11-03', { chips: [{ key: 'l-1', title: 'Ипотека', kind: 'loan', attention: false, done: true, draggable: false, dragging: false }] }),
      day('2026-11-04'),
      day('2026-11-05'),
      day('2026-11-06'),
      day('2026-11-07'),
      day('2026-11-08', { inMonth: false }),
    ],
  ],
  selectedDay: null,
  drag: null,
  dayGroups: [],
  empty: null,
};

const forecastData: ForecastDataViewModel = {
  fromText: '01.12.2026',
  toText: '28.02.2027',
  horizonMonths: 3,
  start: { text: '1 200.00 USD', negative: false },
  end: { text: '1 700.00 USD', negative: false },
  min: { text: '−300.00 USD', negative: true },
  minDateText: '09.12.2026',
  firstNegativeDateText: '05.12.2026',
  negativePeriods: ['05.12.2026 — 19.12.2026'],
  excludedWallets: [{ walletId: 'w-9', text: 'Крипто — нет курса' }],
  missingRates: [{ currencyId: 'c-btc', text: 'BTC — нет курса' }],
  currencyCode: 'USD',
  ratesAsOfText: '30.11.2026',
  rateSource: 'Frankfurter',
  chart: { days: forecastDays, from: '2026-12-01', to: '2027-02-28', negativePeriods: [{ from: '2026-12-05', to: '2026-12-19' }], minBalanceDate: '2026-12-09', firstNegativeDate: '2026-12-05' },
  days: [
    {
      date: '2026-12-05',
      dateText: '05.12.2026',
      negative: true,
      netChange: { text: '−1 500.00 USD', negative: true },
      balanceText: '−300.00 USD',
      movements: [
        { title: 'Аренда', link: { path: '/planning/plans', query: { planId: 'p-1' } }, kindLabel: 'План', overdueSinceText: null, walletName: 'Карта', amount: { text: '−1 500.00 USD', negative: true }, originalAmountText: null },
      ],
    },
  ],
};

const forecast: ForecastViewModel = {
  horizons: [
    { value: 1, label: '1 мес.', selected: false },
    { value: 3, label: '3 мес.', selected: true },
    { value: 6, label: '6 мес.', selected: false },
    { value: 12, label: '12 мес.', selected: false },
  ],
  status: 'ready',
  error: null,
  stale: false,
  data: forecastData,
  links: { wallets: '/wallets', planning: '/planning' },
};

/** Fixtures by slot id: success with edge cases (negative, deficit, excluded, stale), loading, error, empty. */
export const SLOT_FIXTURES: Readonly<Record<string, readonly SlotFixture[]>> = {
  'shell.layout': [
    { state: 'closed', vm: shell, intents: ['toggle-menu'] },
    { state: 'add menu open', vm: { ...shell, openMenu: 'add' }, intents: ['add'] },
    { state: 'more menu open', vm: { ...shell, openMenu: 'more' }, intents: ['logout'] },
    { state: 'theme menu open', vm: { ...shell, openMenu: 'theme' }, intents: ['select-theme'] },
  ],
  'dashboard.position': [
    { state: 'deficit, excluded', vm: position, intents: [] },
    { state: 'stale', vm: { ...position, stale: true, amounts: { ...position.amounts!, freeNegative: false, composition: { kind: 'bar', freeShare: 60, reservedShare: 40 } } }, intents: [] },
    { state: 'zero', vm: { ...position, amounts: { ...position.amounts!, composition: { kind: 'zero', freeShare: 0, reservedShare: 0 } } }, intents: [] },
    { state: 'negative', vm: { ...position, amounts: { ...position.amounts!, composition: { kind: 'negative', freeShare: 0, reservedShare: 0 } } }, intents: [] },
    { state: 'loading', vm: { ...position, status: 'loading', amounts: null }, intents: [] },
    { state: 'empty', vm: { ...position, status: 'empty', noWallets: true, amounts: null }, intents: [] },
    { state: 'no-primary', vm: { ...position, status: 'no-primary', amounts: null }, intents: [] },
    { state: 'error', vm: { ...position, status: 'error', error: 'Нет связи с сервером', amounts: null }, intents: ['retry'] },
  ],
  'dashboard.wallets': [
    { state: 'success', vm: dashboardWallets, intents: [] },
    { state: 'stale', vm: { ...dashboardWallets, stale: true }, intents: [] },
    { state: 'no-primary lookup', vm: { ...dashboardWallets, status: 'no-primary', rows: [], lookupRows: [{ id: 'w-1', name: 'Карта', currencyCode: 'USD', balanceText: '10.00 USD', negative: false }] }, intents: [] },
    { state: 'loading', vm: { ...dashboardWallets, ...loading, rows: [] }, intents: [] },
    { state: 'empty', vm: { ...dashboardWallets, status: 'empty', hasData: false, rows: [], moreCount: 0 }, intents: [] },
    { state: 'error', vm: { ...dashboardWallets, ...failed, rows: [] }, intents: ['retry'] },
  ],
  'dashboard.funds': [
    { state: 'success', vm: dashboardFunds, intents: [] },
    { state: 'loading', vm: { ...dashboardFunds, ...loading, rows: [] }, intents: [] },
    { state: 'empty', vm: { ...dashboardFunds, status: 'empty', hasData: false, rows: [], hasMore: false }, intents: [] },
    { state: 'error', vm: { ...dashboardFunds, ...failed, rows: [] }, intents: ['retry'] },
  ],
  'dashboard.forecast': [
    { state: 'negative, incomplete', vm: dashboardForecast, intents: [] },
    { state: 'stale', vm: { ...dashboardForecast, stale: true }, intents: [] },
    { state: 'loading', vm: { ...dashboardForecast, ...loading, forecast: null }, intents: [] },
    { state: 'no-primary', vm: { ...dashboardForecast, status: 'no-primary', forecast: null }, intents: [] },
    { state: 'error', vm: { ...dashboardForecast, ...failed, forecast: null }, intents: ['retry'] },
  ],
  'dashboard.payments': [
    { state: 'success', vm: dashboardPayments, intents: [] },
    { state: 'loading', vm: { ...dashboardPayments, ...loading, summary: null, rows: [] }, intents: [] },
    { state: 'empty', vm: { ...dashboardPayments, status: 'empty', hasData: false, summary: null, rows: [] }, intents: [] },
    { state: 'error', vm: { ...dashboardPayments, ...failed, summary: null, rows: [] }, intents: ['retry'] },
  ],
  'dashboard.recent': [
    { state: 'success', vm: dashboardRecent, intents: [] },
    { state: 'loading', vm: { ...dashboardRecent, ...loading, rows: [] }, intents: [] },
    { state: 'empty', vm: { ...dashboardRecent, status: 'empty', hasData: false, rows: [] }, intents: [] },
    { state: 'error', vm: { ...dashboardRecent, ...failed, rows: [] }, intents: ['retry'] },
  ],
  'wallets.list': [
    { state: 'list', vm: walletsList, intents: ['menu'] },
    { state: 'dragging', vm: { wallets: [{ ...wallet, drag: { draggable: true, source: true, dropTarget: false, dropBlocked: false } }, { ...wallet, id: 'w-3', drag: { draggable: true, source: false, dropTarget: true, dropBlocked: false } }], dragging: true }, intents: ['menu'] },
  ],
  'funds.list': [{ state: 'list', vm: fundsList, intents: ['details', 'spend', 'reserve', 'more'] }],
  'operations.journal': [
    { state: 'list', vm: journal, intents: ['actions', 'load-more'] },
    { state: 'loading', vm: { ...journal, state: 'loading', rows: [] }, intents: [] },
    { state: 'error', vm: { ...journal, state: 'error', errorMessage: 'Нет связи с сервером', rows: [] }, intents: ['retry'] },
    { state: 'empty', vm: { ...journal, state: 'empty', rows: [], hasMore: false }, intents: [] },
    { state: 'empty-filtered', vm: { ...journal, state: 'empty-filtered', rows: [], hasMore: false }, intents: [] },
  ],
  'transfers.list': [
    { state: 'list', vm: transfers, intents: ['actions', 'load-more'] },
    { state: 'loading', vm: { ...transfers, state: 'loading', rows: [] }, intents: [] },
    { state: 'error', vm: { ...transfers, state: 'error', errorMessage: 'Нет связи с сервером', rows: [] }, intents: ['retry'] },
    { state: 'empty', vm: { ...transfers, state: 'empty', rows: [], hasMore: false }, intents: [] },
    { state: 'empty-filtered', vm: { ...transfers, state: 'empty-filtered', rows: [], hasMore: false }, intents: [] },
  ],
  'planning.calendar': [
    { state: 'month', vm: calendar, intents: ['select-day'] },
    { state: 'loading', vm: { ...calendar, status: 'loading', weeks: [] }, intents: [] },
    { state: 'error', vm: { ...calendar, status: 'error', errorMessage: 'Нет связи с сервером', weeks: [] }, intents: ['retry'] },
  ],
  'analytics.forecast': [
    { state: 'ready', vm: forecast, intents: ['horizon'] },
    { state: 'stale', vm: { ...forecast, stale: true }, intents: ['horizon'] },
    { state: 'loading', vm: { ...forecast, status: 'loading', data: null }, intents: ['horizon'] },
    { state: 'no-primary', vm: { ...forecast, status: 'no-primary', data: null }, intents: [] },
    { state: 'error', vm: { ...forecast, status: 'error', error: 'Нет связи с сервером', data: null }, intents: ['retry'] },
  ],
};
