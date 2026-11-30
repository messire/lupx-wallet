// Dashboard ("Обзор") view models and pure presentation helpers (docs/design/v2/02-dashboard.md).
// Money stays a decimal string everywhere (ADR-0005); JS numbers appear only as chart/bar coordinates.

import { Operation } from '../../data-access/operations/operations-api.models';
import {
  CashFlowForecast,
  DebtsSummaryReport,
  FreeFunds,
  MissingRate,
  UpcomingPayments,
} from '../../data-access/reporting/reporting-api.models';
import { compareAmounts, isValidAmount, isZeroAmount } from '@shared/money/money';
import { describeDate } from '@shared/ui/date-input/calendar-date';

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

// ---------------------------------------------------------------------------------------------------------------
// D07 / D08 — progress
// ---------------------------------------------------------------------------------------------------------------

/**
 * Whole percent `part / whole × 100`, rounded down, computed on scaled BigInts (no `number`). Null when `whole`
 * is zero, negative or invalid — the caller must not divide by a zero limit (02-dashboard.md D07).
 */
export function percentOf(part: string, whole: string): string | null {
  if (!isValidAmount(part) || !isValidAmount(whole) || !isPositive(whole)) {
    return null;
  }
  const scale = Math.max(decimals(part), decimals(whole));
  const partUnits = toUnits(part, scale);
  const wholeUnits = toUnits(whole, scale);
  return ((partUnits * 100n) / wholeUnits).toString();
}

/** Visual width (0…100) of a progress bar for an exact percentage string: clamped, the text keeps the real value. */
export function progressWidth(percent: string | null): number {
  if (percent === null) {
    return 0;
  }
  const value = Number.parseInt(percent, 10);
  return Number.isFinite(value) ? Math.min(100, Math.max(0, value)) : 0;
}

function decimals(amount: string): number {
  return amount.trim().split('.')[1]?.length ?? 0;
}

function toUnits(amount: string, scale: number): bigint {
  const trimmed = amount.trim();
  const negative = trimmed.startsWith('-');
  const [integerPart, decimalPart = ''] = (negative ? trimmed.slice(1) : trimmed).split('.');
  const units = BigInt(integerPart + decimalPart.padEnd(scale, '0'));
  return negative ? -units : units;
}

// ---------------------------------------------------------------------------------------------------------------
// D09 — recent operations
// ---------------------------------------------------------------------------------------------------------------

/**
 * The newest `count` active fact operations from a list sorted by date ascending (GET /operations order).
 * Soft-deleted operations and transfer legs are skipped: a transfer would otherwise appear twice, and mixing
 * the separately paginated transfers list is not done on the client (06-frontend-and-api.md R1).
 */
export function selectRecentOperations(operations: Operation[], count: number): Operation[] {
  const result: Operation[] = [];
  for (let index = operations.length - 1; index >= 0 && result.length < count; index--) {
    const operation = operations[index];
    if (!operation.isDeleted && operation.transferId === null) {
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
  forecast: CashFlowForecast | null;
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
  if (freeFunds && freeFunds.excludedWallets.length > 0) {
    risks.push({
      id: 'excluded-wallets',
      tone: 'warning',
      text: `Сумма неполная: ${walletCountLabel(freeFunds.excludedWallets.length)} без курса не входят в сводку`,
      link: '/dashboard/liquidity',
      linkLabel: 'Причины',
    });
  }
  if (upcoming && isPositive(upcoming.overdueAmount.amount)) {
    risks.push({
      id: 'overdue',
      tone: 'danger',
      text: `Просроченные платежи: ${format.money(upcoming.overdueAmount)}`,
      link: '/planning',
      linkLabel: 'Календарь',
    });
  }
  if (forecast?.firstNegativeDate) {
    risks.push({
      id: 'negative-forecast',
      tone: 'danger',
      text: `По прогнозу остаток станет отрицательным ${formatDayMonth(forecast.firstNegativeDate)}`,
      link: '/analytics/forecast',
      linkLabel: 'Прогноз',
    });
  }
  const missing = [
    { id: 'missing-upcoming', rates: upcoming?.missingRates ?? [], scope: 'ближайшие платежи', link: '/planning' },
    { id: 'missing-debts', rates: debts?.missingRates ?? [], scope: 'обязательства', link: '/obligations/debts' },
    { id: 'missing-forecast', rates: forecast?.missingRates ?? [], scope: 'прогноз', link: '/analytics/forecast' },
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
  return risks;
}

function missingCodes(rates: MissingRate[], currencyCode: (id: string) => string): string {
  return rates.map((rate) => currencyCode(rate.currencyId) || 'валюты').join(', ');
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
