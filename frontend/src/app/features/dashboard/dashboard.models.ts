// Dashboard ("Обзор") view models and pure presentation helpers (docs/design/v2/02-dashboard.md).
// Money stays a decimal string everywhere (ADR-0005); JS numbers appear only as chart/bar coordinates.

import { Operation } from '../../data-access/operations/operations-api.models';
import { FinancialPlan, FinancialPlanForecastMovement, FinancialPlanMetric } from '../../data-access/reporting/financial-plan.models';
import {
  DebtsSummaryReport,
  ExcludedAccount,
  ForecastMovementKind,
  FreeFunds,
  MissingRate,
  NegativePeriod,
  UpcomingPayments,
} from '../../data-access/reporting/reporting-api.models';
import { Money, compareAmounts, isValidAmount, isZeroAmount } from '@shared/money/money';
import { addDays, describeDate } from '@shared/ui/date-input/calendar-date';

/**
 * Independent state of one dashboard block (06-frontend-and-api.md "Data fetching"):
 * - `loading` — the first request is in flight (no data yet, never shown as zeros);
 * - `success` / `empty` — the server answered; `empty` means a confirmed absence of data;
 * - `no-primary` — a Reporting endpoint answered 404: there is no primary wallet yet;
 * - `error` — the request failed; `data` keeps the previous answer, if any, and `stale` marks it.
 */
export type BlockStatus = 'loading' | 'success' | 'empty' | 'no-primary' | 'error';

export interface BlockState<T> {
  status: BlockStatus;
  data: T | null;
  error: string | null;
  /** True while `data` is the last successful answer and a newer request is running or has failed. */
  stale: boolean;
}

export function initialBlockState<T>(): BlockState<T> {
  return { status: 'loading', data: null, error: null, stale: false };
}

/** True when the decimal string is strictly negative ("-0.00" is not). */
export function isNegative(amount: string): boolean {
  return isValidAmount(amount) && compareAmounts(amount, '0') < 0;
}

/** True when the decimal string is strictly positive. */
export function isPositive(amount: string): boolean {
  return isValidAmount(amount) && compareAmounts(amount, '0') > 0;
}

/** Plot-only approximation of a decimal string: a bar width or chart coordinate, never an amount shown or summed. */
export function toPlotValue(amount: string): number {
  const value = Number.parseFloat(amount);
  return Number.isFinite(value) ? value : 0;
}

// ---------------------------------------------------------------------------------------------------------------
// D01 — composition of the actual balance
// ---------------------------------------------------------------------------------------------------------------

export type CompositionKind = 'bar' | 'deficit' | 'zero' | 'negative';

export interface Composition {
  kind: CompositionKind;
  /** Bar segment widths in percent of the bar (plot coordinates only), set for `bar`. */
  freeShare: number;
  reservedShare: number;
}

/**
 * D01 composition bar (02-dashboard.md "Графики и суммы"): drawn only when actual > 0 and both free and reserved
 * are ≥ 0 — then they add up to actual by the server's formula. A deficit (free < 0 or deficitAmount > 0) is
 * replaced by a deficit text; a zero balance is a neutral state; a negative actual balance gets no bar either.
 */
export function buildComposition(funds: Pick<FreeFunds, 'actualAmount' | 'reservedAmount' | 'freeAmount' | 'deficitAmount'>): Composition {
  const actual = funds.actualAmount.amount;
  const reserved = funds.reservedAmount.amount;
  const free = funds.freeAmount.amount;
  const none = { freeShare: 0, reservedShare: 0 };
  if (isNegative(free) || isPositive(funds.deficitAmount.amount) || isNegative(reserved)) {
    return { kind: 'deficit', ...none };
  }
  if (isZeroAmount(actual)) {
    return { kind: 'zero', ...none };
  }
  if (!isPositive(actual)) {
    return { kind: 'negative', ...none };
  }
  const actualValue = toPlotValue(actual);
  const reservedShare = Math.min(100, Math.max(0, (toPlotValue(reserved) / actualValue) * 100));
  return { kind: 'bar', freeShare: 100 - reservedShare, reservedShare };
}

// D07 / D08 — progress percentages: `percentOf` / `meterWidth` from @shared/money/percent.

// ---------------------------------------------------------------------------------------------------------------
// D09 — recent operations
// ---------------------------------------------------------------------------------------------------------------

/**
 * The newest `count` active fact operations from a list sorted newest first (GET /operations order).
 * Soft-deleted operations and transfers are skipped: the block lists incomes, expenses and adjustments, as before
 * issue #46 (06-frontend-and-api.md R1).
 */
