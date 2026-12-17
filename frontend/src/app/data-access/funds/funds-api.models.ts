// Mirrors docs/api/openapi.yaml (tag Funds — ADR-0010 §4, В13–В16): Fund, FundAllocation, FundSpending,
// WalletReservation and the request schemas. A reservation never changes a wallet balance. Since stage 1 of the
// debt/fund merge (docs/PROGRESS.md) a fund is also a debt: money is reserved for a goal and spent against it.

import { CursorPage } from '../../shared/pagination/cursor-page';
import { Money } from '../../shared/money/money';
import { OperationPartRequest } from '../operations/operations-api.models';

export type FundStatus = 'Active' | 'Closed';

/**
 * #125 (ADR-0027): Goal — saving for a goal (no creditor); Debt — an interest-free private debt (creditor, return date).
 * Unclassified — a fund created before #125: the user chooses the type explicitly, it never goes back.
 */
export type FundKind = 'Unclassified' | 'Goal' | 'Debt';

/** A reserve of the fund on one account (ADR-0012 М3): kept in the account currency, converted when read. */
export interface FundAllocation {
  walletId: string;
  accountId: string;
  /** In the account currency (question 9). */
  amount: Money;
  /** In the fund currency at the current rate; null — no rate. */
  convertedAmount: Money | null;
  /** The account's reserve-coverage deficit, limited by this allocation, in the account currency. */
  deficit: Money;
}

/**
 * An expense counted against the fund's goal (POST /funds/{id}/spendings). Amount, date and wallet are read from the
 * operation as it is now; a soft-deleted operation stops being counted (`isCounted = false`).
 */
export interface FundSpending {
  operationId: string;
  walletId: string;
  /** The account of the operation currency. */
  accountId: string;
  /** In the operation currency (may differ from the fund currency, ADR-0012 М8). */
  amount: Money;
  /** Units of the fund currency for 1 unit of the operation currency; null — the current rate is used. */
  manualRate: string | null;
  /** In the fund currency (by the manual rate, else the current one); null — no rate and no manual rate. */
  convertedAmount: Money | null;
  spendingDate: string;
  isCounted: boolean;
}

export interface Fund {
  id: string;
  name: string;
  currencyId: string;
  targetAmount: Money;
  /** Optional free-text creditor (who the money is owed to), up to 200 characters. */
  creditorName?: string | null;
  /** Read-only (#125): the business date of the creation; a fund before #125 keeps its stored date. */
  startDate?: string | null;
  /** #125: the explicit type; a fund of an old server without the field is Unclassified. */
  kind?: FundKind;
  /** #125: Debt only — the return date passed with something left to return. */
  isOverdue?: boolean;
  /** #126: an active Debt without a legacy loan link — in the shared repayment queue of a plan. */
  inDebtQueue?: boolean;
  /** Sum of the allocations in the fund currency (their convertedAmount). */
  reserved: Money;
  /** Sum of the counted expenses against the goal in the fund currency (their convertedAmount). */
  spent: Money;
  /** (spent + reserved) / targetAmount, capped at 1, as an unrounded decimal string. */
  progress: string;
  /** Left to the target, max(targetAmount − spent, 0), computed by the backend. */
  remaining: Money;
  /** Still to set aside, max(remaining − reserved, 0), computed by the backend. */
  toReserve: Money;
  /** spent ≥ targetAmount — the fund shows «Достигнут» and stays active until closed manually. */
  isReached: boolean;
  /** Sum of the allocations' coverage deficits (0 for a closed fund). */
  deficit: Money;
  /** Legacy link to a loan (#125: read-only, no new links are created). */
  linkedLoanId?: string | null;
  status: FundStatus;
  /** The fund has had reserves (even released ones) — it can be closed but not deleted. */
  hasAllocationHistory: boolean;
  /** The fund has expenses against its goal — it can be closed but not deleted. */
  hasSpendings: boolean;
  /** Expenses against the goal, the not counted ones (deleted operation) included. */
  spendings: FundSpending[];
  /** Non-zero allocations in creation order. */
  allocations: FundAllocation[];
  /** The earliest date of the current rates applied to convert into the fund currency; null — nothing was converted. */
  ratesAsOfDate: string | null;
  /** Currencies of allocations and spendings without a rate to the fund currency — left out of the totals. */
  missingRateCurrencyIds: string[];
  createdAt: string;
  updatedAt: string;
  closedAt?: string | null;
  // ---- R3 (ADR-0020 §4, ADR-0023) ----
  /** min(targetAmount, spent + reserved): reserved and spent stay separate amounts (reserve 400 + repaid 100 ≠ repaid 500). */
  covered: Money;
  /** The date the goal must be funded by (not a payment date); null — no deadline. */
  targetDate: string | null;
  /** 0…100, higher first among automatic contributions on the same date. */
  priority: number;
  strategy: FundStrategy;
  /** Automatic schedule (Fixed/Deadline/Surplus); null for Manual. */
  contribution: FundContributionSettings | null;
  /** The nearest open contribution (any schedule of the fund); null — none in the next year. */
  nextContribution: FundNextContribution | null;
  /** Deadline: what cannot be planned before the target date (no dates left); null otherwise. */
  scheduleDeficit: Money | null;
}

export type FundStrategy = 'Manual' | 'Fixed' | 'Deadline' | 'Surplus';

export type FundContributionScheduleKind = 'ReservePlan' | 'Strategy';

export interface FundContributionSettings {
  walletId: string;
  /** The contribution account currency. */
  currencyId: string;
  /** The active account of that currency in the wallet; null — none or archived. */
  accountId: string | null;
  /** Day of month 1…31 (the last day in a shorter month). */
  day: number;
  /** Fixed only — in the account currency. */
  amount: Money | null;
  startDate: string | null;
  revision: number;
  effectiveFrom: string;
}

