// Mirrors docs/api/openapi.yaml (tag Loans — ADR-0010 §3, ADR-0026 §11): Loan, LoanScheduleItem, Payment and the request
// schemas. Debts became funds (ADR-0010 В13–В16): see data-access/funds. Issue #140: no creditor dictionary — a loan stores
// its creditor as a name.

import { OperationPartRequest } from '../operations/operations-api.models';
import { CursorPage } from '../../shared/pagination/cursor-page';
import { Money } from '../../shared/money/money';

/** Issue #140: unique creditor names of saved loans (cancelled and repaid included) — suggestions of the creditor field. */
export interface LoanCreditorNames {
  data: string[];
}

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

/** Why «change the payment amount» is unavailable for an item (ADR-0026 §3); null — available. */
export type LoanScheduleAmountUnavailableReason = 'ItemPaid' | 'ItemExecuted' | 'LoanCancelled' | 'LoanRepaid';

export interface LoanScheduleItem {
  /** The item key with the loan (ADR-0026 §4): stable across amount changes and reloads; never an array index. */
  position: number;
  dueDate: string;
  amount: Money;
  paidAmount: Money;
  outstandingAmount: Money;
  status: LoanScheduleItemStatus;
  canChangeAmount: boolean;
  changeAmountUnavailableReason: LoanScheduleAmountUnavailableReason | null;
  /**
   * ADR-0026 §10: executed — due before the business date when the loan was created; status Paid, settled without any
   * payment or operation (paidAmount 0, nothing outstanding).
   */
  isExecuted: boolean;
}

/** ADR-0026 §7: a record stored before the schedule became the source of truth. */
export type LoanLegacyKind = 'EmptySchedule' | 'Mismatch';

export interface Loan {
  id: string;
  /** Issue #140: trimmed, 1–200 characters, stored in the loan. */
  creditorName: string;
  name: string;
  currencyId: string;
  amountToRepay: Money;
  paidAmount: Money;
  remainingAmount: Money;
  /** Sum of the schedule items — equals amountToRepay unless the loan is legacy (ADR-0026). */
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
  /** ADR-0026 §6: version of the schedule, total, status and payment facts — required by every schedule write. */
  scheduleRevision: string;
  isLegacy: boolean;
  legacyKind: LoanLegacyKind | null;
  /** ADR-0026 §10: Σ executed items; remaining = amountToRepay − paidAmount − executedAmount. */
  executedAmount: Money;
}

export type LoanPage = CursorPage<Loan>;

/** ADR-0026 §2: the monthly payment, the first date and exactly one of numberOfPayments / lastPaymentDate. */
export interface LoanScheduleTerms {
  monthlyPaymentAmount: string;
  firstPaymentDate: string;
  numberOfPayments?: number | null;
  lastPaymentDate?: string | null;
}

/** The loan is created with its schedule in one request; the total is the sum of the schedule. */
export interface LoanCreateRequest extends LoanScheduleTerms {
  creditorName: string;
  name: string;
  currencyId: string;
  /** R1b: omitted/null — not set (PATCH is a full replacement: omitted clears it). */
  defaultWalletId?: string | null;
  expenseOperationTypeId?: string | null;
}

/** Details only: the schedule and the total are never changed here. startDate omitted — unchanged. */
export interface LoanUpdateRequest {
  creditorName: string;
  name: string;
  startDate?: string | null;
  defaultWalletId?: string | null;
  expenseOperationTypeId?: string | null;
}

export interface LoanSchedulePreviewItem {
  position: number;
  dueDate: string;
  amount: string;
  /** ADR-0026 §10: due before the business date — stored executed. */
  isExecuted: boolean;
}

/** Server preview of the schedule of new terms (POST /loans/schedule-preview). */
export interface LoanSchedulePreview {
  items: LoanSchedulePreviewItem[];
  numberOfPayments: number;
  firstPaymentDate: string;
  lastPaymentDate: string;
  totalAmount: string;
  /** ADR-0026 §10: items stored executed at creation, their sum and the remaining amount after creation. */
  executedCount: number;
  executedAmount: string;
  remainingAmount: string;
}

/** An item of an explicit structure edit; position omitted — a new item. */
export interface LoanScheduleItemInput {
  position?: number | null;
  dueDate: string;
  amount: string;
}

export interface LoanScheduleReplaceRequest {
  items: LoanScheduleItemInput[];
  expectedRevision?: string;
  acceptLegacyReconciliation?: boolean;
}

/** «Fill the schedule» of a legacy loan with an empty schedule. */
export interface LoanScheduleGenerateRequest extends LoanScheduleTerms {
  expectedRevision: string;
  acceptLegacyReconciliation: boolean;
}

export type LoanScheduleAmountScope = 'Single' | 'ThisAndFollowing';

export interface LoanScheduleAmountChangeRequest {
  amount: string;
  scope: LoanScheduleAmountScope;
  expectedRevision?: string;
  acceptLegacyReconciliation?: boolean;
}

export interface LoanScheduleTotals {
  amountToRepay: Money;
  scheduledAmount: Money;
  paidAmount: Money;
  remainingAmount: Money;
  /** ADR-0026 §10: Σ executed items. */
  executedAmount: Money;
}

export interface LoanScheduleChangeRow {
  position: number;
  oldDueDate: string | null;
  oldAmount: Money | null;
  newDueDate: string | null;
  newAmount: Money | null;
  /** Paid part after the change (FIFO of the same counted payments). */
  paidAmount: Money;
  status: LoanScheduleItemStatus | null;
  affected: boolean;
  /** ADR-0026 §10: executed item (kept as is). */
  isExecuted: boolean;
}

/** Server preview of a schedule write: the same rules as the write (ADR-0026 §3). */
export interface LoanScheduleChangePreview {
  loanId: string;
  kind: 'Amount' | 'Structure' | 'Fill';
  scheduleRevision: string;
  isLegacy: boolean;
  legacyKind: LoanLegacyKind | null;
  requiresLegacyReconciliation: boolean;
  affectedCount: number;
  excludedPaidCount: number;
  before: LoanScheduleTotals;
  after: LoanScheduleTotals;
  rows: LoanScheduleChangeRow[];
}

/** ProblemDetails types the UI tells apart (ADR-0026 §6–§7). */
export const SCHEDULE_REVISION_CONFLICT_TYPE = 'https://lupexwallet/errors/debts-schedule-revision-conflict';
export const LEGACY_RECONCILIATION_REQUIRED_TYPE = 'https://lupexwallet/errors/debts-legacy-reconciliation-required';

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