export function selectRecentOperations(operations: Operation[], count: number): Operation[] {
  const result: Operation[] = [];
  for (const operation of operations) {
    if (result.length >= count) {
      break;
    }
    if (!operation.isDeleted && operation.kind !== 'Transfer') {
      result.push(operation);
    }
  }
  return result;
}

// ---------------------------------------------------------------------------------------------------------------
// D02 — warnings
// ---------------------------------------------------------------------------------------------------------------

export type RiskTone = 'warning' | 'danger';

export interface RiskItem {
  id: string;
  tone: RiskTone;
  text: string;
  link: string;
  linkLabel: string;
}

export interface RiskSources {
  freeFunds: FreeFunds | null;
  upcoming: UpcomingPayments | null;
  debts: DebtsSummaryReport | null;
  /** D05 source: GET /reporting/financial-plan of the current month (ADR-0017 §10). */
  forecast: FinancialPlan | null;
}

export interface RiskFormatters {
  money: (value: { amount: string; currencyId: string; currencyCode?: string }) => string;
  currencyCode: (currencyId: string) => string;
}

/** D02 warnings derived only from server fields (no recalculation): deficit, exclusions, overdue, negative forecast, missing rates. */
export function buildRisks(sources: RiskSources, format: RiskFormatters): RiskItem[] {
  const risks: RiskItem[] = [];
  const { freeFunds, upcoming, debts, forecast } = sources;

  if (freeFunds && isPositive(freeFunds.deficitAmount.amount)) {
    risks.push({
      id: 'deficit',
      tone: 'danger',
      text: `Дефицит обеспечения резервов: ${format.money(freeFunds.deficitAmount)}`,
      link: '/dashboard/liquidity',
      linkLabel: 'Детализация',
    });
  }
  const excludedAccounts = freeFunds ? partiallyExcludedAccounts(freeFunds) : [];
  if (freeFunds && (freeFunds.excludedWallets.length > 0 || excludedAccounts.length > 0)) {
    const parts = [
      ...(freeFunds.excludedWallets.length > 0 ? [walletCountLabel(freeFunds.excludedWallets.length)] : []),
      ...(excludedAccounts.length > 0 ? [accountCountLabel(excludedAccounts.length)] : []),
    ];
    risks.push({
      id: 'excluded-wallets',
      tone: 'warning',
      text: `Сумма неполная: ${parts.join(' и ')} без курса не входят в сводку`,
      link: '/dashboard/liquidity',
      linkLabel: 'Причины',
    });
  }
  if (upcoming && isPositive(upcoming.overdueAmount.amount)) {
    risks.push({
      id: 'overdue',
      tone: 'danger',
      text: `Просроченные платежи: ${format.money(upcoming.overdueAmount)}`,
      link: '/planning/calendar',
      linkLabel: 'Календарь',
    });
  }
  const firstNegativeCashDate = forecast?.totals.balances.firstNegativeCashDate;
  if (firstNegativeCashDate) {
    risks.push({
      id: 'negative-forecast',
      tone: 'danger',
      text: `По прогнозу остаток станет отрицательным ${formatDayMonth(firstNegativeCashDate)}`,
      link: '/planning',
      linkLabel: 'Прогноз',
    });
  }
  const missing = [
    { id: 'missing-upcoming', rates: upcoming?.missingRates ?? [], scope: 'ближайшие платежи', link: '/planning/calendar' },
    { id: 'missing-debts', rates: debts?.missingRates ?? [], scope: 'кредиты', link: '/obligations/loans' },
  ];
  for (const entry of missing) {
    if (entry.rates.length > 0) {
      risks.push({
        id: entry.id,
        tone: 'warning',
        text: `Нет курса ${missingCodes(entry.rates, format.currencyCode)} — ${entry.scope}: сумма неполная`,
        link: entry.link,
        linkLabel: 'Открыть',
      });
    }
  }
  if (forecast && isForecastIncomplete(forecast)) {
    risks.push({ id: 'missing-forecast', tone: 'warning', text: 'Прогноз: сумма неполная', link: '/planning', linkLabel: 'Открыть' });
  }
  return risks;
}

function missingCodes(rates: MissingRate[], currencyCode: (id: string) => string): string {
  return rates.map((rate) => currencyCode(rate.currencyId) || 'валюты').join(', ');
}

// ---------------------------------------------------------------------------------------------------------------
// D05: the financial plan of the current month (ADR-0017 §10) — server values only, no arithmetic on money
// ---------------------------------------------------------------------------------------------------------------

