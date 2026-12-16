import { isValidAmount } from './money';

// Exact decimal arithmetic for conversions by an exchange rate (ADR-0005: never through `number`): transfers
// (ADR-0012 §3, М2), the expense split preview (М7), funds, planning and debts.

interface Scaled {
  units: bigint;
  scale: number;
}

function parse(value: string): Scaled {
  const trimmed = value.trim();
  const negative = trimmed.startsWith('-');
  const [integerPart, decimalPart = ''] = (negative ? trimmed.slice(1) : trimmed).split('.');
  const units = BigInt(integerPart + decimalPart);
  return { units: negative ? -units : units, scale: decimalPart.length };
}

/** Divides with rounding half away from zero. */
function divideRounded(numerator: bigint, denominator: bigint): bigint {
  const negative = numerator < 0n !== denominator < 0n;
  const n = numerator < 0n ? -numerator : numerator;
  const d = denominator < 0n ? -denominator : denominator;
  const quotient = (n * 2n + d) / (d * 2n);
  return negative ? -quotient : quotient;
}

function format(units: bigint, scale: number): string {
  const negative = units < 0n;
  const digits = (negative ? -units : units).toString().padStart(scale + 1, '0');
  const integerPart = digits.slice(0, digits.length - scale);
  const decimalPart = digits.slice(digits.length - scale);
  const result = `${integerPart}${scale > 0 ? `.${decimalPart}` : ''}`;
  return negative && /[1-9]/.test(result) ? `-${result}` : result;
}

/**
 * `amount × rate`, rounded half away from zero to `fractionDigits` decimals ("100" × "1.0832" → "108.32").
 * `null` if either value is not a valid amount.
 */
export function multiplyByRate(amount: string, rate: string, fractionDigits = 2): string | null {
  if (!isValidAmount(amount) || !isValidAmount(rate)) {
    return null;
  }
  const left = parse(amount);
  const right = parse(rate);
  const product = left.units * right.units;
  const scale = left.scale + right.scale;
  const rounded = scale > fractionDigits ? divideRounded(product, 10n ** BigInt(scale - fractionDigits)) : product * 10n ** BigInt(fractionDigits - scale);
  return format(rounded, fractionDigits);
}

/**
 * `numerator / denominator` rounded to `fractionDigits` decimals ("108.32" / "100" → "1.0832"), trailing zeros
 * removed. `null` for an invalid value or a zero denominator.
 */
export function divideAmounts(numerator: string, denominator: string, fractionDigits = 6): string | null {
  if (!isValidAmount(numerator) || !isValidAmount(denominator)) {
    return null;
  }
  const top = parse(numerator);
  const bottom = parse(denominator);
  if (bottom.units === 0n) {
    return null;
  }
  // value = (top.units / 10^top.scale) / (bottom.units / 10^bottom.scale); scaled by 10^fractionDigits.
  const shift = fractionDigits + bottom.scale - top.scale;
  const scaledTop = shift >= 0 ? top.units * 10n ** BigInt(shift) : top.units;
  const scaledBottom = shift >= 0 ? bottom.units : bottom.units * 10n ** BigInt(-shift);
  return trimZeros(format(divideRounded(scaledTop, scaledBottom), fractionDigits));
}

/** A rate for display: at most `fractionDigits` decimals, trailing zeros removed ("1.083200000" → "1.0832"). */
export function formatRate(rate: string, fractionDigits = 6): string {
  if (!isValidAmount(rate)) {
    return rate;
  }
  return divideAmounts(rate, '1', fractionDigits) ?? rate;
}

/** Absolute value of a valid amount string ("-12.5" → "12.5"). */
export function absAmount(amount: string): string {
  const trimmed = amount.trim();
  return trimmed.startsWith('-') ? trimmed.slice(1) : trimmed;
}

function trimZeros(value: string): string {
  return value.includes('.') ? value.replace(/\.?0+$/, '') : value;
}

/**
 * Exact `left × right`, never rounded (scale = the sum of the scales, trailing zeros removed): "99.99" × "0.025" →
 * "2.49975". `null` if either value is not a valid amount.
 */
export function multiplyAmounts(left: string, right: string): string | null {
  if (!isValidAmount(left) || !isValidAmount(right)) {
    return null;
  }
  const a = parse(left);
  const b = parse(right);
  return trimZeros(format(a.units * b.units, a.scale + b.scale));
}

/** Exact `amount × percent / 100`, never rounded ("99.99", "2.5" → "2.49975"); `null` for an invalid value. */
export function percentOfAmount(amount: string, percent: string): string | null {
  if (!isValidAmount(amount) || !isValidAmount(percent)) {
    return null;
  }
  const a = parse(amount);
  const b = parse(percent);
  return trimZeros(format(a.units * b.units, a.scale + b.scale + 2));
}
