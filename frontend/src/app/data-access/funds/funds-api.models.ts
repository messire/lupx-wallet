// Mirrors docs/api/openapi.yaml (tag Funds — ADR-0010 §4, В13–В16): Fund, FundAllocation, FundSpending,
// WalletReservation and the request schemas. A reservation never changes a wallet balance. Since stage 1 of the
// debt/fund merge (docs/PROGRESS.md) a fund is also a debt: money is reserved for a goal and spent against it.

import { CursorPage } from '../../shared/pagination/cursor-page';
import { Money } from '../../shared/money/money';

export type FundStatus = 'Active' | 'Closed';

export interface FundAllocation {
  walletId: string;
  amount: Money;
  /** The wallet's reserve-coverage deficit, limited by this allocation. */
  deficit: Money;
}

/**
 * An expense counted against the fund's goal (POST /funds/{id}/spendings). Amount, date and wallet are read from the
 * operation as it is now; a soft-deleted operation stops being counted (`isCounted = false`).
 */
export interface FundSpending {
  operationId: string;
  walletId: string;
  amount: Money;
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
  /** Optional start date (for a former debt — the date it arose). */
  startDate?: string | null;
  /** Sum of the allocations. */
  reserved: Money;
  /** Sum of the counted expenses against the goal. */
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
  createdAt: string;
  updatedAt: string;
  closedAt?: string | null;
}

export type FundPage = CursorPage<Fund>;

/** Create and full-replace update share the shape; an omitted link is removed on update. */
export interface FundWriteRequest {
  name: string;
  targetAmount: string;
  currencyId: string;
  creditorName?: string | null;
  startDate?: string | null;
  linkedLoanId?: string | null;
}

export interface FundAllocationRequest {
  walletId: string;
  /** > 0, in the fund currency. */
  amount: string;
}

/** An expense against the fund's goal: a regular expense operation is created and linked in the same transaction. */
export interface FundSpendingRequest {
  /** A wallet in the fund currency. */
  walletId: string;
  /** An active operation type with the Expense behavior. */
  operationTypeId: string;
  /** > 0 and not more than the fund's `remaining`. */
  amount: string;
  spendingDate: string;
}

/** Per-wallet reservation overview: free = balance − reserved (may be negative); deficit = reserved − balance, if > 0. */
export interface WalletReservation {
  walletId: string;
  currencyId: string;
  balance: Money;
  reserved: Money;
  free: Money;
  deficit: Money;
}
