// Mirrors docs/api/openapi.yaml (tag Funds — ADR-0010 §4, В13–В16): Fund, FundAllocation, FundSpending,
// WalletReservation and the request schemas. A reservation never changes a wallet balance. Since stage 1 of the
// debt/fund merge (docs/PROGRESS.md) a fund is also a debt: money is reserved for a goal and spent against it.

import { CursorPage } from '../../shared/pagination/cursor-page';
import { Money } from '../../shared/money/money';
import { OperationPartRequest } from '../operations/operations-api.models';
import { ReserveMissingRate } from '../reporting/financial-plan.models';

export type FundStatus = 'Active' | 'Closed';

/**
 * #125 (ADR-0027): Goal — saving for a goal (no creditor); Debt — an interest-free private debt (creditor, return date).
 * Unclassified — a fund created before #125: the user chooses the type explicitly, it never goes back.
 */
export type FundKind = 'Unclassified' | 'Goal' | 'Debt';

/** A part of the current coverage of a position (ADR-0032 §3, #158): recomputed on every read, no binding. */
export interface FundAllocationCoveragePart {
  accountId: string;
  /** In the account currency. */
  amount: Money;
  /** In the position currency. */
  positionAmount: Money;
}

/**
 * A reserve position of the fund (ADR-0032 §2, #157): a stable id, the wallet, an optional account and the nominal in the
 * position currency (`amount.currencyId`, may differ from the account's and the fund's).
 */
export interface FundAllocation {
  /** #157: the stable position id — a release names it (#161). */
  id: string;
  walletId: string;
  /** null — the position of the whole wallet («Весь кошелёк»). */
  accountId: string | null;
  /** The nominal in the position currency. */
  amount: Money;
  /** In the fund currency at the current rate; null — no rate. */
  convertedAmount: Money | null;
  /** The uncovered part in the position currency (ADR-0032 §3). */
  deficit: Money;
  /** #158: the accounts covering the position now; absent on an old server. */
  coverage?: FundAllocationCoveragePart[];
  /** #158: pairs without a current rate the coverage needs. */
  missingRates?: ReserveMissingRate[];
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
  /** min(targetAmount, spent + reserved): reserved and spent stay separate amounts (reserve 400 + repaid 100 ≠ repaid 500). */
  covered: Money;
  /** The date the goal must be funded by (a Debt — the return date); null — no deadline. */
  targetDate: string | null;
  /** 0…100, the place in the debt repayment queue (higher first). #139: a fund has no contribution schedule. */
  priority: number;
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
}

/**
 * POST /funds/{id}/reserve and /release (#161, ADR-0032 §2, §4). Reserve: `walletId` + `currencyId` with `accountId` null — a
 * position of the whole wallet; with `accountId` — an addressed position in `currencyId`. Release: `allocationId` — that
 * position in its currency. The legacy `{ accountId, amount }` (in the account currency) is still accepted.
 */
export interface FundAllocationRequest {
  walletId?: string;
  accountId?: string | null;
  currencyId?: string;
  /** Release only. */
  allocationId?: string;
  /** > 0, in the position currency. */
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
