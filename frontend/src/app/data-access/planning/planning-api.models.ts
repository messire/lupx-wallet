// Mirrors docs/api/openapi.yaml (tag Planning — ADR-0010 §6): PlannedTransaction, Recurrence, PlannedOccurrence
// and the request schemas. Occurrences are computed by the server from the recurrence rule, not stored.

import { OperationPartRequest } from '../operations/operations-api.models';
import { CursorPage } from '../../shared/pagination/cursor-page';
import { Money } from '../../shared/money/money';

export type RecurrenceFrequency = 'Daily' | 'Weekly' | 'Monthly' | 'Yearly';

/**
 * The day of week/month/year is taken from `startDate`; for Monthly a missing day of month falls back to the
 * last day of that month. Monthly may set `dayOfMonth` (ADR-0010 §6): every occurrence falls on that day, clamped to the
 * month's last day (31 = the last day of every month); `startDate` must fall on it. At most one of `until`/`count`
 * ends the rule; neither — it never ends.
 */
export interface Recurrence {
  frequency: RecurrenceFrequency;
  /** 1…1000, default 1. */
  interval?: number;
  /** The last possible occurrence date (inclusive). */
  until?: string | null;
  /** Total occurrences, the first one included. */
  count?: number | null;
  /** Monthly only: 1…31; null — the day of `startDate`. */
  dayOfMonth?: number | null;
}

export type PlanDirection = 'Income' | 'Expense';
export type PlanStatus = 'Active' | 'Finished';

/**
 * R1b (ADR-0020 §2): the explicit link of a planned expense to a loan. Pending — a possible duplicate (the forecast of
 * the affected period is partial); Confirmed — the plan is a view of the loan schedule (one flow, executed only by a loan
 * payment); Rejected / Independent — two independent flows.
 */
export type LoanLinkState = 'Pending' | 'Confirmed' | 'Rejected' | 'Independent';

export interface PlannedTransaction {
  id: string;
  operationTypeId: string;
  /** Taken from the operation type. */
  direction: PlanDirection;
  /** Carries the plan currency (`amount.currencyId`). */
  amount: Money;
  /**
   * Reset to null if the wallet was deleted. A wallet of any currency (ADR-0012: the operation is created in the plan
   * currency on the wallet's account of it), so a currency change of the wallet no longer resets it.
   */
  walletId?: string | null;
  description?: string | null;
  startDate: string;
  recurrence?: Recurrence | null;
  status: PlanStatus;
  hasExecutions: boolean;
  createdAt: string;
  updatedAt: string;
  finishedAt?: string | null;
  /** Amount from a date on (ADR-0010 §6, В12), ordered by date. */
  amountChanges?: PlannedAmountChange[];
  /** R1b: the linked loan; null — no link (independent flows). */
  loanId?: string | null;
  loanLinkState?: LoanLinkState | null;
  /** R1b: the fund goal the plan pays — its forecast payment releases the fund reserve on the plan account. */
  fundId?: string | null;
}

export interface PlannedLoanLinkRequest {
  loanId: string;
  state: LoanLinkState;
}

export interface PlannedFundLinkRequest {
  fundId: string;
}

/** Plan amount for occurrences on or after `effectiveFrom` (until the next change). */
export interface PlannedAmountChange {
  effectiveFrom: string;
  amount: Money;
}

export type PlannedTransactionPage = CursorPage<PlannedTransaction>;

/** POST and the full-replace PATCH share the shape. */
export interface PlannedTransactionWriteRequest {
  operationTypeId: string;
  amount: string;
  currencyId: string;
  walletId?: string | null;
  description?: string | null;
  startDate: string;
  /** null — a one-off plan. */
  recurrence?: Recurrence | null;
}

export type OccurrenceStatus = 'Expected' | 'PartiallyExecuted' | 'Executed' | 'Skipped';

export interface PlannedOccurrenceExecution {
  operationId: string;
  /** The current amount of the operation, 0 for a soft-deleted one. */
  amount: Money;
  isOperationDeleted: boolean;
  executedAt: string;
}

export interface PlannedOccurrence {
  plannedTransactionId: string;
  /** The original schedule date — the occurrence identifier in paths. */
  occurrenceDate: string;
  /** The actual date (after a move). */
  effectiveDate: string;
  operationTypeId: string;
  direction: PlanDirection;
  walletId?: string | null;
  description?: string | null;
  /** The plan amount or the changed occurrence amount. */
  plannedAmount: Money;
  executedAmount: Money;
  /** plannedAmount − executedAmount; 0 for skipped, executed and finished-plan occurrences. */
  expectedAmount: Money;
  status: OccurrenceStatus;
  /** effectiveDate is before the business date «today» (ADR-0020 §1) and the occurrence is still expected. */
  isOverdue: boolean;
  isMoved: boolean;
  isAmountChanged: boolean;
  executions: PlannedOccurrenceExecution[];
  /** R1b: the state of the plan's loan link; Confirmed — executed only by a loan payment. */
  loanLinkState?: LoanLinkState | null;
  /** R1b: the fund the plan pays; its execution is a spending of the fund (release blocker #96). */
  fundId?: string | null;
}

/** Not paginated; the period is at most 731 days. */
export interface PlannedOccurrenceList {
  from: string;
  to: string;
  data: PlannedOccurrence[];
}

/** Every field is optional: plan wallet, remaining expected amount and effective date by default. */
/**
 * The operation is created in the plan currency on the wallet's account of it (a missing one is created, К1); an
 * expense takes the rest from the other accounts (ADR-0012 §2), `parts` — explicit parts, as in OperationCreateRequest.
 */
export interface PlannedOccurrenceExecuteRequest {
  walletId?: string | null;
  amount?: string | null;
  operationDate?: string | null;
  /** Only for an expense; null/absent — the server splits by itself. */
  parts?: OperationPartRequest[] | null;
  /** Only for a plan linked to a fund in another currency: fund currency units per plan currency unit; absent — current rate. */
  manualRate?: string | null;
}

export interface PlannedOccurrenceExecutionResult {
  occurrence: PlannedOccurrence;
  operationId: string;
}