export interface FundNextContribution {
  scheduleId: string;
  scheduleKind: FundContributionScheduleKind;
  revision: number;
  originalDate: string;
  date: string;
  /** In the account currency; null — Surplus (the projection decides) or no rate. */
  amount: Money | null;
  status: 'Planned' | 'NeedsReconciliation' | 'PartiallyExecuted';
}

export interface FundContributionSettingsRequest {
  walletId: string;
  currencyId: string;
  day: number;
  /** Fixed only, > 0, in the account currency. */
  amount?: string | null;
  startDate?: string | null;
}

/** The occurrence key (scheduleId, revision, originalDate) and, for execute/reconcile, the TOTAL executed amount. */
export interface FundContributionRequest {
  scheduleId: string;
  revision: number;
  originalDate: string;
  executedAmount?: string;
}

export type FundContributionExecutionStatus = 'Planned' | 'NeedsReconciliation' | 'PartiallyExecuted' | 'Executed' | 'RemainderCancelled';

/** A recorded execution of an occurrence; never deleted (history). Amounts in the account currency. */
export interface FundContributionExecution {
  id: string;
  fundId: string;
  scheduleId: string;
  scheduleKind: FundContributionScheduleKind;
  revision: number;
  originalDate: string;
  accountId: string;
  /** Fixed when first executed; null — Surplus. */
  plannedAmount: Money | null;
  executedAmount: Money;
  outstandingAmount: Money;
  status: FundContributionExecutionStatus;
  isReconciliation: boolean;
  /** Part of executedAmount bound to the initial reserve by a reconciliation (no allocation behind it); 0 — not a reconciliation. */
  reconciledAmount: Money;
  createdAt: string;
  updatedAt: string;
}

export type FundPage = CursorPage<Fund>;

/** Create and full-replace update share the shape; an omitted link is removed on update. */
export interface FundWriteRequest {
  name: string;
  targetAmount: string;
  currencyId: string;
  /** #125: Goal or Debt; omitted on PATCH — the type stays. */
  kind?: Exclude<FundKind, 'Unclassified'>;
  /** Debt only (a Goal has no creditor). */
  creditorName?: string | null;
  targetDate?: string | null;
  priority?: number;
  strategy?: FundStrategy;
  /** Required for Fixed/Deadline/Surplus; ignored for Manual. */
  contribution?: FundContributionSettingsRequest | null;
}

/** A reserve/release on an account of any currency (ADR-0012 М3). */
export interface FundAllocationRequest {
  accountId: string;
  /** > 0, in the account currency. */
  amount: string;
}

/** An expense against the fund's goal: a regular expense operation is created and linked in the same transaction. */
export interface FundSpendingRequest {
  /** Any wallet (ADR-0012 М8). */
  walletId: string;
  /** An active operation type with the Expense behavior. */
  operationTypeId: string;
  /** > 0, in `currencyId`; converted — not more than the fund's `remaining`. */
  amount: string;
  spendingDate: string;
  /** The expense currency; null/absent — the fund currency. A missing account of it is created (К1). */
  currencyId?: string | null;
  /** Units of the fund currency for 1 unit of the expense currency (> 0); null/absent — the current rate. */
  manualRate?: string | null;
  /** Critic N8 (issue #130): the optional description of the created expense, ≤ 255 characters; absent — none. */
  description?: string | null;
  /** Explicit parts taken from other accounts, as in OperationCreateRequest; null/absent — the server splits. */
  parts?: OperationPartRequest[] | null;
}

export type FundReservePlanFrequency = 'Once' | 'Monthly';

/**
 * A reserve plan — a planned top-up of the fund from an account (ADR-0017 §14). It creates no reserve: in the
 * financial plan forecast an occurrence raises reserved and lowers free on its date, cash stays the same.
 */
export interface FundReservePlan {
  id: string;
  fundId: string;
  accountId: string;
  /** The account's wallet; null when the account was deleted. */
  walletId: string | null;
  /** In the account currency. */
  amount: Money;
  frequency: FundReservePlanFrequency;
  /** Date of the (first) occurrence. */
  startDate: string;
  /** Monthly only: the last possible occurrence, inclusive; null — open-ended. */
  endDate: string | null;
  createdAt: string;
  updatedAt: string;
  /** R3: schedule revision (a new one on a start date or frequency change). */
  revision: number;
  /** R3: first date of the current revision. */
  effectiveFrom: string;
  /** R3: dates before it are not planned (no retroactive contributions). */
  trackingStart: string;
}

/** Create and full-replace update share the shape. */
export interface FundReservePlanRequest {
  /** An account of any currency (ADR-0012 М3). */
  accountId: string;
  /** > 0, in the account currency. */
  amount: string;
  frequency: FundReservePlanFrequency;
  startDate: string;
  /** Monthly only, not before startDate. */
  endDate?: string | null;
}

/** Reserves on one account, in the account currency: free = balance − reserved — the limit of a new reserve (К2). */
export interface AccountReservation {
  accountId: string;
  currencyId: string;
  isArchived: boolean;
  balance: Money;
  reserved: Money;
  free: Money;
  deficit: Money;
}

/**
 * Per-wallet reservation overview in the wallet's display currency at the current rate (accounts without a rate are
 * left out, `excludedAccountIds`): free = balance − reserved (may be negative); deficit = reserved − balance, if > 0.
 */
export interface WalletReservation {
  walletId: string;
  /** The wallet's display currency (of balance/reserved/free/deficit). */
  currencyId: string;
  accounts: AccountReservation[];
  ratesAsOfDate: string | null;
  excludedAccountIds: string[];
  balance: Money;
  reserved: Money;
  free: Money;
  deficit: Money;
}
