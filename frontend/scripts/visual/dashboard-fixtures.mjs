// Deterministic API fixtures for visual before/after captures of the App Shell and the Dashboard
// (issue #21, docs/design/v2/visual-refinement-v2.1.md). Shaped like docs/api/openapi.yaml; used only by
// scripts/visual/capture.mjs through Playwright request interception — never shipped in the app bundle.
//
// Three states (issue #21 «Dashboard»):
//   empty  — no wallets, no primary wallet: reporting endpoints answer the body-less 404 of the backend;
//   sparse — one primary wallet, a few operations, nothing planned, no budget, no funds;
//   full   — multi-currency wallets, reserves, plans, loans, funds (goals and debts), budget, operations.

export const TODAY = '2026-11-30';

const CUR = {
  usd: { id: 'c-usd', code: 'USD', name: 'Доллар США' },
  eur: { id: 'c-eur', code: 'EUR', name: 'Евро' },
  rsd: { id: 'c-rsd', code: 'RSD', name: 'Сербский динар' },
};

const money = (amount, cur = CUR.usd) => ({ amount, currencyId: cur.id, currencyCode: cur.code });
const page = (data) => ({ data, pagination: { nextCursor: null, hasMore: false } });

/** GET /operation-behavior-kinds (ADR-0014 §2): computed, no ids. */
export const KINDS = [
  { code: 'Income', name: 'Доход' },
  { code: 'Expense', name: 'Расход' },
  { code: 'DeltaAdjustment', name: 'Корректировка' },
];

const TYPES = [
  { id: 'ot-salary', name: 'Зарплата', behaviorKind: 'Income', isActive: true },
  { id: 'ot-food', name: 'Продукты', behaviorKind: 'Expense', isActive: true },
  { id: 'ot-rent', name: 'Аренда квартиры', behaviorKind: 'Expense', isActive: true },
  { id: 'ot-transport', name: 'Транспорт', behaviorKind: 'Expense', isActive: true },
  { id: 'ot-cafe', name: 'Кафе и рестораны', behaviorKind: 'Expense', isActive: true },
  { id: 'ot-utilities', name: 'Коммунальные услуги', behaviorKind: 'Expense', isActive: true },
  { id: 'ot-internet', name: 'Интернет и связь', behaviorKind: 'Expense', isActive: true },
];

/** Wallet in the multi-account shape of the API (ADR-0012/0013): one account whose id is the wallet's. */
function wallet(id, name, cur, balance, extra = {}) {
  return withAccount({
    id,
    name,
    walletTypeId: 'wt-card',
    purposeDescription: null,
    currencyId: cur.id,
    initialBalance: money('0.00', cur),
    accountingStartDate: '2026-01-01',
    currentBalance: money(balance, cur),
    includeInTotal: true,
    isPrimary: false,
    isArchived: false,
    displayOrder: 0,
    color: null,
    icon: null,
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-11-29T00:00:00Z',
    ...extra,
  });
}

/** Adds the multi-account fields (display currency, the single account) derived from the legacy single-currency fields. */
export function withAccount(w) {
  return {
    ...w,
    displayCurrencyId: w.currencyId,
    balanceRatesAsOfDate: null,
    excludedAccountIds: [],
    accounts: [
      {
        id: w.id,
        walletId: w.id,
        currencyId: w.currencyId,
        initialBalance: w.initialBalance,
        currentBalance: w.currentBalance,
        accountingStartDate: w.accountingStartDate,
        hasHistory: true,
        isArchived: w.isArchived,
        createdAt: w.createdAt,
      },
    ],
  };
}

/** Behaviour of the fixture operation types (OperationType.behaviorKind) = the kind of the transaction they create. */
export const TYPE_BEHAVIOR = {
  'ot-salary': 'Income',
  'ot-freelance': 'Income',
  'ot-cashback': 'Income',
  'ot-adjust': 'DeltaAdjustment',
};

