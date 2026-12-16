// The optional fee of a transfer (issue #120, ADR-0012 §3): kept out of the full debit G in the source currency.
// Fixed — the entered amount; Percent — G × p / 100 (the base is always the full debit). N = G − F takes part in the
// conversion. Exact decimal strings only (ADR-0005): the fee and N are never rounded; only what is shown is rounded.
// The server computes the fee itself — the client never sends F, this is the preview and the client-side check only.

import { compareAmounts, formatAmount, isValidAmount, isZeroAmount, roundToCurrency, subtractAmounts } from '../money/money';
import { percentOfAmount } from '../money/rate-math';
import { TransferFeeMode } from '../../data-access/transfers/transfers-api.models';

export type TransferFeeError = 'invalid' | 'negative' | 'percentTooBig' | 'notLessThanAmount';

export type TransferFeeResult = { fee: string; net: string } | { error: TransferFeeError };

/**
 * The fee F and N = G − F for a debit `gross` (a valid positive amount). `null` — no fee: an empty or zero value, or the
 * debit is not a valid amount yet (nothing to compare with). The value must already be a plain decimal string.
 */
export function computeTransferFee(gross: string, mode: TransferFeeMode, value: string): TransferFeeResult | null {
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
  const amount = gross.trim();
  if (!isValidAmount(amount) || compareAmounts(amount, '0') <= 0) {
    return null;
  }
  const fee = mode === 'Percent' ? percentOfAmount(amount, typed) : typed;
  if (fee === null) {
    return { error: 'invalid' };
  }
  if (compareAmounts(fee, amount) >= 0) {
    return { error: 'notLessThanAmount' };
  }
  return { fee, net: subtractAmounts(amount, fee) };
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

/** «2.50 EUR» with the exact value when rounding hides digits: «2.50 EUR (точно 2.49975)». */
export function amountWithExact(amount: string, currencyCode: string | null | undefined): string {
  const shown = currencyCode ? `${formatAmount(amount, currencyCode)} ${currencyCode}` : formatAmount(amount);
  const exact = exactAmountHint(amount, currencyCode);
  return exact ? `${shown} (точно ${exact})` : shown;
}
