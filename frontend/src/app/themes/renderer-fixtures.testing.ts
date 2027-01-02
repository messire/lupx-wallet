import { ShellLayoutViewModel } from '../layout/shell/view-models/shell-layout.view-model';
import { DashboardForecastViewModel } from '../features/dashboard/view-models/dashboard-forecast.view-model';
import { DashboardFundsViewModel } from '../features/dashboard/view-models/dashboard-funds.view-model';
import { DashboardPaymentsViewModel } from '../features/dashboard/view-models/dashboard-payments.view-model';
import { DashboardPositionViewModel } from '../features/dashboard/view-models/dashboard-position.view-model';
import { DashboardWalletsViewModel } from '../features/dashboard/view-models/dashboard-wallets.view-model';
import { FundCardViewModel, FundsListViewModel } from '../features/funds/view-models/funds-list.view-model';
import { OperationJournalRowViewModel, OperationsJournalViewModel } from '../features/operations/view-models/operations-journal.view-model';
import { PlanningCalendarDayViewModel, PlanningCalendarViewModel } from '../features/planning/view-models/planning-calendar.view-model';
import { PlanningMatrixCellViewModel, PlanningMatrixViewModel } from '../features/planning/view-models/planning-matrix.view-model';
import { PlanningOverviewLine, PlanningOverviewViewModel } from '../features/planning/view-models/planning-overview.view-model';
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
const navDashboard = { path: '/dashboard', label: 'Обзор', icon: 'dashboard', group: 'daily' } as const;
const navWallets = { path: '/wallets', label: 'Кошельки', icon: 'wallet', group: 'daily' } as const;
const navFunds = { path: '/funds', label: 'Фонды', icon: 'fund', group: 'manage', match: ['/obligations'] } as const;
const navOperations = { path: '/operations', label: 'Операции', icon: 'arrows', group: 'daily' } as const;