/**
 * An `Operation` of the API after issue #46 (ADR-0014): one financial transaction with postings on accounts. The
 * fixture wallets have one account whose id is the wallet id. `amount` is unsigned for an income/expense, signed for an
 * adjustment/correction, the debited amount for a transfer (`transfer` = { targetWalletId, targetAmount, rate }).
 * `spills` — an expense taken from several accounts (ADR-0012 §2): { amount (unsigned), cur, rate, isManualRate }; the
 * `Main` posting then holds the rest of `amount` in the operation's own currency.
 */
export function operationRecord({ id, kind, typeId = null, amount, date, walletId = 'w-main', cur = CUR.usd, statedBalance = null, transfer = null, deleted = null, spills = [] }) {
  const value = Number(amount);
  const signed = kind === 'Expense' || kind === 'Transfer' ? -Math.abs(value) : kind === 'Income' ? Math.abs(value) : value;
  const posting = (role, wallet, money_, extra = {}) => ({ role, walletId: wallet, accountId: wallet, amount: money_, coveredAmount: null, rate: null, isManualRate: false, ...extra });
  const spilled = spills.reduce((sum, spill) => sum + Number(spill.amount) * Number(spill.rate), 0);
  const main = spills.length ? -(Math.abs(value) - spilled) : signed;
  const postings = [posting(kind === 'Transfer' ? 'TransferSource' : 'Main', walletId, money(main.toFixed(2), cur))];
  for (const spill of spills) {
    postings.push(posting('Spill', walletId, money((-Number(spill.amount)).toFixed(2), spill.cur), { rate: spill.rate, isManualRate: !!spill.isManualRate }));
  }
  if (transfer) {
    postings.push(posting('TransferTarget', transfer.targetWalletId, transfer.targetAmount, { rate: transfer.rate ?? '1' }));
  }
  return {
    id,
    kind,
    walletId,
    accountId: walletId,
    postings,
    operationTypeId: kind === 'Transfer' || kind === 'StatedBalanceCorrection' ? null : typeId,
    amount: money((kind === 'DeltaAdjustment' || kind === 'StatedBalanceCorrection' ? value : Math.abs(value)).toFixed(2), cur),
    operationDate: date,
    adjustmentMode: kind === 'DeltaAdjustment' ? 'Delta' : null,
    statedBalance: kind === 'StatedBalanceCorrection' ? statedBalance : null,
    transfer: transfer
      ? { targetWalletId: transfer.targetWalletId, targetAccountId: transfer.targetWalletId, targetAmount: transfer.targetAmount, rate: transfer.rate ?? '1', isManualRate: false }
      : null,
    isDeleted: !!deleted,
    deletedAt: deleted,
    createdAt: `${date}T10:00:00Z`,
    updatedAt: `${date}T10:00:00Z`,
  };
}

function operation(id, typeId, amount, date, walletId = 'w-main', cur = CUR.usd) {
  return operationRecord({ id, kind: TYPE_BEHAVIOR[typeId] ?? 'Expense', typeId, amount, date, walletId, cur });
}

