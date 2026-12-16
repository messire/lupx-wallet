// The optional fee of a transfer (issue #120, ADR-0012 §3; owner's decision of 2026-12-16): charged on top of the
// transfer amount N in the source currency, so the source account is debited G = N + F. Fixed — the entered amount;
// Percent — N × p / 100. The fee and the debit are exact decimal strings (ADR-0005), never rounded; only what is shown is
// rounded. The server computes the fee itself — the client never sends F or G, this is the preview and the client check.

import { addAmounts, compareAmounts, formatAmount, isValidAmount, isZeroAmount, roundToCurrency } from '../money/money';
import { percentOfAmount } from '../money/rate-math';
import { TransferFeeMode } from '../../data-access/transfers/transfers-api.models';

export type TransferFeeError = 'invalid' | 'negative' | 'percentTooBig';

export type TransferFeeResult = { fee: string; debit: string } | { error: TransferFeeError };

/**
 * The fee F and the debit G = N + F for a transfer amount `transferAmount` (N). `null` — no fee: an empty or zero value,
 * or N is not a valid positive amount yet (nothing to compute from). The value must already be a plain decimal string.
 */
export function computeTransferFee(transferAmount: string, mode: TransferFeeMode, value: string): TransferFeeResult | null {
  const typed = value.trim();
  if (typed === '') {
    return null;
  }
  if (!isValidAmount(typed)) {
    return { error: 'invalid' };
  }
  if (typed.startsWith('-') && !isZeroAmount(typed)) {
    return { error: 'negative' };
  }
  if (isZeroAmount(typed)) {
    return null;
  }
  if (mode === 'Percent' && compareAmounts(typed, '100') >= 0) {
    return { error: 'percentTooBig' };
  }
  const amount = transferAmount.trim();
  if (!isValidAmount(amount) || compareAmounts(amount, '0') <= 0) {
    return null;
  }
  const fee = mode === 'Percent' ? percentOfAmount(amount, typed) : typed;
  if (fee === null) {
    return { error: 'invalid' };
  }
  return { fee, debit: addAmounts(amount, fee) };
}

/**
 * The exact value when the shown (rounded to the currency) one hides digits: «2.49975» for 2.50 EUR; `null` when the
 * shown value is exact.
 */
export function exactAmountHint(amount: string, currencyCode: string | null | undefined): string | null {
  if (!isValidAmount(amount) || !currencyCode) {
    return null;
  }
  return compareAmounts(roundToCurrency(amount, currencyCode), amount) === 0 ? null : formatAmount(amount);
}

/**
 * How many fraction digits of an exact value are shown inline (review #120 R-120-3): an amount computed by the server
 * (N × R) can carry 28 of them; the inline text is cut with «…» and the full value goes to a tooltip.
 */
const EXACT_INLINE_FRACTION_DIGITS = 8;

/** «108.30911479…» for a long exact value; the value itself when it is short enough. */
function shortExact(exact: string): string {
  const dot = exact.indexOf('.');
  return dot >= 0 && exact.length - dot - 1 > EXACT_INLINE_FRACTION_DIGITS
    ? `${exact.slice(0, dot + 1 + EXACT_INLINE_FRACTION_DIGITS)}…`
    : exact;
}

/** «2.50 EUR» with the exact value when rounding hides digits: «2.50 EUR (точно 2.49975)»; a long one is cut with «…». */
export function amountWithExact(amount: string, currencyCode: string | null | undefined): string {
  const shown = currencyCode ? `${formatAmount(amount, currencyCode)} ${currencyCode}` : formatAmount(amount);
  const exact = exactAmountHint(amount, currencyCode);
  return exact ? `${shown} (точно ${shortExact(exact)})` : shown;
}

/** The full exact value for a tooltip when {@link amountWithExact} had to cut it; `null` otherwise. */
export function exactAmountTitle(amount: string, currencyCode: string | null | undefined): string | null {
  const exact = exactAmountHint(amount, currencyCode);
  return exact && shortExact(exact) !== exact ? `Точно: ${exact}${currencyCode ? ` ${currencyCode}` : ''}` : null;
}

/**
 * The fee as a list row shows it (review #120 N4): rounded to the currency like any amount, but a non-zero fee that
 * rounds to zero («0.00 EUR» for 0.001 EUR) is shown exactly instead, so the row never claims a zero fee.
 */
export function feeAmountText(amount: string, currencyCode: string | null | undefined, rounded: string): string {
  if (!currencyCode || !isValidAmount(amount) || isZeroAmount(amount) || !isZeroAmount(roundToCurrency(amount, currencyCode))) {
    return rounded;
  }
  return `${formatAmount(amount)} ${currencyCode}`;
}
