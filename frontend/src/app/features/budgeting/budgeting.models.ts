import { isPositiveAmount, isValidAmount } from '@shared/money/money';

/** Screen-state helpers of the Budgeting feature — display only, every amount comes from BudgetExecution. */

/**
 * Whole percent `part / whole × 100` rounded down, on scaled BigInts (never `number`). Null when `whole` is zero,
 * negative or invalid: a zero limit has no meaningful percentage (03 §3.3 — no fake limit, no division by zero).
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