function addDays(iso, days) {
  const d = new Date(`${iso}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + days);
  return d.toISOString().slice(0, 10);
}

/** 31 days of the expected balance from a start balance and signed movements by date. */
function forecast(start, movementsByDate, assumptions = []) {
  let balance = Number(start);
  let min = balance;
  let minDate = TODAY;
  const days = [];
  for (let i = 0; i <= 30; i++) {
    const date = addDays(TODAY, i);
    const moves = movementsByDate[date] ?? [];
    const net = moves.reduce((sum, m) => sum + m.amount, 0);
    balance += net;
    if (balance < min) {
      min = balance;
      minDate = date;
    }
    days.push({
      date,
      netChange: money(net.toFixed(2)),
      expectedBalance: money(balance.toFixed(2)),
      isNegative: balance < 0,
      movements: moves.map((m) => ({
        kind: m.amount < 0 ? 'PlannedExpense' : 'PlannedIncome',
        date,
        originalDate: date,
        isOverdue: false,
        amount: money(m.amount.toFixed(2)),
        convertedAmount: money(m.amount.toFixed(2)),
      })),
    });
  }
  return {
    from: TODAY,
    to: addDays(TODAY, 30),
    horizonMonths: 1,
    startBalance: money(Number(start).toFixed(2)),
    endBalance: money(balance.toFixed(2)),
    minBalance: money(min.toFixed(2)),
    minBalanceDate: minDate,
    firstNegativeDate: null,
    negativePeriods: [],
    days,
    ratesAsOfDate: TODAY,
    rateSource: 'Frankfurter',
    rates: [],
    assumptions,
    excludedWallets: [],
    missingRates: [],
  };
}

const NO_PRIMARY = { status: 404 };

// ------------------------------------------------------------------ empty: no wallets at all

const empty = {
  '/wallets': page([]),
  '/reporting/free-funds': NO_PRIMARY,
  '/reporting/upcoming-payments': NO_PRIMARY,
  '/reporting/debts-summary': NO_PRIMARY,
  '/reporting/cash-flow-forecast': NO_PRIMARY,
  '/budgets': page([]),
  '/funds': page([]),
  '/operations': page([]),
};

// ------------------------------------------------------------------ sparse: one wallet, little data

const sparseWallet = wallet('w-main', 'Основная карта', CUR.usd, '1240.50', { isPrimary: true });
const sparse = {
  '/wallets': page([sparseWallet]),
  '/reporting/free-funds': {
    actualAmount: money('1240.50'),
    reservedAmount: money('0.00'),
    freeAmount: money('1240.50'),
    deficitAmount: money('0.00'),
    ratesAsOfDate: TODAY,
    rateSource: 'Frankfurter',
    rates: [],
    excludedWallets: [],
    wallets: [
      {
        walletId: 'w-main',
        currencyId: CUR.usd.id,
        includeInTotal: true,
        isPrimary: true,
        balance: money('1240.50'),
        reserved: money('0.00'),
        free: money('1240.50'),
        deficit: money('0.00'),
      },
    ],
  },
  '/reporting/upcoming-payments': {
    from: TODAY,
    to: addDays(TODAY, 30),
    totalAmount: money('0.00'),
    overdueAmount: money('0.00'),
    ratesAsOfDate: TODAY,
    rateSource: 'Frankfurter',
    rates: [],
    missingRates: [],
    items: [],
  },
  '/reporting/debts-summary': {
    totalLoanRemainingAmount: money('0.00'),
    loanCount: 0,
    loans: [],
    ratesAsOfDate: TODAY,
    rateSource: 'Frankfurter',
    rates: [],
    missingRates: [],
  },
  '/reporting/cash-flow-forecast': forecast('1240.50', {}),
  '/budgets': page([]),
  '/funds': page([]),
  '/operations': page([
    operation('o-1', 'ot-food', '32.40', '2026-11-28'),
    operation('o-2', 'ot-salary', '1500.00', '2026-11-25'),
  ]),
};

// ------------------------------------------------------------------ full: every block with data

const fullWallets = [
  wallet('w-main', 'Основная карта', CUR.usd, '6120.75', { isPrimary: true, displayOrder: 0 }),
  wallet('w-eur', 'Сбережения в евро', CUR.eur, '4200.00', { displayOrder: 1 }),
  wallet('w-rsd', 'Наличные динары', CUR.rsd, '38500.00', { displayOrder: 2 }),
  wallet('w-cash', 'Наличные доллары', CUR.usd, '640.00', { displayOrder: 3 }),
  wallet('w-old', 'Брокерский счёт', CUR.usd, '2100.00', { displayOrder: 4, includeInTotal: false }),
];

const walletFunds = (w, reserved) => {
  const cur = Object.values(CUR).find((c) => c.id === w.currencyId);
  const balance = Number(w.currentBalance.amount);
  return {
    walletId: w.id,
    currencyId: w.currencyId,
    includeInTotal: w.includeInTotal,
    isPrimary: w.isPrimary,
    balance: money(balance.toFixed(2), cur),
    reserved: money(reserved.toFixed(2), cur),
    free: money((balance - reserved).toFixed(2), cur),
    deficit: money('0.00', cur),
  };
};

const fullFunds = [
  {
    id: 'f-1',
    name: 'Отпуск летом',
    currencyId: CUR.usd.id,
    targetAmount: money('3000.00'),
    reserved: money('1800.00'),
    progress: '0.6',
    spent: money('0.00'),
    remaining: money('3000.00'),
    toReserve: money('1200.00'),
    isReached: false,
    deficit: money('0.00'),
    status: 'Active',
    hasAllocationHistory: true,
    hasSpendings: false,
    spendings: [],
    allocations: [],
    createdAt: '2026-06-01T00:00:00Z',
    updatedAt: '2026-11-20T00:00:00Z',
  },
  {
    id: 'f-2',
    name: 'Резервный фонд',
    currencyId: CUR.usd.id,
    targetAmount: money('6000.00'),
    reserved: money('2600.00'),
    progress: '0.4333333333',
    spent: money('0.00'),
    remaining: money('6000.00'),
    toReserve: money('3400.00'),
    isReached: false,
    deficit: money('0.00'),
    status: 'Active',
    hasAllocationHistory: true,
    hasSpendings: false,
    spendings: [],
    allocations: [],
    createdAt: '2026-03-01T00:00:00Z',
    updatedAt: '2026-11-20T00:00:00Z',
  },
  {
    id: 'f-3',
    name: 'Ремонт машины',
    currencyId: CUR.usd.id,
    targetAmount: money('1200.00'),
    reserved: money('800.00'),
    progress: '0.6666666667',
    spent: money('0.00'),
    remaining: money('1200.00'),
    toReserve: money('400.00'),
    isReached: false,
    deficit: money('150.00'),
    status: 'Active',
    hasAllocationHistory: true,
    hasSpendings: false,
    spendings: [],
    allocations: [],
    createdAt: '2026-09-01T00:00:00Z',
    updatedAt: '2026-11-20T00:00:00Z',
  },
];

const full = {
  '/wallets': page(fullWallets),
  '/reporting/free-funds': {
    actualAmount: money('12845.30'),
    reservedAmount: money('5200.00'),
    freeAmount: money('7645.30'),
    deficitAmount: money('0.00'),
    ratesAsOfDate: TODAY,
    rateSource: 'Frankfurter',
    rates: [],
    excludedWallets: [],
    wallets: [
      walletFunds(fullWallets[0], 3200),
      walletFunds(fullWallets[1], 1800),
      walletFunds(fullWallets[2], 0),
      walletFunds(fullWallets[3], 200),
      walletFunds(fullWallets[4], 0),
    ],
  },
  '/reporting/upcoming-payments': {
    from: TODAY,
    to: addDays(TODAY, 30),
    totalAmount: money('2395.00'),
    overdueAmount: money('85.00'),
    ratesAsOfDate: TODAY,
    rateSource: 'Frankfurter',
    rates: [],
    missingRates: [],
    items: [
      { kind: 'PlannedExpense', date: '2026-11-27', isOverdue: true, amount: money('85.00'), convertedAmount: money('85.00'), operationTypeId: 'ot-internet' },
      { kind: 'PlannedExpense', date: '2026-12-01', isOverdue: false, amount: money('1200.00'), convertedAmount: money('1200.00'), operationTypeId: 'ot-rent' },
      { kind: 'PlannedExpense', date: '2026-12-05', isOverdue: false, amount: money('160.00'), convertedAmount: money('160.00'), operationTypeId: 'ot-utilities' },
      {
        kind: 'LoanPayment',
        date: '2026-12-15',
        isOverdue: false,
        amount: money('450.00'),
        convertedAmount: money('450.00'),
        loanId: 'l-1',
        loanName: 'Автокредит',
        creditorName: 'Банк Интеза',
        scheduleItemStatus: 'Expected',
      },
      { kind: 'PlannedExpense', date: '2026-12-20', isOverdue: false, amount: money('500.00', CUR.eur), convertedAmount: money('500.00'), operationTypeId: 'ot-transport' },
    ],
  },
  '/reporting/debts-summary': {
    totalLoanRemainingAmount: money('8400.00'),
    loanCount: 1,
    loans: [],
    ratesAsOfDate: TODAY,
    rateSource: 'Frankfurter',
    rates: [],
    missingRates: [],
  },
  '/reporting/cash-flow-forecast': forecast(
    '7645.30',
    {
      '2026-11-30': [{ amount: -85 }],
      '2026-12-01': [{ amount: -1200 }],
      '2026-12-05': [{ amount: -160 }, { amount: 4500 }],
      '2026-12-10': [{ amount: -620 }],
      '2026-12-15': [{ amount: -450 }],
      '2026-12-20': [{ amount: -540 }],
      '2026-12-25': [{ amount: -300 }],
    },
  ),
  '/budgets': page([
    { id: 'b-usd', month: '2026-11', currencyId: CUR.usd.id, limits: [], createdAt: '2026-11-01T00:00:00Z', updatedAt: '2026-11-01T00:00:00Z' },
    { id: 'b-eur', month: '2026-11', currencyId: CUR.eur.id, limits: [], createdAt: '2026-11-01T00:00:00Z', updatedAt: '2026-11-01T00:00:00Z' },
  ]),
  '/budgets/b-usd/execution': {
    budgetId: 'b-usd',
    month: '2026-11',
    currencyId: CUR.usd.id,
    categories: [
      { expenseCategoryId: 'bc-1', name: 'Продукты', isActive: true, limit: '600.00', actual: '512.40', remaining: '87.60', isOverspent: false },
      { expenseCategoryId: 'bc-2', name: 'Кафе и рестораны', isActive: true, limit: '200.00', actual: '236.10', remaining: '-36.10', isOverspent: true },
      { expenseCategoryId: 'bc-3', name: 'Транспорт', isActive: true, limit: '150.00', actual: '94.00', remaining: '56.00', isOverspent: false },
      { expenseCategoryId: 'bc-4', name: 'Коммунальные услуги', isActive: true, limit: '180.00', actual: '160.00', remaining: '20.00', isOverspent: false },
      { expenseCategoryId: 'bc-5', name: 'Подписки', isActive: true, limit: '40.00', actual: '27.00', remaining: '13.00', isOverspent: false },
    ],
    unbudgeted: { actual: '145.30' },
    totals: { limit: '1170.00', budgetedActual: '1029.50', remaining: '140.50', actual: '1174.80' },
    rateSource: 'Frankfurter',
    appliedRates: [],
    excludedOperations: [],
  },
  '/funds': page(fullFunds),
  '/operations': page([
    operation('o-1', 'ot-food', '64.20', '2026-11-29'),
    operation('o-2', 'ot-cafe', '38.50', '2026-11-29', 'w-eur', CUR.eur),
    operation('o-3', 'ot-transport', '1200.00', '2026-11-28', 'w-rsd', CUR.rsd),
    operation('o-4', 'ot-salary', '4500.00', '2026-11-27'),
    operation('o-5', 'ot-utilities', '160.00', '2026-11-26'),
    operation('o-6', 'ot-food', '41.90', '2026-11-25'),
  ]),
};

const common = {
  '/currencies': page(Object.values(CUR)),
  '/operation-types': page(TYPES),
  '/operation-behavior-kinds': KINDS,
};

export const STATES = { empty, sparse, full };

/** Response for an API path (without the /api/v1 prefix) in a state; undefined — not covered by the fixtures. */
export function fixtureFor(state, path) {
  const table = { ...common, ...STATES[state] };
  return table[path];
}
