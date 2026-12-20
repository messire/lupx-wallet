import { todayIsoDate } from '@shared/ui/date-input/calendar-date';
import {
  LoanScheduleAmountUnavailableReason,
  LoanScheduleItem,
  LoanScheduleItemStatus,
  LoanScheduleTerms,
  ObligationStatus,
  Payment,
} from '../../data-access/debts/debts-api.models';
import { BadgeTone } from '@shared/ui/badge/badge.component';

/** Screen-state helpers of the Debts feature (the loans page) — display labels, not API models. */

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

/** ADR-0026 §10: an executed item (settled at creation without payments) is shown as «Исполнен», otherwise by its status. */
export function scheduleItemStatusLabel(item: Pick<LoanScheduleItem, 'status' | 'isExecuted'>): string {
  return item.isExecuted ? 'Исполнен' : SCHEDULE_STATUS_LABELS[item.status];
}

/** A payment stops being counted when its operation was soft-deleted or no longer fits (Payment.isCounted). */
export function paymentStateLabel(payment: Payment): string {
  if (payment.isOperationDeleted) {
    return 'Операция удалена — не учитывается';
  }
  return payment.isCounted ? 'Учтён' : 'Не учитывается';
}

/** A wallet that can pay a loan: any currency, not archived (К9: the expense is in the loan currency). */
export interface PaymentWalletOption {
  id: string;
  name: string;
  /** The wallet's display currency. */
  currencyId: string;
  /** The date an account created by the payment gets (К1, К4). */
  accountingStartDate: string;
  /** The wallet's accounts; absent — read as one account of `currencyId` starting at `accountingStartDate`. */
  accounts?: PaymentAccountOption[];
}

export interface PaymentAccountOption {
  id: string;
  currencyId: string;
  accountingStartDate: string;
  isArchived: boolean;
}

/** The earliest payment date on the wallet in `currencyId`: its account of that currency, else the wallet's date (a new account). */
export function paymentAccountingStart(wallet: PaymentWalletOption, currencyId: string): string {
  return wallet.accounts?.find((account) => account.currencyId === currencyId)?.accountingStartDate ?? wallet.accountingStartDate;
}

/**
 * «Счёта в USD в кошельке нет — он будет создан» (К1, К9). К10 «Б» (ADR-0012 М18): an archived account of the currency
 * takes the expense and is returned from the archive — kept here so another answer changes only this.
 */
export function paymentAccountHint(wallet: PaymentWalletOption | undefined, currencyId: string, currencyCode: string): string | null {
  if (!wallet || !wallet.accounts) {
    return null;
  }
  const account = wallet.accounts.find((candidate) => candidate.currencyId === currencyId);
  if (!account) {
    return `Счёта в ${currencyCode} в кошельке нет — он будет создан при платеже`;
  }
  return account.isArchived ? `Счёт ${currencyCode} этого кошелька в архиве — он будет возвращён из архива, платёж запишется на него` : null;
}

/**
 * Values of the loan create-edit form (ADR-0026): creating takes the schedule terms (the total is the sum of the
 * schedule — never typed); editing changes details only, `terms` is null there.
 */
export interface ObligationFormValue {
  /** Issue #140: the creditor as text (trimmed on submit), not a dictionary id. */
  creditorName: string;
  name: string;
  currencyId: string;
  /** Edit only: the loan's start date; '' on create (the server takes the first payment date). */
  startDate: string;
  /** R1b: '' — not set. */
  defaultWalletId: string;
  /** R1b: '' — not set. */
  expenseOperationTypeId: string;
  /** Create only: the monthly payment and the term. */
  terms: LoanScheduleTerms | null;
}

/** How the term of a new schedule is given: the number of payments or the last payment date (exactly one, ADR-0026 §2). */
export type LoanTermMode = 'count' | 'last';

export interface LoanTermsFormValue {
  monthlyPaymentAmount: string;
  firstPaymentDate: string;
  termMode: LoanTermMode;
  numberOfPayments: string;
  lastPaymentDate: string;
}

/** The request terms of the form value: only the chosen one of numberOfPayments / lastPaymentDate is sent. */
export function loanScheduleTerms(value: LoanTermsFormValue): LoanScheduleTerms {
  return value.termMode === 'count'
    ? { monthlyPaymentAmount: value.monthlyPaymentAmount.trim(), firstPaymentDate: value.firstPaymentDate, numberOfPayments: Number(value.numberOfPayments) }
    : { monthlyPaymentAmount: value.monthlyPaymentAmount.trim(), firstPaymentDate: value.firstPaymentDate, lastPaymentDate: value.lastPaymentDate };
}

export const SCHEDULE_AMOUNT_UNAVAILABLE_LABELS: Record<LoanScheduleAmountUnavailableReason, string> = {
  ItemPaid: 'Платёж уже оплачен',
  ItemExecuted: 'Платёж исполнен',
  LoanCancelled: 'Кредит отменён',
  LoanRepaid: 'Кредит погашен',
};

/** The business date «today» (ADR-0020 §1), see `todayIsoDate`. */
export function todayIso(): string {
  return todayIsoDate();
}
