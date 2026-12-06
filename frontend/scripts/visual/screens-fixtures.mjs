// Deterministic API fixtures for visual before/after captures of every screen (issue #21, stage B).
// Shaped like docs/api/openapi.yaml and the frontend data-access models; used only by
// scripts/visual/capture-screens.mjs through Playwright request interception — never shipped in the app bundle.
//
// Two states:
//   full  — multi-currency wallets (USD/EUR/RSD, one archived), operations, transfers, plans, budgets,
//           a loan with a schedule, funds (goals and debts), forecast, balance history, audit, rates;
//   empty — no user data: no wallets (reporting answers the body-less 404 of "no primary wallet"),
//           no operations/plans/budgets/loans/funds; dictionaries (currencies, types) still exist.
//
// The Dashboard reporting blocks (free funds) and ids (w-main, w-eur, …) are taken from dashboard-fixtures.mjs.

import { KINDS, STATES as DASHBOARD, TODAY, TYPE_BEHAVIOR, operationRecord, withAccount } from './dashboard-fixtures.mjs';

export { TODAY };

// ------------------------------------------------------------------ helpers

const CUR = {
  usd: { id: 'c-usd', code: 'USD', name: 'Доллар США' },
  eur: { id: 'c-eur', code: 'EUR', name: 'Евро' },
  rsd: { id: 'c-rsd', code: 'RSD', name: 'Сербский динар' },
};
const curById = (id) => Object.values(CUR).find((c) => c.id === id) ?? CUR.usd;
const money = (amount, cur = CUR.usd) => ({ amount: Number(amount).toFixed(2), currencyId: cur.id, currencyCode: cur.code });
const page = (data) => ({ data, pagination: { nextCursor: null, hasMore: false } });
const NOT_FOUND = { status: 404 };
/** Rough rates to USD for converted amounts in reports. */
const TO_USD = { 'c-usd': 1, 'c-eur': 1.056, 'c-rsd': 0.00902 };