/** Metrics whose server coverage decides the completeness of the forecast on the dashboard. */
const FORECAST_COVERAGE_METRICS: readonly FinancialPlanMetric[] = ['Forecast', 'CashBalance'];
/** Metrics whose exclusions (amounts without a rate) make the dashboard forecast incomplete. */
const FORECAST_EXCLUSION_METRICS: readonly FinancialPlanMetric[] = ['Forecast', 'CashBalance', 'FreeBalance'];

/**
 * The forecast is incomplete: the server coverage of the forecast or of the cash balance is not complete, or amounts
 * are excluded from the forecast, cash or free balance. The coverage of FreeBalance is not used: for the current month
 * it is always Partial because the historical reserve at the period start is unavailable — no amount is missing.
 */
export function isForecastIncomplete(plan: FinancialPlan): boolean {
  return (
    plan.totals.coverage.some((entry) => FORECAST_COVERAGE_METRICS.includes(entry.metric) && entry.status !== 'Complete') ||
    plan.exclusions.some((exclusion) => exclusion.metrics.some((metric) => FORECAST_EXCLUSION_METRICS.includes(metric)))
  );
}

function movementKind(movement: FinancialPlanForecastMovement): ForecastMovementKind {
  if (movement.sourceType === 'LoanScheduleItem') {
    return 'LoanPayment';
  }
  return movement.direction === 'Income' ? 'PlannedIncome' : 'PlannedExpense';
}

/** Server `forecast.days` as chart points: `cashClose` and the kinds of the day's movements (by `projectionDate`). */
export function forecastChartDays(plan: FinancialPlan): {
  date: string;
  expectedBalance: Money;
  isNegative: boolean;
  movements: { kind: ForecastMovementKind }[];
}[] {
  return plan.forecast.days.map((day) => ({
    date: day.date,
    expectedBalance: day.cashClose,
    isNegative: day.isCashNegative,
    movements: plan.forecast.movements
      .filter((movement) => movement.projectionDate === day.date)
      .map((movement) => ({ kind: movementKind(movement) })),
  }));
}

/**
 * Negative server days grouped into periods: a run of `isCashNegative` days lasts until the day before the next
 * non-negative server day (the balance holds until then), the last run — until `to`. Dates only, no amounts.
 */
export function negativeCashPeriods(days: readonly { date: string; isCashNegative: boolean }[], to: string): NegativePeriod[] {
  const periods: NegativePeriod[] = [];
  let start: string | null = null;
  for (const day of days) {
    if (day.isCashNegative && start === null) {
      start = day.date;
    } else if (!day.isCashNegative && start !== null) {
      periods.push({ from: start, to: addDays(day.date, -1) });
      start = null;
    }
  }
  if (start !== null) {
    periods.push({ from: start, to });
  }
  return periods;
}

// ---------------------------------------------------------------------------------------------------------------
// Russian text helpers
// ---------------------------------------------------------------------------------------------------------------

/** Russian plural: `plural(3, ['платёж', 'платежа', 'платежей'])` → "платежа". */
export function plural(count: number, forms: readonly [string, string, string]): string {
  const mod10 = count % 10;
  const mod100 = count % 100;
  if (mod10 === 1 && mod100 !== 11) {
    return forms[0];
  }
  if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) {
    return forms[1];
  }
  return forms[2];
}

/**
 * Accounts left out of the free funds for a missing rate whose wallet still counts with its other accounts (ADR-0012);
 * a wholly excluded wallet is listed once, among the excluded wallets. Tolerates a response without `excludedAccounts`.
 */
export function partiallyExcludedAccounts(freeFunds: FreeFunds): ExcludedAccount[] {
  const wholeWallets = new Set(freeFunds.excludedWallets.map((excluded) => excluded.walletId));
  return (freeFunds.excludedAccounts ?? []).filter((excluded) => !wholeWallets.has(excluded.walletId));
}

function accountCountLabel(count: number): string {
  return `${count} ${plural(count, ['счёт', 'счёта', 'счетов'])}`;
}

function walletCountLabel(count: number): string {
  return `${count} ${plural(count, ['кошелёк', 'кошелька', 'кошельков'])}`;
}

/** `yyyy-MM-dd` → "1 декабря" (the year is dropped — dashboard periods are within a month or two). */
export function formatDayMonth(isoDate: string): string {
  const [dayMonthYear] = describeDate(isoDate).split(',');
  return dayMonthYear.replace(/\s\d{4}$/, '');
}

/** `yyyy-MM-dd` → "Понедельник, 30 ноября 2026" (the page heading date). */
export function formatLongDate(isoDate: string): string {
  const [dayMonthYear, weekday = ''] = describeDate(isoDate).split(', ');
  const capitalized = weekday.charAt(0).toUpperCase() + weekday.slice(1);
  return capitalized ? `${capitalized}, ${dayMonthYear}` : dayMonthYear;
}
