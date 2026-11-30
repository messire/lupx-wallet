import { LoanScheduleItemStatus, ObligationStatus, Payment } from '../../data-access/debts/debts-api.models';
import { BadgeTone } from '@shared/ui/badge/badge.component';
import { isPositiveAmount, isValidAmount } from '@shared/money/money';

/** Screen-state helpers of the Debts feature (debts and loans pages) — display labels, not API models. */

export const OBLIGATION_STATUS_LABELS: Record<ObligationStatus, string> = {
  Active: 'Активен',
  Repaid: 'Погашен',
  Cancelled: 'Отменён',
};

export const OBLIGATION_STATUS_TONES: Record<ObligationStatus, BadgeTone> = {
  Active: 'accent',
  Repaid: 'success',
  Cancelled: 'neutral',
};

export const SCHEDULE_STATUS_LABELS: Record<LoanScheduleItemStatus, string> = {
  Paid: 'Оплачен',
  Partial: 'Частично',
  Overdue: 'Просрочен',
  Expected: 'Ожидается',
};

export const SCHEDULE_STATUS_TONES: Record<LoanScheduleItemStatus, BadgeTone> = {
  Paid: 'success',
  Partial: 'warning',
  Overdue: 'danger',
  Expected: 'neutral',
};

/** A payment stops being counted when its operation was soft-deleted or no longer fits (Payment.isCounted). */
export function paymentStateLabel(payment: Payment): string {
  if (payment.isOperationDeleted) {
    return 'Операция удалена — не учитывается';
  }
  return payment.isCounted ? 'Учтён' : 'Не учитывается';
}

/** A wallet that can pay a debt/loan: same currency, not archived. */
export interface PaymentWalletOption {
  id: string;
  name: string;
  currencyId: string;
  accountingStartDate: string;
}

/** Values of the shared debt/loan create-edit form; `amount` is originalAmount (debt) or amountToRepay (loan). */
export interface ObligationFormValue {
  creditorId: string;
  name: string;
  currencyId: string;
  amount: string;
  startDate: string;
}

export function todayIso(): string {
  return new Date().toISOString().slice(0, 10);
}

/**
 * Whole percent `part / whole × 100` rounded down, on scaled BigInts (never `number`) — the visual progress of a
 * repayment. Null when `whole` is not positive: no progress without a positive original amount (03 §3.4).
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
