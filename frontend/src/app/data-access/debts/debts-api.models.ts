// Mirrors docs/api/openapi.yaml (tags Creditors, Loans — ADR-0010 §3): Creditor, Loan, LoanScheduleItem, Payment and
// the request schemas. Debts became funds (ADR-0010 В13–В16): see data-access/funds.

import { OperationPartRequest } from '../operations/operations-api.models';
import { CursorPage } from '../../shared/pagination/cursor-page';
import { Money } from '../../shared/money/money';

export interface Creditor {
  id: string;
  name: string;
  isActive: boolean;
}

export type CreditorPage = CursorPage<Creditor>;

/** `Repaid` is computed (counted payments cover the amount); `Cancelled` is terminal (ObligationStatus). */
export type ObligationStatus = 'Active' | 'Repaid' | 'Cancelled';

/**
 * A link between a loan and a real expense operation (ADR-0010, В4); only a transaction of kind Expense counts (ADR-0014 §4). Amount, date and wallet are read from
 * the operation as it is now; a soft-deleted operation stops being counted (`isCounted = false`).
 */
export interface Payment {
  /** The key of the payment: a payment has no id of its own (issue #46). */
  operationId: string;
  walletId: string;
  amount: Money;
  paymentDate: string;
  isCounted: boolean;
  isOperationDeleted: boolean;
  createdAt: string;
}

export type LoanScheduleItemStatus = 'Paid' | 'Partial' | 'Overdue' | 'Expected';

export interface LoanScheduleItem {
  dueDate: string;
  amount: Money;
  paidAmount: Money;
  outstandingAmount: Money;
  status: LoanScheduleItemStatus;
}

export interface Loan {
  id: string;
  creditorId: string;
  name: string;
  currencyId: string;
  amountToRepay: Money;
  paidAmount: Money;
  remainingAmount: Money;
  /** Sum of the schedule items — may differ from amountToRepay. */
  scheduledAmount: Money;
  startDate: string;
  status: ObligationStatus;
  /** The earliest not fully paid item (overdue included); null for a cancelled loan or an empty/paid schedule. */
  nextPayment: LoanScheduleItem | null;
  schedule: LoanScheduleItem[];
  payments: Payment[];
  /** R1b: the wallet loan payments are paid from (the forecast releases the linked fund reserve on its account); null — not set. */
  defaultWalletId?: string | null;
  /** R1b: the expense type of the payments — the budget category of this type counts the remaining payments. */
  expenseOperationTypeId?: string | null;
  cancelledAt: string | null;
  createdAt: string;
  updatedAt: string;
}

export type LoanPage = CursorPage<Loan>;

export interface LoanCreateRequest {
  creditorId: string;
  name: string;
  currencyId: string;
  amountToRepay: string;
  startDate: string;
  /** R1b: omitted/null — not set (PATCH is a full replacement: omitted clears it). */
  defaultWalletId?: string | null;
  expenseOperationTypeId?: string | null;
}

export type LoanUpdateRequest = Omit<LoanCreateRequest, 'currencyId'>;

export interface LoanScheduleItemInput {
  dueDate: string;
  amount: string;
}

export interface LoanScheduleReplaceRequest {
  items: LoanScheduleItemInput[];
}

export interface LoanScheduleGenerateRequest {
  firstPaymentDate: string;
  /** 1…600. */
  numberOfPayments: number;
}

/** Payment of a loan: a regular expense operation is created in the same transaction. */
export interface PaymentCreateRequest {
  /** Any wallet: the expense is in the loan currency on its account of it (К9; a missing one is created). */
  walletId: string;
  /** An active operation type with the Expense behavior. */
  operationTypeId: string;
  /** > 0 and not more than the remaining amount, in the loan currency. */
  amount: string;
  paymentDate: string;
  /** Explicit parts taken from other accounts, as in OperationCreateRequest; null/absent — the server splits. */
  parts?: OperationPartRequest[] | null;
}
