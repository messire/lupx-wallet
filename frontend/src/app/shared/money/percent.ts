import { isPositiveAmount, isValidAmount } from './money';

/**
 * Display percentages of progress bars (budgets, repayments, the Dashboard) — the single implementation shared by the
 * features (they must not import each other, `npm run check:boundaries`). Every amount comes from the server; this
 * only turns two server amounts into a whole percentage for a bar and its label.
 */

/**
 * Whole percent `part / whole × 100` rounded down, on scaled BigInts (never `number`). Null when `whole` is zero,
 * negative or invalid: a zero limit / original amount has no meaningful percentage (no division by zero).
 */
export function percentOf(part: string, whole: string): string | null {
  if (!isValidAmount(part) || !isValidAmount(whole) || !isPositiveAmount(whole)) {
    return null;
  }
  const scale = Math.max(decimals(part), decimals(whole));
  return ((toUnits(part, scale) * 100n) / toUnits(whole, scale)).toString();
}

/** Visual bar width 0…100 for an exact percentage string; the text next to the bar keeps the real value. */
export function meterWidth(percent: string | null): number {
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
