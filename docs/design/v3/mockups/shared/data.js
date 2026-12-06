// Shared deterministic mock data for UI v3 theme mockups (issue #53, stage A).
// Every theme mockup renders THE SAME data: themes differ in presentation only, never in numbers.
// Values imitate what the backend returns (docs/api/openapi.yaml); the mockups never compute money.
// "Today" = 2026-11-30, primary currency USD, accounts in USD / EUR / RSD.
window.LW_DATA = {
  today: '2026-11-30',
  todayLabel: '30 ноября 2026',
  primaryCurrency: 'USD',

  // Main navigation, in the app's order (frontend/src/app/layout/shell).
  nav: [
    { id: 'dashboard', label: 'Обзор', icon: 'home' },
    { id: 'wallets', label: 'Кошельки', icon: 'wallet' },
    { id: 'operations', label: 'Операции', icon: 'list', tabs: ['Операции', 'Переводы'] },
    { id: 'planning', label: 'Планирование', icon: 'calendar', tabs: ['Календарь и планы', 'Бюджеты'] },
    { id: 'obligations', label: 'Кредиты', icon: 'bank', tabs: ['Кредиты', 'Кредиторы'] },
    { id: 'funds', label: 'Фонды', icon: 'target' },
    { id: 'analytics', label: 'Аналитика', icon: 'chart', tabs: ['Прогноз', 'История баланса', 'Сумма на дату'] },
    { id: 'settings', label: 'Настройки', icon: 'gear', tabs: ['Оформление', 'Справочники', 'Курсы валют', 'Аудит'] },
  ],
  // Mobile bottom nav: 4 items + «Ещё» (the rest).
  mobileNav: ['dashboard', 'wallets', 'operations', 'planning'],

  // Dashboard «Финансовое положение» (server values, converted to USD by the backend).
  summary: {
    total: { amount: 18452.37, currency: 'USD', label: 'Всего на счетах' },
    free: { amount: 13130.12, currency: 'USD', label: 'Свободно' },
    reserved: { amount: 5322.25, currency: 'USD', label: 'Зарезервировано в фондах' },
    loansLeft: { amount: 7340.0, currency: 'USD', label: 'Остаток кредитов' },
    forecastMin: { amount: 9814.6, currency: 'USD', date: '2026-12-21', label: 'Минимум по прогнозу' },
    monthIncome: { amount: 5200.0, currency: 'USD' },
    monthExpense: { amount: 3187.44, currency: 'USD' },
    incomplete: false,
    ratesAsOf: '30.11.2026',
  },

  // Accounts (wallets). color = user's stable HEX, never changed by a theme (some are pastel on purpose).
  wallets: [
    { id: 'w-main', name: 'Основная карта', type: 'Карта', currency: 'USD', balance: 8420.55, free: 5120.55, reserved: 3300.0, color: '#7c6cf2', isPrimary: true, includeInTotal: true, archived: false },
    { id: 'w-eur', name: 'Евро-счёт', type: 'Банковский счёт', currency: 'EUR', balance: 4210.0, free: 2310.0, reserved: 1900.0, color: '#4fc3a1', isPrimary: false, includeInTotal: true, archived: false },
    { id: 'w-rsd', name: 'Динары', type: 'Карта', currency: 'RSD', balance: 186500.0, free: 160500.0, reserved: 26000.0, color: '#f4d58d', isPrimary: false, includeInTotal: true, archived: false },
    { id: 'w-cash', name: 'Наличные', type: 'Наличные', currency: 'USD', balance: 640.0, free: 640.0, reserved: 0, color: '#ffd1dc', isPrimary: false, includeInTotal: true, archived: false },
    { id: 'w-save', name: 'Накопительный', type: 'Вклад', currency: 'USD', balance: 2650.0, free: 2650.0, reserved: 0, color: '#2f6fed', isPrimary: false, includeInTotal: true, archived: false },
    { id: 'w-old', name: 'Старая карта', type: 'Карта', currency: 'USD', balance: 0, free: 0, reserved: 0, color: '#9aa0a6', isPrimary: false, includeInTotal: false, archived: true },
  ],

  // Wallet detail (opened for w-main): balance history sparkline (30 days) and last movements.
  walletDetail: {
    walletId: 'w-main',
    history: [7210, 7180, 7090, 7090, 7040, 9640, 9590, 9420, 9380, 9300, 9260, 9100, 9060, 8990, 8950, 8880, 8840, 8790, 8700, 8690, 8640, 8600, 8560, 8540, 8510, 8490, 8470, 8450, 8430, 8420.55],
    accountingStart: '01.01.2026',
    initialBalance: 1200.0,
  },

  // Operations journal (most recent first). kind: income | expense | adjustment.
  operations: [
    { id: 'o1', date: '30.11', kind: 'expense', type: 'Продукты', wallet: 'Основная карта', amount: -84.3, currency: 'USD', note: 'Maxi' },
    { id: 'o2', date: '29.11', kind: 'expense', type: 'Кафе и рестораны', wallet: 'Динары', amount: -3400, currency: 'RSD', note: '' },
    { id: 'o3', date: '28.11', kind: 'income', type: 'Зарплата', wallet: 'Основная карта', amount: 5200.0, currency: 'USD', note: 'Ноябрь' },
    { id: 'o4', date: '27.11', kind: 'expense', type: 'Транспорт', wallet: 'Динары', amount: -1200, currency: 'RSD', note: 'Такси' },
    { id: 'o5', date: '26.11', kind: 'expense', type: 'Интернет и связь', wallet: 'Основная карта', amount: -35.0, currency: 'USD', note: '' },
    { id: 'o6', date: '25.11', kind: 'adjustment', type: 'Корректировка', wallet: 'Наличные', amount: -12.5, currency: 'USD', note: 'Итоговый баланс 640.00' },
    { id: 'o7', date: '24.11', kind: 'expense', type: 'Аренда квартиры', wallet: 'Евро-счёт', amount: -850.0, currency: 'EUR', note: 'Декабрь' },
    { id: 'o8', date: '22.11', kind: 'expense', type: 'Коммунальные услуги', wallet: 'Динары', amount: -9800, currency: 'RSD', note: '' },
    { id: 'o9', date: '21.11', kind: 'income', type: 'Подработка', wallet: 'Евро-счёт', amount: 640.0, currency: 'EUR', note: 'Проект' },
    { id: 'o10', date: '20.11', kind: 'expense', type: 'Продукты', wallet: 'Динары', amount: -5600, currency: 'RSD', note: '' },
  ],
  operationsFilter: { period: 'Ноябрь 2026', wallet: 'Все кошельки', type: 'Все типы', totals: { income: 5840.0, expense: 2304.18, currency: 'USD' } },

  transfers: [
    { id: 't1', date: '29.11', from: 'Основная карта', to: 'Накопительный', amount: 500.0, currency: 'USD', received: 500.0, receivedCurrency: 'USD' },
    { id: 't2', date: '27.11', from: 'Евро-счёт', to: 'Динары', amount: 200.0, currency: 'EUR', received: 23410, receivedCurrency: 'RSD' },
    { id: 't3', date: '20.11', from: 'Основная карта', to: 'Наличные', amount: 300.0, currency: 'USD', received: 300.0, receivedCurrency: 'USD' },
    { id: 't4', date: '12.11', from: 'Основная карта', to: 'Евро-счёт', amount: 1000.0, currency: 'USD', received: 946.97, receivedCurrency: 'EUR' },
  ],

  // Funds: goals and debts (debt = fund, ADR-0010 В13). reserved/target/spent are server values;
  // remaining («до цели»), toReserve, progress (% = min(1, (spent + reserved) / target)) and isReached come from the backend too. status: active | reached | closed.
  // «Цель достигнута» = server isReached (spent ≥ target), NOT reserve coverage (toReserve = 0).
  // A milestone effect is allowed ONLY for a confirmed transition (f-laptop: the spending that reached the target was just saved).
  funds: [
    { id: 'f-trip', progress: 63, toReserve: 1100, isReached: false, name: 'Отпуск в Черногории', kind: 'goal', currency: 'EUR', target: 3000, reserved: 1900, spent: 0, remaining: 1100, due: '01.06.2027', status: 'active', sources: ['Евро-счёт'] },
    { id: 'f-cushion', progress: 33, toReserve: 6700, isReached: false, name: 'Подушка безопасности', kind: 'goal', currency: 'USD', target: 10000, reserved: 3300, spent: 0, remaining: 6700, due: null, status: 'active', sources: ['Основная карта'] },
    { id: 'f-laptop', progress: 100, toReserve: 0, isReached: true, name: 'Новый ноутбук', kind: 'goal', currency: 'USD', target: 1200, reserved: 0, spent: 1200, remaining: 0, due: '15.12.2026', status: 'reached', sources: ['Накопительный'], milestone: true },
    { id: 'f-anna', progress: 100, toReserve: 0, isReached: false, name: 'Долг Анне', kind: 'debt', currency: 'RSD', target: 40000, reserved: 26000, spent: 14000, remaining: 0, due: '20.12.2026', status: 'active', sources: ['Динары'], note: 'Резерв 26 000 из 26 000 необходимых' },
    { id: 'f-car', progress: 100, toReserve: 0, isReached: true, name: 'Ремонт машины', kind: 'goal', currency: 'USD', target: 800, reserved: 0, spent: 800, remaining: 0, due: null, status: 'closed', sources: [] },
  ],

  // Planning: month calendar (Dec 2026) with planned operations; overdue ones are flagged.
  planning: {
    month: 'Декабрь 2026',
    firstWeekday: 2, // 1 Dec 2026 is Tuesday (Mon=1)
    daysInMonth: 31,
    plans: [
      { day: 1, title: 'Аренда квартиры', amount: -850, currency: 'EUR', wallet: 'Евро-счёт', kind: 'expense', recurring: 'ежемесячно' },
      { day: 3, title: 'Интернет и связь', amount: -35, currency: 'USD', wallet: 'Основная карта', kind: 'expense', recurring: 'ежемесячно' },
      { day: 5, title: 'Платёж по кредиту', amount: -420, currency: 'USD', wallet: 'Основная карта', kind: 'loan', recurring: 'по графику' },
      { day: 10, title: 'Коммунальные услуги', amount: -9800, currency: 'RSD', wallet: 'Динары', kind: 'expense', recurring: 'ежемесячно' },
      { day: 15, title: 'Подарки к праздникам', amount: -600, currency: 'USD', wallet: 'Основная карта', kind: 'expense', recurring: null },
      { day: 20, title: 'Вернуть долг Анне', amount: -26000, currency: 'RSD', wallet: 'Динары', kind: 'fund', recurring: null },
      { day: 28, title: 'Зарплата', amount: 5200, currency: 'USD', wallet: 'Основная карта', kind: 'income', recurring: 'ежемесячно' },
    ],
    overdue: [{ date: '27.11', title: 'Страховка', amount: -120, currency: 'USD', wallet: 'Основная карта' }],
  },

  budgets: {
    month: 'Ноябрь 2026',
    currency: 'USD',
    total: { limit: 2400, spent: 1864.2 },
    categories: [
      { name: 'Продукты', limit: 600, spent: 512.4 },
      { name: 'Кафе и рестораны', limit: 250, spent: 281.9, over: true },
      { name: 'Транспорт', limit: 150, spent: 96.0 },
      { name: 'Дом', limit: 1200, spent: 973.9 },
      { name: 'Развлечения', limit: 200, spent: 0 },
    ],
    outside: 142.0,
  },

  loans: [
    { id: 'l1', name: 'Автокредит', creditor: 'Banca Intesa', currency: 'USD', left: 7340.0, nextPayment: 420.0, nextDate: '05.12.2026', paid: 12, total: 30 },
  ],

  // Analytics: 31-day forecast of the total balance (USD), with planned movements.
  forecast: {
    from: '30.11.2026', to: '30.12.2026',
    start: 18452.37, end: 14720.4, min: 9814.6, minDate: '21.12',
    series: [18452, 17460, 17460, 17005, 17005, 16585, 16585, 16585, 16585, 16585, 16496, 16496, 16496, 16496, 16496, 15896, 15896, 15896, 15896, 15896, 15896, 9814.6, 9814.6, 9814.6, 9814.6, 9814.6, 9814.6, 9814.6, 9814.6, 15014.6, 14720.4],
    assumptions: ['Курсы на 30.11.2026 (Frankfurter)', 'Просроченный план «Страховка» учтён сегодняшним днём'],
  },
  balanceHistory: {
    months: ['Июн', 'Июл', 'Авг', 'Сен', 'Окт', 'Ноя'],
    values: [12100, 13350, 12890, 14720, 16010, 18452],
  },

  // Operation form fields (the standard «Новая операция» drawer).
  operationForm: {
    title: 'Новая операция',
    fields: [
      { label: 'Вид', value: 'Расход', type: 'segmented', options: ['Расход', 'Доход', 'Корректировка'] },
      { label: 'Кошелёк', value: 'Основная карта · USD', type: 'select' },
      { label: 'Тип операции', value: 'Продукты', type: 'select', hint: '+ добавить новый' },
      { label: 'Сумма', value: '84.30', type: 'money', suffix: 'USD' },
      { label: 'Дата', value: '30.11.2026', type: 'date' },
      { label: 'Комментарий', value: 'Maxi', type: 'text' },
    ],
    error: null,
    actions: ['Сохранить', 'Отмена'],
  },

  // States that every theme must cover (shown in the «states» mockup screen).
  states: {
    loading: 'Загрузка…',
    empty: { title: 'Операций пока нет', action: 'Добавить операцию' },
    error: { title: 'Не удалось загрузить данные', action: 'Повторить' },
    partial: 'Сумма неполная: нет курса RSD→USD на 30.11.2026',
    warning: 'Просрочен план «Страховка» от 27.11',
  },
};

// Money formatting shared by all mockups: amounts are shown exactly, with the currency code.
window.LW_FMT = {
  money(amount, currency, opts = {}) {
    const digits = currency === 'RSD' ? 0 : 2;
    const abs = Math.abs(amount).toLocaleString('ru-RU', { minimumFractionDigits: digits, maximumFractionDigits: digits });
    const sign = amount < 0 ? '−' : opts.signed && amount > 0 ? '+' : '';
    return `${sign}${abs} ${currency}`;
  },
  pct(part, whole) {
    return whole ? Math.min(100, Math.round((part / whole) * 100)) : 0;
  },
};