function addDays(iso, days) {
  const d = new Date(`${iso}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + days);
  return d.toISOString().slice(0, 10);
}
function addMonths(iso, months) {
  const [y, m, day] = iso.split('-').map(Number);
  const target = new Date(Date.UTC(y, m - 1 + months, 1));
  const last = new Date(Date.UTC(target.getUTCFullYear(), target.getUTCMonth() + 1, 0)).getUTCDate();
  target.setUTCDate(Math.min(day, last));
  return target.toISOString().slice(0, 10);
}
/** Deterministic pseudo-random in [0, 1) from a string. */
function noise(key) {
  let h = 2166136261;
  for (const ch of key) h = Math.imul(h ^ ch.charCodeAt(0), 16777619);
  return ((h >>> 0) % 10000) / 10000;
}

// ------------------------------------------------------------------ dictionaries (both states)

const TYPES = [
  { id: 'ot-salary', name: 'Зарплата', behaviorKind: 'Income', isActive: true },
  { id: 'ot-freelance', name: 'Фриланс', behaviorKind: 'Income', isActive: true },
  { id: 'ot-cashback', name: 'Кэшбэк', behaviorKind: 'Income', isActive: true },
  { id: 'ot-food', name: 'Продукты', behaviorKind: 'Expense', isActive: true },
  { id: 'ot-rent', name: 'Аренда квартиры', behaviorKind: 'Expense', isActive: true },
  { id: 'ot-transport', name: 'Транспорт', behaviorKind: 'Expense', isActive: true },
  { id: 'ot-cafe', name: 'Кафе и рестораны', behaviorKind: 'Expense', isActive: true },
  { id: 'ot-utilities', name: 'Коммунальные услуги', behaviorKind: 'Expense', isActive: true },
  { id: 'ot-internet', name: 'Интернет и связь', behaviorKind: 'Expense', isActive: true },
  { id: 'ot-subscriptions', name: 'Подписки', behaviorKind: 'Expense', isActive: true },
  { id: 'ot-loan', name: 'Платёж по кредиту', behaviorKind: 'Expense', isActive: true },
  { id: 'ot-gifts', name: 'Подарки', behaviorKind: 'Expense', isActive: false },
  { id: 'ot-transfer', name: 'Перевод между кошельками', behaviorKind: 'Transfer', isActive: false },
  { id: 'ot-adjust', name: 'Корректировка баланса', behaviorKind: 'DeltaAdjustment', isActive: true },
];

const WALLET_TYPES = [
  { id: 'wt-card', name: 'Банковская карта', isActive: true },
  { id: 'wt-cash', name: 'Наличные', isActive: true },
  { id: 'wt-savings', name: 'Сберегательный счёт', isActive: true },
  { id: 'wt-broker', name: 'Брокерский счёт', isActive: true },
  { id: 'wt-ewallet', name: 'Электронный кошелёк', isActive: false },
];

const AVAILABLE_CURRENCIES = [
  { code: 'USD', name: 'Доллар США', isActive: true },
  { code: 'EUR', name: 'Евро', isActive: true },
  { code: 'RSD', name: 'Сербский динар', isActive: true },
  { code: 'GBP', name: 'Фунт стерлингов', isActive: false },
  { code: 'CHF', name: 'Швейцарский франк', isActive: false },
  { code: 'HUF', name: 'Венгерский форинт', isActive: false },
  { code: 'PLN', name: 'Польский злотый', isActive: false },
  { code: 'TRY', name: 'Турецкая лира', isActive: false },
];

const typesFiltered = (q) =>
  page(
    TYPES.filter((t) => (q.get('includeInactive') === 'true' || t.isActive) && (!q.get('behaviorKind') || t.behaviorKind === q.get('behaviorKind'))),
  );
const walletTypesFiltered = (q) => page(WALLET_TYPES.filter((t) => q.get('includeInactive') === 'true' || t.isActive));

// ------------------------------------------------------------------ full: wallets

const WALLET_META = {
  'w-main': { walletTypeId: 'wt-card', purposeDescription: 'Зарплатная карта, ежедневные расходы', color: '#5b6cff', icon: 'card' },
  'w-eur': { walletTypeId: 'wt-savings', purposeDescription: 'Подушка в евро', color: '#2fb380', icon: 'piggy' },
  'w-rsd': { walletTypeId: 'wt-cash', purposeDescription: null, color: '#f0a020', icon: 'cash' },
  'w-cash': { walletTypeId: 'wt-cash', purposeDescription: null, color: null, icon: null },
  'w-old': { walletTypeId: 'wt-broker', purposeDescription: 'Долгосрочные инвестиции, не входит в общую сумму', color: '#8a5cf6', icon: null },
};
const ACTIVE_WALLETS = DASHBOARD.full['/wallets'].data.map((w) => ({ ...w, ...(WALLET_META[w.id] ?? {}) }));
const ARCHIVED_WALLET = withAccount({
  ...ACTIVE_WALLETS[2],
  id: 'w-arch',
  name: 'Старая карта Raiffeisen',
  walletTypeId: 'wt-card',
  purposeDescription: null,
  currencyId: CUR.rsd.id,
  initialBalance: money('15000', CUR.rsd),
  accountingStartDate: '2025-03-01',
  currentBalance: money('0', CUR.rsd),
  isArchived: true,
  displayOrder: 5,
  color: null,
  icon: null,
  updatedAt: '2026-06-30T00:00:00Z',
});
const ALL_WALLETS = [...ACTIVE_WALLETS, ARCHIVED_WALLET];
const walletById = (id) => ALL_WALLETS.find((w) => w.id === id);

// ------------------------------------------------------------------ full: operations and transfers

function op(id, typeId, amount, date, walletId = 'w-main', extra = {}) {
  const cur = curById(walletById(walletId).currencyId);
  const kind = extra.kind ?? (typeId ? TYPE_BEHAVIOR[typeId] ?? 'Expense' : 'StatedBalanceCorrection');
  return operationRecord({ id, kind, typeId, amount, date, walletId, cur, statedBalance: extra.statedBalance ?? null, deleted: extra.deletedAt ?? null, spills: extra.spills ?? [] });
}

/** Target amount of a transfer between wallets of different currencies, at the fixture rates. */
function converted(amount, fromCur, toCur) {
  return fromCur.id === toCur.id ? Number(amount) : (Number(amount) * TO_USD[fromCur.id]) / TO_USD[toCur.id];
}

const TRANSFERS = [
  { id: 't-1', from: 'w-main', to: 'w-cash', amount: '300', date: '2026-11-24' },
  { id: 't-2', from: 'w-main', to: 'w-old', amount: '500', date: '2026-11-12' },
  { id: 't-3', from: 'w-rsd', to: 'w-arch', amount: '5000', date: '2026-06-28' },
  { id: 't-4', from: 'w-cash', to: 'w-main', amount: '120', date: '2026-11-05', deleted: true },
].map((t) => {
  const fromCur = curById(walletById(t.from).currencyId);
  const toCur = curById(walletById(t.to).currencyId);
  const target = converted(t.amount, fromCur, toCur);
  return {
    id: t.id,
    sourceWalletId: t.from,
    targetWalletId: t.to,
    sourceAccountId: t.from,
    targetAccountId: t.to,
    amount: money(t.amount, fromCur),
    targetAmount: money(target.toFixed(2), toCur),
    rate: (target / Number(t.amount)).toFixed(6),
    isManualRate: false,
    transferDate: t.date,
    createdAt: `${t.date}T12:00:00Z`,
    isDeleted: !!t.deleted,
    deletedAt: t.deleted ? '2026-11-06T08:00:00Z' : null,
  };
});

const OPERATIONS = [
  op('o-01', 'ot-food', '64.20', '2026-11-29'),
  op('o-02', 'ot-cafe', '38.50', '2026-11-29', 'w-eur'),
  op('o-03', 'ot-transport', '1200', '2026-11-28', 'w-rsd'),
  op('o-04', 'ot-salary', '4500', '2026-11-05'),
  op('o-05', 'ot-utilities', '140', '2026-11-05'),
  op('o-06', 'ot-food', '41.90', '2026-11-25'),
  op('o-07', 'ot-subscriptions', '12.99', '2026-11-22'),
  op('o-08', 'ot-freelance', '850', '2026-11-20', 'w-eur'),
  op('o-09', 'ot-cafe', '2350', '2026-11-19', 'w-rsd'),
  op('o-10', 'ot-loan', '450', '2026-11-15'),
  op('o-11', 'ot-food', '118.30', '2026-11-16'),
  op('o-12', 'ot-cashback', '18.40', '2026-11-10'),
  op('o-13', 'ot-rent', '1200', '2026-11-01'),
  // Stated balance correction (ADR-0003 §6): a system record without a type.
  op('o-14', null, '-25.00', '2026-11-08', 'w-cash', { statedBalance: money('615.00') }),
  op('o-19', 'ot-adjust', '35.00', '2026-11-18', 'w-rsd'),
  op('o-15', 'ot-cafe', '27.00', '2026-11-03', 'w-main', { isDeleted: true, deletedAt: '2026-11-04T09:00:00Z' }),
  op('o-16', 'ot-food', '3400', '2026-10-30', 'w-rsd'),
  op('o-17', 'ot-utilities', '160', '2026-10-05'),
  op('o-18', 'ot-salary', '4500', '2026-10-05'),
  // An expense taken from two accounts (ADR-0012 §2): «Списано: 100 EUR + 60.00 USD (курс 1.2, вручную)».
  op('o-20', 'ot-food', '150', '2026-11-27', 'w-eur', { spills: [{ amount: '60', cur: CUR.usd, rate: '0.833333', isManualRate: true }] }),
  // A transfer is one transaction (kind Transfer) whose id is the transfer id (ADR-0014 §3).
  ...TRANSFERS.map((t) =>
    operationRecord({
      id: t.id,
      kind: 'Transfer',
      amount: t.amount.amount,
      date: t.transferDate,
      walletId: t.sourceWalletId,
      cur: curById(t.amount.currencyId),
      transfer: { targetWalletId: t.targetWalletId, targetAmount: t.targetAmount, rate: t.rate },
      deleted: t.deletedAt,
    }),
  ),
].sort((a, b) => b.operationDate.localeCompare(a.operationDate) || b.id.localeCompare(a.id));

function operationsList(q) {
  return page(
    OPERATIONS.filter(
      (o) =>
        (!q.get('walletId') || o.postings.some((p) => p.walletId === q.get('walletId'))) &&
        (!q.get('accountId') || o.postings.some((p) => p.accountId === q.get('accountId'))) &&
        (!q.get('kind') || o.kind === q.get('kind')) &&
        (!q.get('operationTypeId') || o.operationTypeId === q.get('operationTypeId')) &&
        (!q.get('dateFrom') || o.operationDate >= q.get('dateFrom')) &&
        (!q.get('dateTo') || o.operationDate <= q.get('dateTo')),
    ),
  );
}

const transfersList = (q) =>
  page(TRANSFERS.filter((t) => !q.get('walletId') || t.sourceWalletId === q.get('walletId') || t.targetWalletId === q.get('walletId')));

// ------------------------------------------------------------------ full: balance history

function balanceOn(walletId, date) {
  const w = walletById(walletId);
  const cur = curById(w.currencyId);
  if (date < w.accountingStartDate) return money(0, cur);
  const current = Number(w.currentBalance.amount);
  const days = Math.max(0, Math.round((Date.parse(`${TODAY}T00:00:00Z`) - Date.parse(`${date}T00:00:00Z`)) / 86400000));
  // A gentle saw: salary on the 5th lifts the balance, spending lowers it during the month.
  const swing = (current || 1000) * 0.18;
  const value = current - swing * Math.sin(days / 9) - (current || 1000) * 0.002 * days * (noise(walletId + date) - 0.3);
  return money(Math.max(0, value).toFixed(2), cur);
}

/** Account snapshots (BalanceSnapshot; the fixture wallets have one account whose id is the wallet id). */
function balanceHistory(walletId, q) {
  const w = walletById(walletId);
  if (!w) return undefined;
  const from = q.get('from') ?? addDays(TODAY, -30);
  const to = q.get('to') ?? TODAY;
  const data = [];
  for (let d = from; d <= to && d <= TODAY; d = addDays(d, 1)) data.push({ walletId, accountId: walletId, date: d, balance: balanceOn(walletId, d) });
  return page(data);
}

/** The wallet chart in its display currency (WalletDisplayBalancePointPage). */
function displayBalanceHistory(walletId, q) {
  const w = walletById(walletId);
  if (!w) return undefined;
  const from = q.get('from') ?? addDays(TODAY, -30);
  const to = q.get('to') ?? TODAY;
  const data = [];
  for (let d = from; d <= to && d <= TODAY; d = addDays(d, 1)) data.push({ date: d, balance: balanceOn(walletId, d), ratesAsOfDate: null, excludedAccountIds: [] });
  return { ...page(data), walletId, displayCurrencyId: w.displayCurrencyId ?? w.currencyId };
}

/** GET /wallets/{id}/balance: an account (`accountId`) or the wallet in its display currency. */
function balanceSnapshot(walletId, q) {
  if (!walletById(walletId)) return NOT_FOUND;
  const date = q.get('date') ?? TODAY;
  const accountId = q.get('accountId');
  return {
    walletId,
    accountId: accountId ?? null,
    date,
    balance: balanceOn(walletId, date),
    ...(accountId ? {} : { ratesAsOfDate: null, excludedAccountIds: [] }),
  };
}

// ------------------------------------------------------------------ full: planning

const PLANS = [
  { id: 'p-salary', typeId: 'ot-salary', direction: 'Income', amount: '4500', cur: CUR.usd, walletId: 'w-main', description: 'Зарплата за месяц', startDate: '2026-01-05', recurrence: { frequency: 'Monthly', interval: 1 } },
  { id: 'p-rent', typeId: 'ot-rent', direction: 'Expense', amount: '1200', cur: CUR.usd, walletId: 'w-main', description: 'Квартира на Врачаре', startDate: '2026-01-01', recurrence: { frequency: 'Monthly', interval: 1 } },
  { id: 'p-internet', typeId: 'ot-internet', direction: 'Expense', amount: '85', cur: CUR.usd, walletId: 'w-main', description: 'Интернет и мобильная связь', startDate: '2026-01-27', recurrence: { frequency: 'Monthly', interval: 1 } },
  { id: 'p-utilities', typeId: 'ot-utilities', direction: 'Expense', amount: '160', cur: CUR.usd, walletId: 'w-main', description: null, startDate: '2026-01-05', recurrence: { frequency: 'Monthly', interval: 1 } },
  { id: 'p-food', typeId: 'ot-food', direction: 'Expense', amount: '120', cur: CUR.usd, walletId: null, description: 'Закупка продуктов', startDate: '2026-09-07', recurrence: { frequency: 'Weekly', interval: 1 } },
  { id: 'p-subs', typeId: 'ot-subscriptions', direction: 'Expense', amount: '12.99', cur: CUR.usd, walletId: 'w-main', description: 'Музыка и облако', startDate: '2026-02-22', recurrence: { frequency: 'Monthly', interval: 1 } },
  { id: 'p-trip', typeId: 'ot-transport', direction: 'Expense', amount: '500', cur: CUR.eur, walletId: 'w-eur', description: 'Билеты на поезд в Вену', startDate: '2026-12-20', recurrence: null },
  { id: 'p-bonus', typeId: 'ot-freelance', direction: 'Income', amount: '1500', cur: CUR.eur, walletId: 'w-eur', description: 'Годовой бонус по контракту', startDate: '2026-12-18', recurrence: null },
  { id: 'p-freelance', typeId: 'ot-freelance', direction: 'Income', amount: '800', cur: CUR.usd, walletId: 'w-main', description: 'Поддержка сайта клиента', startDate: '2026-02-10', recurrence: { frequency: 'Monthly', interval: 1, until: '2026-08-10', count: null }, finished: true },
].map((p) => ({
  id: p.id,
  operationTypeId: p.typeId,
  direction: p.direction,
  amount: money(p.amount, p.cur),
  walletId: p.walletId,
  description: p.description,
  startDate: p.startDate,
  recurrence: p.recurrence ? { interval: 1, until: null, count: null, ...p.recurrence } : null,
  status: p.finished ? 'Finished' : 'Active',
  hasExecutions: p.startDate < TODAY,
  createdAt: `${p.startDate < '2026-06-01' ? p.startDate : '2026-06-01'}T09:00:00Z`,
  updatedAt: '2026-11-01T09:00:00Z',
  finishedAt: p.finished ? '2026-08-11T09:00:00Z' : null,
}));

function planDates(plan, from, to) {
  const dates = [];
  const r = plan.recurrence;
  if (!r) return plan.startDate >= from && plan.startDate <= to ? [plan.startDate] : [];
  for (let i = 0, d = plan.startDate; d <= to && i < 2000; i++) {
    d = r.frequency === 'Weekly' ? addDays(plan.startDate, 7 * i * r.interval) : r.frequency === 'Daily' ? addDays(plan.startDate, i * r.interval) : addMonths(plan.startDate, i * r.interval * (r.frequency === 'Yearly' ? 12 : 1));
    if (r.until && d > r.until) break;
    if (r.count && i >= r.count) break;
    if (d >= from && d <= to) dates.push(d);
  }
  return dates;
}

function occurrence(plan, date) {
  const cur = curById(plan.amount.currencyId);
  const planned = Number(plan.amount.amount);
  let executed = 0;
  let status = 'Expected';
  let isOverdue = false;
  if (date < TODAY) {
    if (plan.id === 'p-internet' && date === '2026-11-27') {
      isOverdue = true;
    } else if (plan.id === 'p-food' && date === '2026-11-16') {
      status = 'Skipped';
    } else if (plan.id === 'p-utilities' && date === '2026-11-05') {
      status = 'PartiallyExecuted';
      executed = 140;
      isOverdue = true;
    } else {
      status = 'Executed';
      executed = planned;
    }
  }
  return {
    plannedTransactionId: plan.id,
    occurrenceDate: date,
    effectiveDate: date,
    operationTypeId: plan.operationTypeId,
    direction: plan.direction,
    walletId: plan.walletId,
    description: plan.description,
    plannedAmount: money(planned, cur),
    executedAmount: money(executed, cur),
    expectedAmount: money(status === 'Skipped' || status === 'Executed' ? 0 : planned - executed, cur),
    status,
    isOverdue,
    isMoved: false,
    isAmountChanged: false,
    executions:
      executed > 0
        ? [{ operationId: `op-${plan.id}-${date}`, amount: money(executed, cur), isOperationDeleted: false, executedAt: `${date}T10:00:00Z` }]
        : [],
  };
}

function occurrences(q) {
  const from = q.get('from') ?? TODAY;
  const to = q.get('to') ?? addDays(TODAY, 30);
  const planId = q.get('plannedTransactionId');
  const data = PLANS.filter((p) => !planId || p.id === planId)
    .flatMap((p) => planDates(p, from, to).map((d) => occurrence(p, d)))
    .sort((a, b) => a.effectiveDate.localeCompare(b.effectiveDate));
  return { from, to, data };
}

// ------------------------------------------------------------------ full: creditors and loans

const CREDITORS = [
  { id: 'cr-1', name: 'Иван Петров', isActive: true },
  { id: 'cr-2', name: 'Банк Интеза', isActive: true },
  { id: 'cr-3', name: 'Мария Ковач', isActive: true },
  { id: 'cr-4', name: 'Старый знакомый', isActive: false },
];
const creditorName = (id) => CREDITORS.find((c) => c.id === id)?.name ?? '';

function payment(id, amount, date, walletId = 'w-main') {
  return { id, operationId: `op-${id}`, walletId, amount: money(amount), paymentDate: date, isCounted: true, isOperationDeleted: false, createdAt: `${date}T11:00:00Z` };
}

const LOAN_SCHEDULE = Array.from({ length: 24 }, (_, i) => {
  const dueDate = addMonths('2026-07-15', i);
  const paid = dueDate < TODAY ? 450 : 0;
  return {
    dueDate,
    amount: money('450'),
    paidAmount: money(paid),
    outstandingAmount: money(450 - paid),
    status: paid ? 'Paid' : 'Expected',
  };
});
const LOAN = {
  id: 'l-1',
  creditorId: 'cr-2',
  name: 'Автокредит',
  currencyId: CUR.usd.id,
  amountToRepay: money('10800'),
  paidAmount: money('2250'),
  remainingAmount: money('8550'),
  scheduledAmount: money('10800'),
  startDate: '2026-06-15',
  status: 'Active',
  nextPayment: LOAN_SCHEDULE.find((s) => s.status === 'Expected'),
  schedule: LOAN_SCHEDULE,
  payments: LOAN_SCHEDULE.filter((s) => s.status === 'Paid').map((s, i) => payment(`lp-${i + 1}`, '450', s.dueDate)),
  cancelledAt: null,
  createdAt: '2026-06-15T10:00:00Z',
  updatedAt: '2026-11-15T10:00:00Z',
};

const remainingRow = (o) => ({
  id: o.id,
  name: o.name,
  creditorId: o.creditorId,
  creditorName: creditorName(o.creditorId),
  remainingAmount: o.remainingAmount,
  convertedAmount: o.remainingAmount,
});
const REPORT_DEBTS_SUMMARY = {
  totalLoanRemainingAmount: money('8550'),
  loanCount: 1,
  loans: [remainingRow(LOAN)],
  ratesAsOfDate: TODAY,
  rateSource: 'Frankfurter',
  rates: [],
  missingRates: [],
};

// ------------------------------------------------------------------ full: funds

const FREE_FUNDS = DASHBOARD.full['/reporting/free-funds'];
function fund(id, name, cur, target, allocations, extra = {}, spendings = []) {
  const reserved = allocations.reduce((s, a) => s + a[1], 0);
  const spent = spendings.filter((x) => x.isCounted).reduce((s, x) => s + Number(x.amount.amount), 0);
  const remaining = Math.max(0, target - spent);
  return {
    id,
    name,
    currencyId: cur.id,
    targetAmount: money(target, cur),
    creditorName: null,
    startDate: null,
    reserved: money(reserved, cur),
    spent: money(spent, cur),
    progress: String(Math.min(1, Math.round(((spent + reserved) / target) * 10000) / 10000)),
    remaining: money(remaining, cur),
    toReserve: money(Math.max(0, remaining - reserved), cur),
    isReached: spent >= target,
    deficit: money(0, cur),
    linkedLoanId: null,
    status: 'Active',
    hasAllocationHistory: allocations.length > 0,
    hasSpendings: spendings.length > 0,
    spendings,
    allocations: allocations.map(([walletId, amount]) => ({ walletId, amount: money(amount, cur), deficit: money(0, cur) })),
    createdAt: '2026-03-01T00:00:00Z',
    updatedAt: '2026-11-20T00:00:00Z',
    closedAt: null,
    ...extra,
  };
}
const FUNDS = [
  fund('f-1', 'Отпуск летом', CUR.eur, 3000, [['w-eur', 1800]]),
  fund('f-2', 'Резервный фонд', CUR.usd, 6000, [['w-main', 2400], ['w-cash', 200]]),
  fund('f-3', 'Досрочное погашение автокредита', CUR.usd, 1200, [['w-main', 800]], { linkedLoanId: 'l-1' }),
  // A former debt (ADR-0010 В13–В16): creditor and start date, expenses against it, one of them deleted.
  fund('d-1', 'Займ на ремонт кухни', CUR.usd, 1000, [['w-main', 200]], { creditorName: 'Иван Петров', startDate: '2026-08-12' }, [
    { operationId: 'op-dr-1', walletId: 'w-main', amount: money('150'), spendingDate: '2026-10-10', isCounted: true },
    { operationId: 'op-dr-2', walletId: 'w-main', amount: money('150'), spendingDate: '2026-11-10', isCounted: true },
    { operationId: 'op-dr-3', walletId: 'w-main', amount: money('50'), spendingDate: '2026-11-12', isCounted: false },
  ]),
];
const CLOSED_FUND = fund('f-4', 'Новый ноутбук', CUR.usd, 1500, [], {
  status: 'Closed',
  hasAllocationHistory: true,
  closedAt: '2026-09-30T00:00:00Z',
  progress: '1',
  spent: money(1500),
  remaining: money(0),
  isReached: true,
  hasSpendings: true,
  spendings: [{ operationId: 'op-nb-1', walletId: 'w-main', amount: money(1500), spendingDate: '2026-09-28', isCounted: true }],
});
const WALLET_RESERVATIONS = FREE_FUNDS.wallets.map((w) => ({
  walletId: w.walletId,
  currencyId: w.currencyId,
  balance: w.balance,
  reserved: w.reserved,
  free: w.free,
  deficit: w.deficit,
}));

// ------------------------------------------------------------------ full: budgets

const CATEGORIES = [
  { id: 'bc-1', name: 'Продукты', isActive: true, operationTypeIds: ['ot-food'] },
  { id: 'bc-2', name: 'Кафе и рестораны', isActive: true, operationTypeIds: ['ot-cafe'] },
  { id: 'bc-3', name: 'Транспорт', isActive: true, operationTypeIds: ['ot-transport'] },
  { id: 'bc-4', name: 'Коммунальные услуги', isActive: true, operationTypeIds: ['ot-utilities', 'ot-internet'] },
  { id: 'bc-5', name: 'Подписки', isActive: true, operationTypeIds: ['ot-subscriptions'] },
  { id: 'bc-6', name: 'Жильё', isActive: true, operationTypeIds: ['ot-rent'] },
  { id: 'bc-7', name: 'Подарки', isActive: false, operationTypeIds: ['ot-gifts'] },
];

const DASH_EXEC = DASHBOARD.full['/budgets/b-usd/execution'];
const BUDGETS = [
  {
    id: 'b-usd',
    month: '2026-11',
    currencyId: CUR.usd.id,
    limits: DASH_EXEC.categories.map((c) => ({ expenseCategoryId: c.expenseCategoryId, limit: c.limit })),
    createdAt: '2026-11-01T00:00:00Z',
    updatedAt: '2026-11-01T00:00:00Z',
  },
  {
    id: 'b-eur',
    month: '2026-11',
    currencyId: CUR.eur.id,
    limits: [
      { expenseCategoryId: 'bc-2', limit: '150.00' },
      { expenseCategoryId: 'bc-3', limit: '300.00' },
    ],
    createdAt: '2026-11-01T00:00:00Z',
    updatedAt: '2026-11-01T00:00:00Z',
  },
];
const EXECUTIONS = {
  'b-usd': {
    ...DASH_EXEC,
    appliedRates: [{ fromCurrencyId: CUR.eur.id, operationDate: '2026-11-29', rateDate: '2026-11-28', rate: '1.0560', isFallback: false }],
    excludedOperations: [],
  },
  'b-eur': {
    budgetId: 'b-eur',
    month: '2026-11',
    currencyId: CUR.eur.id,
    categories: [
      { expenseCategoryId: 'bc-2', name: 'Кафе и рестораны', isActive: true, limit: '150.00', actual: '38.50', remaining: '111.50', isOverspent: false },
      { expenseCategoryId: 'bc-3', name: 'Транспорт', isActive: true, limit: '300.00', actual: '10.24', remaining: '289.76', isOverspent: false },
    ],
    unbudgeted: { actual: '0.00' },
    totals: { limit: '450.00', budgetedActual: '48.74', remaining: '401.26', actual: '48.74' },
    rateSource: 'Frankfurter',
    appliedRates: [],
    excludedOperations: [],
  },
};

// ------------------------------------------------------------------ full: reporting

function upcomingPayments(q) {
  const days = Number(q.get('days') ?? 30);
  const to = addDays(TODAY, days);
  const occ = occurrences(new URLSearchParams({ from: addDays(TODAY, -60), to })).data.filter(
    (o) => o.direction === 'Expense' && (o.status === 'Expected' || o.status === 'PartiallyExecuted'),
  );
  const items = [
    ...occ.map((o) => ({
      kind: 'PlannedExpense',
      date: o.effectiveDate,
      isOverdue: o.isOverdue,
      amount: o.expectedAmount,
      convertedAmount: money(Number(o.expectedAmount.amount) * TO_USD[o.expectedAmount.currencyId]),
      plannedTransactionId: o.plannedTransactionId,
      occurrenceDate: o.occurrenceDate,
      operationTypeId: o.operationTypeId,
      walletId: o.walletId,
    })),
    ...LOAN_SCHEDULE.filter((s) => s.status !== 'Paid' && s.dueDate <= to).map((s) => ({
      kind: 'LoanPayment',
      date: s.dueDate,
      isOverdue: false,
      amount: s.outstandingAmount,
      convertedAmount: s.outstandingAmount,
      loanId: 'l-1',
      loanName: LOAN.name,
      creditorId: 'cr-2',
      creditorName: 'Банк Интеза',
      scheduleItemStatus: 'Expected',
    })),
  ].sort((a, b) => a.date.localeCompare(b.date));
  const sum = (list) => list.reduce((s, i) => s + Number(i.convertedAmount.amount), 0);
  return {
    from: TODAY,
    to,
    totalAmount: money(sum(items)),
    overdueAmount: money(sum(items.filter((i) => i.isOverdue))),
    ratesAsOfDate: TODAY,
    rateSource: 'Frankfurter',
    rates: [{ fromCurrencyId: CUR.eur.id, toCurrencyId: CUR.usd.id, rate: '1.0560', rateDate: TODAY, source: 'Frankfurter' }],
    missingRates: [],
    items,
  };
}

function cashFlowForecast(q) {
  const months = Number(q.get('months') ?? 3);
  const to = addMonths(TODAY, months);
  const start = Number(FREE_FUNDS.freeAmount.amount);
  const occ = occurrences(new URLSearchParams({ from: addDays(TODAY, -60), to })).data.filter(
    (o) => o.status === 'Expected' || o.status === 'PartiallyExecuted',
  );
  const movements = {};
  const push = (date, m) => (movements[date] ??= []).push(m);
  for (const o of occ) {
    const date = o.effectiveDate < TODAY ? TODAY : o.effectiveDate;
    const sign = o.direction === 'Expense' ? -1 : 1;
    const converted = Number(o.expectedAmount.amount) * TO_USD[o.expectedAmount.currencyId];
    push(date, {
      kind: o.direction === 'Expense' ? 'PlannedExpense' : 'PlannedIncome',
      date,
      originalDate: o.effectiveDate,
      isOverdue: o.isOverdue,
      amount: money(sign * Number(o.expectedAmount.amount), curById(o.expectedAmount.currencyId)),
      convertedAmount: money(sign * converted),
      plannedTransactionId: o.plannedTransactionId,
      walletId: o.walletId,
    });
  }
  for (const s of LOAN_SCHEDULE.filter((s) => s.status !== 'Paid' && s.dueDate <= to)) {
    push(s.dueDate, {
      kind: 'LoanPayment',
      date: s.dueDate,
      originalDate: s.dueDate,
      isOverdue: false,
      amount: money(-450),
      convertedAmount: money(-450),
      loanId: 'l-1',
      loanName: LOAN.name,
    });
  }
  let balance = start;
  let min = start;
  let minDate = TODAY;
  let firstNegative = null;
  const days = [];
  const negativePeriods = [];
  for (let d = TODAY; d <= to; d = addDays(d, 1)) {
    const moves = movements[d] ?? [];
    const net = moves.reduce((s, m) => s + Number(m.convertedAmount.amount), 0);
    balance += net;
    if (balance < min) {
      min = balance;
      minDate = d;
    }
    const negative = balance < 0;
    if (negative) {
      firstNegative ??= d;
      const last = negativePeriods.at(-1);
      if (last && last.to === addDays(d, -1)) last.to = d;
      else negativePeriods.push({ from: d, to: d });
    }
    days.push({ date: d, netChange: money(net), expectedBalance: money(balance), isNegative: negative, movements: moves });
  }
  return {
    from: TODAY,
    to,
    horizonMonths: months,
    startBalance: money(start),
    endBalance: money(balance),
    minBalance: money(min),
    minBalanceDate: minDate,
    firstNegativeDate: firstNegative,
    negativePeriods,
    days,
    ratesAsOfDate: TODAY,
    rateSource: 'Frankfurter',
    rates: [{ fromCurrencyId: CUR.eur.id, toCurrencyId: CUR.usd.id, rate: '1.0560', rateDate: TODAY, source: 'Frankfurter' }],
    assumptions: [
      'Плановые операции без кошелька учитываются в основной валюте.',
      'Просроченные наступления перенесены на сегодня.',
      'Курсы валют зафиксированы на дату расчёта.',
    ],
    excludedWallets: [],
    missingRates: [],
  };
}

function totalAmount(q) {
  const date = q.get('date');
  if (date) {
    const actual = 11234.56;
    return {
      date,
      amount: money(actual),
      actualAmount: money(actual),
      reservedAmount: null,
      freeAmount: null,
      ratesAsOfDate: date,
      excludedWallets: [],
      excludedAccounts: [],
    };
  }
  return {
    date: null,
    amount: FREE_FUNDS.freeAmount,
    actualAmount: FREE_FUNDS.actualAmount,
    reservedAmount: FREE_FUNDS.reservedAmount,
    freeAmount: FREE_FUNDS.freeAmount,
    ratesAsOfDate: TODAY,
    excludedWallets: [],
    excludedAccounts: [],
  };
}

// Quotes of the active currencies to the primary wallet's currency (USD) — what the exchange-rates screen lists.
const RATES = {
  lastSuccessfulUpdate: '2026-11-30T06:00:00Z',
  rates: [
    { fromCurrencyId: CUR.eur.id, toCurrencyId: CUR.usd.id, rate: '1.0560' },
    { fromCurrencyId: CUR.rsd.id, toCurrencyId: CUR.usd.id, rate: '0.0090' },
  ],
};

function auditEntries(q) {
  const entityType = q.get('entityType') ?? 'Wallet';
  const entityId = q.get('entityId') ?? 'w-main';
  const e = (n, action, occurredAt, changes, actorKind = 'User', actorSystemProcess = null) => ({
    id: `a-${n}`,
    entityType,
    entityId,
    action,
    occurredAt,
    actorKind,
    actorSystemProcess,
    changes: changes.map(([field, oldValue, newValue]) => ({ field, oldValue, newValue })),
  });
  return page([
    e(6, 'Updated', '2026-11-28T18:42:10Z', [['includeInTotal', 'false', 'true']]),
    e(5, 'SnapshotUpdated', '2026-11-28T00:05:00Z', [['balance', '6012.40', '6120.75']], 'System', 'BalanceSnapshotScheduler'),
    e(4, 'Updated', '2026-11-15T09:12:44Z', [
      ['name', 'Карта Banca Intesa', 'Основная карта'],
      ['purposeDescription', null, 'Зарплатная карта, ежедневные расходы'],
    ]),
    e(3, 'Updated', '2026-10-02T14:03:00Z', [['isPrimary', 'false', 'true']]),
    e(2, 'SnapshotCreated', '2026-01-02T00:05:00Z', [], 'System', 'BalanceSnapshotScheduler'),
    e(1, 'Created', '2026-01-01T10:00:00Z', [
      ['name', null, 'Карта Banca Intesa'],
      ['currency', null, 'USD'],
      ['initialBalance', null, '0.00'],
    ]),
  ]);
}

// ------------------------------------------------------------------ routing

const common = [
  ['/currencies', () => page(Object.values(CUR))],
  ['/currencies/available', () => AVAILABLE_CURRENCIES],
  ['/operation-types', (_, q) => typesFiltered(q)],
  ['/operation-behavior-kinds', () => KINDS],
  ['/wallet-types', (_, q) => walletTypesFiltered(q)],
];

const full = [
  ['/wallets', (_, q) => page(q.get('includeArchived') === 'true' ? ALL_WALLETS : ACTIVE_WALLETS)],
  ['/wallets/:id', ([id]) => walletById(id) ?? NOT_FOUND],
  ['/wallets/:id/balance', ([id], q) => balanceSnapshot(id, q)],
  ['/wallets/:id/balance-history', ([id], q) => balanceHistory(id, q) ?? NOT_FOUND],
  ['/wallets/:id/display-balance-history', ([id], q) => displayBalanceHistory(id, q) ?? NOT_FOUND],
  ['/operations', (_, q) => operationsList(q)],
  ['/transfers', (_, q) => transfersList(q)],
  ['/planned-transactions', (_, q) => page(PLANS.filter((p) => !q.get('status') || p.status === q.get('status')))],
  ['/planned-occurrences', (_, q) => occurrences(q)],
  ['/expense-categories', (_, q) => page(CATEGORIES.filter((c) => q.get('includeInactive') === 'true' || c.isActive))],
  ['/budgets', (_, q) => page(BUDGETS.filter((b) => !q.get('month') || b.month === q.get('month')))],
  ['/budgets/:id/execution', ([id]) => EXECUTIONS[id] ?? NOT_FOUND],
  ['/creditors', (_, q) => page(CREDITORS.filter((c) => q.get('includeInactive') === 'true' || c.isActive))],
  ['/loans', (_, q) => page([LOAN].filter((l) => !q.get('creditorId') || l.creditorId === q.get('creditorId')))],
  ['/loans/:id', ([id]) => (id === LOAN.id ? LOAN : NOT_FOUND)],
  ['/funds', (_, q) => page(q.get('includeClosed') === 'true' ? [...FUNDS, CLOSED_FUND] : FUNDS)],
  ['/funds/wallet-reservations', () => WALLET_RESERVATIONS],
  ['/funds/:id', ([id]) => [...FUNDS, CLOSED_FUND].find((f) => f.id === id) ?? NOT_FOUND],
  ['/reporting/free-funds', () => FREE_FUNDS],
  ['/reporting/upcoming-payments', (_, q) => upcomingPayments(q)],
  ['/reporting/debts-summary', () => REPORT_DEBTS_SUMMARY],
  ['/reporting/cash-flow-forecast', (_, q) => cashFlowForecast(q)],
  ['/reporting/total-amount', (_, q) => totalAmount(q)],
  ['/exchange-rates/latest', () => RATES],
  ['/audit-entries', (_, q) => auditEntries(q)],
];

const empty = [
  ['/wallets', () => page([])],
  ['/wallets/:id', () => NOT_FOUND],
  ['/wallets/:id/balance', () => NOT_FOUND],
  ['/wallets/:id/balance-history', () => NOT_FOUND],
  ['/wallets/:id/display-balance-history', () => NOT_FOUND],
  ['/operations', () => page([])],
  ['/transfers', () => page([])],
  ['/planned-transactions', () => page([])],
  ['/planned-occurrences', (_, q) => ({ from: q.get('from'), to: q.get('to'), data: [] })],
  ['/expense-categories', () => page([])],
  ['/budgets', () => page([])],
  ['/budgets/:id/execution', () => NOT_FOUND],
  ['/creditors', () => page([])],
  ['/loans', () => page([])],
  ['/loans/:id', () => NOT_FOUND],
  ['/funds', () => page([])],
  ['/funds/wallet-reservations', () => []],
  ['/funds/:id', () => NOT_FOUND],
  // No primary wallet: the backend answers the reporting endpoints with a body-less 404.
  ['/reporting/free-funds', () => NOT_FOUND],
  ['/reporting/upcoming-payments', () => NOT_FOUND],
  ['/reporting/debts-summary', () => NOT_FOUND],
  ['/reporting/cash-flow-forecast', () => NOT_FOUND],
  ['/reporting/total-amount', () => NOT_FOUND],
  ['/exchange-rates/latest', () => ({ lastSuccessfulUpdate: null, rates: [] })],
  ['/audit-entries', () => page([])],
];

export const STATES = { full, empty };

function compile(routes) {
  return routes.map(([pattern, handler]) => ({
    regex: new RegExp(`^${pattern.replace(/:[a-z]+/g, '([^/]+)')}$`),
    handler,
  }));
}
const COMPILED = Object.fromEntries(Object.entries(STATES).map(([state, routes]) => [state, compile([...common, ...routes])]));

/**
 * Response body for a GET API path (without the /api/v1 prefix) and its query in a state.
 * `{ status: 404 }` — answer a body-less 404; undefined — the path is not covered by the fixtures.
 */
export function fixtureFor(state, path, query = new URLSearchParams()) {
  for (const { regex, handler } of COMPILED[state]) {
    const match = path.match(regex);
    if (match) return handler(match.slice(1).map(decodeURIComponent), query);
  }
  return undefined;
}
