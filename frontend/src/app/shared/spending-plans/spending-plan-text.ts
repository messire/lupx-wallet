import { SpendingPlanStatus } from '../../data-access/spending-plans/spending-plans-api.models';
import { dayMonth, isoDateParts } from '../format/ru-date';
import { formatAmount, isValidAmount, isZeroAmount, roundAmount, roundToCurrency } from '../money/money';

/**
 * Display texts of spending plans (issue #67, ADR-0019) shared by «Планирование → Планы расходов» and the «Обзор»
 * widget. Formatting only: every value is a server decimal string, rounded for display to the currency's minor unit
 * (ADR-0005); nothing is computed here.
 */

/** Sign of a deviation for colour and text: plus — savings, minus — overspend (ADR-0019 §6). */
export type SpendingTone = 'saving' | 'overspend' | 'zero';

const MINUS = '−';

/** Fraction digits used while the plan currency's code is unknown (lookups loading or failed). */
const FALLBACK_FRACTION_DIGITS = 2;

/**
 * The amount rounded for display: to the currency's minor unit, or to 2 decimals while the code is unknown — an
 * unrounded server value (e.g. L = B/N) is never shown as-is.
 */
function shownAmount(amount: string, currencyCode: string): string {
  return currencyCode ? formatAmount(amount, currencyCode) : formatAmount(roundAmount(amount, FALLBACK_FRACTION_DIGITS));
}

/** «1 234.50 USD» (no sign change; a negative value keeps a true minus «−»). */
export function spendingMoney(amount: string, currencyCode: string): string {
  const text = shownAmount(amount, currencyCode);
  const signed = text.startsWith('-') ? `${MINUS}${text.slice(1)}` : text;
  return currencyCode ? `${signed} ${currencyCode}` : signed;
}

/** Tone of a signed server amount; a value that rounds to zero for display is `zero`. */
export function spendingTone(amount: string | null, currencyCode: string): SpendingTone {
  if (amount === null || !isValidAmount(amount)) {
    return 'zero';
  }
  // Sign of the value as shown (rounded, without separators), not of the unrounded server value.
  const rounded = currencyCode ? roundToCurrency(amount, currencyCode) : roundAmount(amount, FALLBACK_FRACTION_DIGITS);
  if (isZeroAmount(rounded)) {
    return 'zero';
  }
  return rounded.trim().startsWith('-') ? 'overspend' : 'saving';
}

/** «+30.00 USD» / «−15.00 USD» / «0.00 USD» — the sign is always written, never conveyed by colour only. */
export function signedSpendingMoney(amount: string, currencyCode: string): string {
  const tone = spendingTone(amount, currencyCode);
  const unsigned = shownAmount(amount.trim().replace(/^-/, ''), currencyCode);
  const text = currencyCode ? `${unsigned} ${currencyCode}` : unsigned;
  return tone === 'saving' ? `+${text}` : tone === 'overspend' ? `${MINUS}${text}` : text;
}

/** Short word of a deviation tone. */
export function spendingToneLabel(tone: SpendingTone): string {
  return tone === 'saving' ? 'экономия' : tone === 'overspend' ? 'перерасход' : 'в графике';
}

/** «1 дек – 31 дек 2026», «28 дек 2026 – 10 янв 2027». */
export function spendingPeriodText(startDate: string, endDate: string): string {
  const start = isoDateParts(startDate);
  const end = isoDateParts(endDate);
  if (!start || !end) {
    return `${startDate} – ${endDate}`;
  }
  return start.year === end.year
    ? `${dayMonth(startDate)} – ${dayMonth(endDate)} ${end.year}`
    : `${dayMonth(startDate)} ${start.year} – ${dayMonth(endDate)} ${end.year}`;
}

/**
 * Period of a plan, the same in the list and in the detail: a plan finished early (ADR-0019 §8) ends on its
 * `finishedOn`, the original end follows as «план до …».
 */
export function spendingPlanPeriodText(plan: { readonly startDate: string; readonly endDate: string; readonly finishedOn: string | null }): string {
  return plan.finishedOn
    ? `${spendingPeriodText(plan.startDate, plan.finishedOn)} · план до ${dayMonth(plan.endDate)}`
    : spendingPeriodText(plan.startDate, plan.endDate);
}

/** «день 5 из 20» (completed days of the active plan), «20 дней» for a future plan, «завершён» otherwise. */
export function spendingDaysText(status: SpendingPlanStatus, daysCompleted: number, daysTotal: number, daysLeft: number): string {
  switch (status) {
    case 'Active':
      return `день ${Math.min(daysCompleted + 1, daysTotal)} из ${daysTotal}`;
    case 'Future':
      return pluralDays(daysTotal);
    default:
      return daysLeft === 0 ? `${pluralDays(daysTotal)} · завершён` : pluralDays(daysTotal);
  }
}

/** «1 день», «3 дня», «20 дней». */
export function pluralDays(count: number): string {
  const mod10 = count % 10;
  const mod100 = count % 100;
  const word = mod10 === 1 && mod100 !== 11 ? 'день' : mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14) ? 'дня' : 'дней';
  return `${count} ${word}`;
}

/** Bar width of the period progress (completed days of all), 0–100 — geometry, not a financial figure. */
export function spendingDaysWidth(daysCompleted: number, daysTotal: number): number {
  return daysTotal > 0 ? Math.max(0, Math.min(100, Math.round((daysCompleted / daysTotal) * 100))) : 0;
}

export const SPENDING_STATUS_LABELS: Record<SpendingPlanStatus, string> = {
  Active: 'Активный',
  Future: 'Будущий',
  Completed: 'Завершён',
};

/** Label of the current-day average limit (ADR-0019 §6 «Текущий день»). */
export const TODAY_AVERAGE_LABEL = 'в среднем на день, включая сегодня';