export const shellLayoutVm = {
  mainNav: [navDashboard, navWallets, navFunds, navOperations],
  navGroups: [
    { id: 'daily', label: 'Повседневное', items: [navDashboard, navWallets, navOperations] },
    { id: 'manage', label: 'Управление', items: [navFunds] },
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
  today: '2026-11-30',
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
  currency: {
    options: [
      { value: 'USD', label: 'USD', selected: true, unavailableReason: null },
      { value: 'EUR', label: 'EUR', selected: false, unavailableReason: null },
      { value: 'RSD', label: 'RSD', selected: false, unavailableReason: null },
    ],
    unavailable: null,
  },
  links: { wallets: '/wallets', details: '/dashboard/liquidity' },
};

/** #138: the selected EUR has no rate — no numbers, the reason instead. */
export const positionCurrencyUnavailable: DashboardPositionViewModel = {
  ...position,
  amounts: null,
  currency: {
    options: [
      { value: 'USD', label: 'USD', selected: false, unavailableReason: null },
      { value: 'EUR', label: 'EUR', selected: true, unavailableReason: 'Нет курса USD → EUR' },
      { value: 'RSD', label: 'RSD', selected: false, unavailableReason: null },
    ],
    unavailable: { code: 'EUR', reason: 'Нет курса USD → EUR' },
  },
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
  kind: 'Goal',
  kindLabel: 'Накопление',
  overdue: false,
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
  positions: [
    { id: 'a-1', label: 'Карта · весь кошелёк', nominalText: '300.00 EUR', equivalentText: null, coveredText: '340.00 USD (295.65 EUR)', deficitText: '4.35 EUR', missingRates: [] },
    { id: 'a-2', label: 'Вклад · USD', nominalText: '110.00 USD', equivalentText: '100.00 EUR', coveredText: '110.00 USD', deficitText: null, missingRates: [] },
    { id: 'a-3', label: 'Наличные · GBP', nominalText: '50.00 GBP', equivalentText: null, coveredText: '50.00 GBP', deficitText: null, missingRates: [{ pairText: 'GBP → EUR', amountText: '50.00 GBP' }] },
  ],
  canSpend: true,
  canReserve: true,
  loanPayment: null,
};

const fundsList: FundsListViewModel = {
  funds: [
    fund,
    { ...fund, id: 'f-2', name: 'Ремонт', reached: true, progress: 100, percentText: '100', canReserve: false, deficitText: null, ratesNote: { text: 'Нет курса EUR', missing: true } },
    { ...fund, id: 'f-3', name: 'Кредит', kind: 'Unclassified', kindLabel: 'Тип не выбран', active: false, creditorName: 'Банк', canSpend: false, canReserve: false, loanPayment: { path: '/obligations/loans', query: { loanId: 'l-1' } } },
    { ...fund, id: 'f-4', name: 'Долг Ивану', kind: 'Debt', kindLabel: 'Долг', overdue: true, creditorName: 'Иван' },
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
  description: 'Guinness Draught',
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
    { ...operationRow, key: 'o-2', operationId: 'o-2', description: null, deleted: { title: 'Удалена 30.11' }, canEdit: false, canDelete: false, canRestore: true, actionsLabel: 'Действия с операцией: удалена' },
    { ...operationRow, key: 'c-1', operationId: 'c-1', description: null, kind: 'correction', system: { title: 'Системная корректировка' }, actionsLabel: null, canEdit: false, canDelete: false },
    { ...operationRow, key: 't-1', operationId: 't-1', description: null, kind: 'transfer', actionsLabel: null, canEdit: false, canDelete: false, amountDirection: 'neutral', transferLink: { path: '/operations/transfers', query: { transferId: 't-1' } } },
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
    { id: 't-1', date: '2026-11-24', groupStart: true, sourceWalletName: 'Карта', targetWalletName: 'Наличные', amountText: '302.50 USD → 276.00 EUR', rateText: '1 USD = 0.92 EUR · с комиссией 0.912397', feeText: 'Комиссия 2.50 USD', deleted: false, actionsLabel: 'Действия с переводом Карта → Наличные' },
    { id: 't-2', date: '2026-11-20', groupStart: true, sourceWalletName: 'Карта', targetWalletName: 'Вклад', amountText: '50.00 USD', rateText: null, feeText: null, deleted: true, actionsLabel: 'Действия с переводом Карта → Вклад' },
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
  totals: [{ currencyId: 'c-usd', currencyCode: 'USD', label: 'Осталось', scopeText: 'Кошельки «в общей сумме»', incomeText: '+0.00 USD', expenseText: '−225.00 USD' }],
  overdueCount: 2,
  overdueHint: '−800.00 USD',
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

/** The calendar from the financial plan read model: sums of days, a subset (plan filter), incomplete sums (P3.6). */
export const calendarReadModel: PlanningCalendarViewModel = {
  ...calendar,
  totals: [{ currencyId: 'c-usd', currencyCode: 'USD', label: 'Осталось', scopeText: 'Кошельки «в общей сумме»', incomeText: '+0.00 USD', expenseText: '−225.00 USD', subsetLabel: 'План «Аренда»', incomplete: true }],
  totalsError: null,
  weeks: [
    [
      day('2026-11-02', { tabStop: true, amounts: { incomeText: null, expenseText: '−200.00 USD', incomplete: false }, chips: [{ key: 'e-1', title: 'Закупка продуктов', kind: 'expense', attention: true, done: false, draggable: true, dragging: false }] }),
      day('2026-11-03', { amounts: { incomeText: '+1 250.00 USD', expenseText: '−25.00 USD', incomplete: true }, chips: [{ key: 'l-1', title: 'Ипотека', kind: 'loan', attention: false, done: false, draggable: false, dragging: false }] }),
      day('2026-11-04', { amounts: null }),
      day('2026-11-05'),
      day('2026-11-06'),
      day('2026-11-07'),
      day('2026-11-08', { inMonth: false }),
    ],
  ],
};

export const calendarList: PlanningCalendarViewModel = {
  ...calendarReadModel,
  view: 'list',
  dayGroups: [
    {
      date: '2026-11-02',
      title: '2 ноября, понедельник',
      isToday: true,
      events: [
        { key: 'e-1', kind: 'plan', title: 'Закупка продуктов', subtitle: 'Расход · Продукты · Карта', notes: ['Перенесено с 1 ноября'], amountText: '−200.00 USD', positive: false, statusLabel: 'Просрочено', statusTone: 'danger', actionsLabel: 'Действия: Закупка продуктов', loanLink: null, loanAmountLink: null },
        { key: 'l-1', kind: 'loan', title: 'Ипотека', subtitle: 'Платёж по кредиту', notes: [], amountText: '−25.00 USD', positive: false, statusLabel: 'К оплате', statusTone: 'warning', actionsLabel: null, loanLink: { label: 'К кредиту', path: '/obligations/loans', query: { loanId: 'loan-1' } }, loanAmountLink: { label: 'Изменить сумму платежа', path: '/obligations/loans', query: { loanId: 'loan-1', action: 'change-amount', position: '0' } } },
      ],
    },
  ],
};

const overviewLine = (key: string, label: string, text: string, negative = false, link: PlanningOverviewLine['link'] = null): PlanningOverviewLine => ({ key, label, text, negative, link });
const sharedQuery = { month: '2026-12' };

export const overviewFixture: PlanningOverviewViewModel = {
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
      notes: [{ key: 'note-0', text: 'не учтено 0.01 BTC — нет курса BTC → USD', tone: 'warning' }],
      values: [overviewLine('active-income', 'Доходы', '2 500.00 USD'), overviewLine('active-expense', 'Расходы', '1 815.00 USD')],
      details: [overviewLine('cancelled-expense', 'Отменено расходов', '100.00 USD')],
      link: { label: 'Финансовый план', target: { path: '/planning/plan', query: sharedQuery } },
    },
    {
      id: 'end',
      title: 'На конец периода · 31.12.2026',
      notes: [{ key: 'note-0', text: 'Деньги: история резервов не хранится', tone: 'info' }],
      values: [overviewLine('cash-end', 'Деньги', 'недоступно'), overviewLine('free-end', 'Свободно', '−300.00 USD', true)],
      details: [overviewLine('release-l-1-1', 'Возможно высвобождение · 20.12.2026', 'до 150.00 USD', false, { path: '/obligations/loans', query: { loanId: 'l-1' } })],
      link: null,
    },
    {
      id: 'gap',
      title: 'Минимум и кассовый разрыв',
      notes: [],
      values: [overviewLine('min-cash', 'Минимум денег · 09.12.2026', '−300.00 USD', true), overviewLine('first-negative-cash', 'Кассовый разрыв', 'с 05.12.2026', true, { path: '/planning/calendar', query: sharedQuery })],
      details: [],
      link: null,
    },
  ],
  chart: {
    from: '2026-12-01',
    to: '2026-12-31',
    startDate: '2026-12-06',
    days: [
      { date: '2026-12-06', cash: '1200.00', free: '900.00', cashNegative: false },
      { date: '2026-12-09', cash: '-300.00', free: '-600.00', cashNegative: true },
      { date: '2026-12-20', cash: '1700.00', free: '1400.00', cashNegative: false },
    ],
    negativePeriods: [{ from: '2026-12-09', to: '2026-12-19' }],
    minDate: '2026-12-09',
    firstNegativeDate: '2026-12-09',
    currencyCode: 'USD',
    minText: '−300.00 USD',
    startText: '1 200.00 USD',
    endText: '1 700.00 USD',
    summary: 'Деньги на конец дня с 06.12.2026 по 31.12.2026: сейчас 1 200.00 USD, минимум −300.00 USD, на конец 1 700.00 USD. Кассовый разрыв с 09.12.2026.',
  },
  days: [
    { date: '2026-12-09', dateText: '09.12.2026', inflowText: '0.00 USD', outflowText: '1 500.00 USD', budgetText: '0.00 USD', reserveText: '0.00 USD', cashText: '−300.00 USD', freeText: '−600.00 USD', negative: true },
    { date: '2026-12-20', dateText: '20.12.2026', inflowText: '2 000.00 USD', outflowText: '0.00 USD', budgetText: '0.00 USD', reserveText: '0.00 USD', cashText: '1 700.00 USD', freeText: '1 400.00 USD', negative: false },
  ],
  issues: [
    {
      key: 'rate:c-btc:c-usd:latest',
      text: 'Нет курса BTC → USD',
      effects: ['Расписание'],
      items: [{ key: 'exclusion-0', label: 'Плановая операция · 12.12.2026', text: '0.01 BTC', link: { path: '/planning/plans', query: { planId: 'p-9' } } }],
      actions: [
        { id: 'refresh-rates', label: 'Обновить курсы', link: null },
        { id: 'enter-rate', label: 'Указать вручную', link: null },
      ],
      status: null,
      busy: false,
      rate: { fromCurrencyId: 'c-btc', toCurrencyId: 'c-usd', fromCode: 'BTC', toCode: 'USD', date: null },
    },
    {
      key: 'reason:LoanUnscheduled',
      text: 'Часть кредита без графика — не в прогнозе',
      effects: ['Прогноз'],
      items: [{ key: 'undated-l-2', label: 'Долг другу · без даты', text: 'осталось 500.00 USD', link: { path: '/obligations/loans', query: { loanId: 'l-2' } } }],
      actions: [{ id: 'open:/obligations/loans', label: 'Кредиты', link: { path: '/obligations/loans', query: {} } }],
      status: null,
      busy: false,
      rate: null,
    },
  ],
  links: {
    matrix: { path: '/planning/plan', query: sharedQuery },
    calendar: { path: '/planning/calendar', query: sharedQuery },
    wallets: { path: '/wallets', query: {} },
  },
};

const cell = (text: string, tone: PlanningMatrixCellViewModel['tone'] = 'default', note: string | null = null): PlanningMatrixCellViewModel => ({ text, tone, note });

export const matrixFixture: PlanningMatrixViewModel = {
  status: 'ready',
  errorMessage: null,
  refreshing: false,
  staleError: null,
  currencyCaption: 'Суммы в USD',
  mode: 'forecast',
  modes: [
    { id: 'actual', label: 'Факт' },
    { id: 'assigned', label: 'План' },
    { id: 'remaining', label: 'Осталось' },
    { id: 'forecast', label: 'Прогноз' },
  ],
  columns: [
    { month: '2026-12', label: 'Дек 2026', timeframeLabel: 'Сейчас', isCurrent: true, calendarLink: { path: '/planning/calendar', query: { month: '2026-12' } } },
    { month: '2027-01', label: 'Янв 2027', timeframeLabel: 'Прогноз', isCurrent: false, calendarLink: { path: '/planning/calendar', query: { month: '2027-01' } } },
  ],
  sections: [
    {
      key: 'income',
      title: 'Доходы',
      rows: [
        { key: 'income:salary', kind: 'group', label: 'Зарплата', expandable: true, expanded: true, link: null, cells: [cell('2 500.00', 'positive'), cell('2 500.00', 'positive')] },
        { key: 'income:salary:p-1', kind: 'detail', label: 'Оклад', expandable: false, expanded: false, link: { path: '/planning/plans', query: { planId: 'p-1' } }, cells: [cell('1 250.00 · 1 250.00'), cell('—', 'muted')] },
        { key: 'income:total', kind: 'total', label: 'Итого доходов', expandable: false, expanded: false, link: null, cells: [cell('2 500.00', 'positive'), cell('2 500.00', 'positive')] },
      ],
    },
    {
      key: 'expense',
      title: 'Расходы',
      rows: [
        { key: 'expense:loan:l-1', kind: 'group', label: 'Ипотека', expandable: false, expanded: false, link: { path: '/obligations/loans', query: { loanId: 'l-1' } }, cells: [cell('−1 500.00', 'negative'), cell('−1 500.00', 'negative')] },
        { key: 'expense:overdue', kind: 'subtotal', label: 'в т. ч. просрочено', expandable: false, expanded: false, link: null, cells: [cell('−200.00', 'negative'), cell('—', 'muted')] },
      ],
    },
    {
      key: 'cash',
      title: 'Деньги',
      rows: [{ key: 'cash:min', kind: 'balance', label: 'Минимум', expandable: false, expanded: false, link: null, cells: [cell('−300.00', 'negative', '9 дек'), cell('1 200.00')] }],
    },
  ],
  noMovements: false,
  undated: [{ key: 'undated-l-2', label: 'Долг другу', amountText: '500.00 USD', link: { path: '/obligations/loans', query: { loanId: 'l-2' } } }],
  incompleteNote: 'Нет курса EUR → USD — не учтено: 1 (Дек 2026)',
};

/**
 * Slots of «Планирование» that come as a set (ADR-0017 §11, P3.8): a theme that restyles one of them restyles all of
 * them, so the section does not switch between a themed and the default look from tab to tab.
 */
export const PLANNING_SLOTS = ['planning.overview', 'planning.matrix', 'planning.calendar'] as const;

/**
 * Themes whose planning renderers are being brought to the read model in a parallel branch of P3.8: exempt from the
 * set rule and from the `retry-totals` intent of the calendar until it lands. The list must only shrink — a theme that
 * already has the whole set fails the spec until it is removed from here.
 */
export const PLANNING_PENDING: readonly string[] = [];

/** Fixtures by slot id: success with edge cases (negative, deficit, excluded, stale), loading, error, empty. */
export const SLOT_FIXTURES: Readonly<Record<string, readonly SlotFixture[]>> = {
  'shell.layout': [
    { state: 'closed', vm: shellLayoutVm, intents: ['toggle-menu'] },
    { state: 'add menu open', vm: { ...shellLayoutVm, openMenu: 'add' }, intents: ['add'] },
    { state: 'more menu open', vm: { ...shellLayoutVm, openMenu: 'more' }, intents: ['logout'] },
    { state: 'theme menu open', vm: { ...shellLayoutVm, openMenu: 'theme' }, intents: ['select-theme'] },
  ],
  'dashboard.position': [
    { state: 'deficit, excluded', vm: position, intents: ['select-currency'] },
    { state: 'stale', vm: { ...position, stale: true, amounts: { ...position.amounts!, freeNegative: false, composition: { kind: 'bar', freeShare: 60, reservedShare: 40 } } }, intents: ['select-currency'] },
    { state: 'zero', vm: { ...position, amounts: { ...position.amounts!, composition: { kind: 'zero', freeShare: 0, reservedShare: 0 } } }, intents: ['select-currency'] },
    { state: 'negative', vm: { ...position, amounts: { ...position.amounts!, composition: { kind: 'negative', freeShare: 0, reservedShare: 0 } } }, intents: ['select-currency'] },
    { state: 'currency unavailable', vm: positionCurrencyUnavailable, intents: ['select-currency'] },
    { state: 'converting', vm: { ...position, status: 'loading', amounts: null }, intents: ['select-currency'] },
    { state: 'loading', vm: { ...position, status: 'loading', amounts: null, currency: null }, intents: [] },
    { state: 'empty', vm: { ...position, status: 'empty', noWallets: true, amounts: null, currency: null }, intents: [] },
    { state: 'no-primary', vm: { ...position, status: 'no-primary', amounts: null, currency: null }, intents: [] },
    { state: 'error', vm: { ...position, status: 'error', error: 'Нет связи с сервером', amounts: null }, intents: ['retry', 'select-currency'] },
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
    { state: 'read-model', vm: calendarReadModel, intents: ['select-day'] },
    { state: 'totals-error', vm: { ...calendarReadModel, totals: [], totalsError: 'Не удалось загрузить итоги' }, intents: ['select-day', 'retry-totals'] },
    { state: 'list', vm: calendarList, intents: ['occurrence-actions'] },
  ],
  'planning.overview': [
    { state: 'ready', vm: overviewFixture, intents: ['shift-month', 'period', 'scope', 'issue'] },
    { state: 'stale', vm: { ...overviewFixture, stale: true }, intents: ['shift-month', 'period'] },
    { state: 'empty', vm: { ...overviewFixture, empty: true, cards: [], chart: null, days: [], issues: [] }, intents: ['shift-month'] },
    { state: 'loading', vm: { ...overviewFixture, status: 'loading', cards: [], chart: null, days: [], issues: [] }, intents: ['shift-month'] },
    { state: 'error', vm: { ...overviewFixture, status: 'error', error: 'Нет связи с сервером', cards: [], chart: null, days: [], issues: [] }, intents: ['retry'] },
  ],
  'planning.matrix': [
    { state: 'ready', vm: matrixFixture, intents: ['set-mode', 'toggle-row'] },
    { state: 'stale-error', vm: { ...matrixFixture, refreshing: true, staleError: 'Не удалось обновить' }, intents: ['set-mode', 'retry'] },
    { state: 'no-movements', vm: { ...matrixFixture, noMovements: true, undated: [], incompleteNote: null, sections: matrixFixture.sections.filter((section) => section.key === 'cash') }, intents: ['set-mode'] },
    { state: 'loading', vm: { ...matrixFixture, status: 'loading', columns: [], sections: [] }, intents: [] },
    { state: 'empty', vm: { ...matrixFixture, status: 'empty', columns: [], sections: [] }, intents: [] },
    { state: 'error', vm: { ...matrixFixture, status: 'error', errorMessage: 'Нет связи с сервером', columns: [], sections: [] }, intents: ['retry'] },
  ],
  'analytics.forecast': [
    { state: 'ready', vm: forecast, intents: ['horizon'] },
    { state: 'stale', vm: { ...forecast, stale: true }, intents: ['horizon'] },
    { state: 'loading', vm: { ...forecast, status: 'loading', data: null }, intents: ['horizon'] },
    { state: 'no-primary', vm: { ...forecast, status: 'no-primary', data: null }, intents: [] },
    { state: 'error', vm: { ...forecast, status: 'error', error: 'Нет связи с сервером', data: null }, intents: ['retry'] },
  ],
};
