// Mirrors docs/api/openapi.yaml (Operation, OperationPart, OperationPartRequest, OperationCreateRequest,
// OperationUpdateRequest, StatedBalanceRequest, ExpenseSplitRequest, ExpenseSplitProposalPart,
// ExpenseSplitProposal, OperationPage schemas).

import { CursorPage } from '../../shared/pagination/cursor-page';
import { Money } from '../../shared/money/money';

/** The only adjustment mode: a signed change of the balance (ADR-0003 §6). */
export type AdjustmentMode = 'Delta';

/**
 * A part of an expense written off one account (ADR-0012 §2). The first part is the account of the
 * operation currency (its effect, rate 1), then the accounts the rest was taken from, in write-off order.
 */
export interface OperationPart {
  accountId: string;
  /** Written off the account, in the account currency, signed (negative for an expense). */
  amount: Money;
  /** Covered by this part, in the operation currency (unsigned). */
  coveredAmount: Money;
  /** |amount| / coveredAmount — units of the account currency for 1 unit of the operation currency. */
  rate: string;
  /** The rate was set by the user (М7), not the current one. */
  isManualRate: boolean;
}

export interface Operation {
  id: string;
  walletId: string;
  /**
   * The account of the operation currency (account C, ADR-0012 §2); `amount.currencyId` is its currency.
   * Required in the contract; optional here so a stage-1 response (the deploy window) and stage-1 test fixtures
   * of other features still type-check — read it as possibly absent.
   */
  accountId?: string;
  /** Spill parts of an expense; empty when only `accountId` is affected. Required in the contract, see `accountId`. */
  parts?: OperationPart[];
  /** Null only for a correction amount (`isCorrection = true`). */
  operationTypeId: string | null;
  /** For a correction amount: the signed amount calculated by the system. */
  amount: Money;
  operationDate: string;
  /** Set only when operationType references behaviorKind = Adjustment (Q3). */
  adjustmentMode: AdjustmentMode | null;
  /** ADR-0003 §6: a system record that reconciles the operations with a stated balance.
   *  It cannot be edited, deleted or restored (409); the client derives its title from the amount sign. */
  isCorrection: boolean;
  /** The balance at the end of `operationDate` stated by the user; set only for a correction amount. */
  statedBalance: Money | null;
  /** Non-null means the operation is part of a transfer (see UC-17): it cannot be
   *  edited/deleted directly via /operations, only via /transfers/{transferId}. */
  transferId: string | null;
  /** ADR-0002 §3: a soft-deleted operation stays in the list (excluded from balance
   *  calculations), cannot be edited (409) and can be restored. */
  isDeleted: boolean;
  /** Moment of soft deletion (ISO date-time); null while the operation is active. */
  deletedAt: string | null;
  createdAt: string;
  updatedAt: string;
}

export type OperationPage = CursorPage<Operation>;

/**
 * An explicit spill part from another account (not account C — its part is amount − Σ coveredAmount).
 * The rate is amount / coveredAmount (М7).
 */
export interface OperationPartRequest {
  accountId: string;
  /** Write off the account, in the account currency, > 0. */
  amount: string;
  /** Cover, in the operation currency, > 0. */
  coveredAmount: string;
}

export interface CreateOperationRequest {
  walletId: string;
  operationTypeId: string;
  /** Decimal-point string, arbitrary precision (ADR-0005) — see shared/money/money.ts. */
  amount: string;
  operationDate: string;
  /** Operation currency; required when the wallet has more than one account. No account in it — one is created (К1). */
  currencyId?: string | null;
  /** Expense only: explicit parts from other accounts (М7); null/omitted — the server splits; [] — no spill. */
  parts?: OperationPartRequest[] | null;
  adjustmentMode?: AdjustmentMode;
}

/** StatedBalanceRequest (openapi.yaml): the balance at the end of the day from the path, in the account currency. */
export interface StatedBalanceRequest {
  /** Decimal-point string; a negative value is allowed. */
  amount: string;
}

/** Result of `PUT /wallets/{walletId}/accounts/{accountId}/stated-balances/{date}`. */
export interface StatedBalanceResult {
  /** The correction amount of that date (may be zero). */
  correction: Operation;
  /** True for 201 (stated for the first time), false for 200 (a previous value was replaced). */
  created: boolean;
}

/** OperationUpdateRequest (openapi.yaml) — walletId allows moving the operation to another
 *  wallet (UC-13): the balances of both the source and target wallet are recalculated on
 *  the backend. Not available for operations that are part of a transfer (409). */
export interface UpdateOperationRequest {
  walletId: string;
  operationTypeId?: string;
  amount?: string;
  operationDate?: string;
  /** New operation currency (the operation moves to that account); omitted — unchanged. */
  currencyId?: string | null;
  /** As in {@link CreateOperationRequest}; omitted after a change of amount/date/wallet/currency — the server re-splits. */
  parts?: OperationPartRequest[] | null;
  adjustmentMode?: AdjustmentMode;
}

/** POST /operations/expense-split — a proposal of spill parts, nothing is stored. */
export interface ExpenseSplitRequest {
  walletId: string;
  currencyId: string;
  /** Expense amount in `currencyId`, > 0. */
  amount: string;
  /** Editing an existing operation: its current effect on the accounts is ignored. */
  operationId?: string | null;
}

export interface ExpenseSplitProposalPart {
  /** null only for the first part when the account of the operation currency does not exist yet (created, К1). */
  accountId: string | null;
  currencyId: string;
  /** Write off, in the account currency, signed. */
  amount: Money;
  /** Cover, in the operation currency. */
  coveredAmount: Money;
  /** Current rate: units of the account currency for 1 unit of the operation currency. */
  rate: string;
  /** Free funds of the account before the operation (balance − fund reserves, К2), in the account currency. */
  free: Money;
}

export interface ExpenseSplitProposal {
  walletId: string;
  amount: Money;
  /** The first part is account C (may go negative), then the accounts in spill order. */
  parts: ExpenseSplitProposalPart[];
  /** Not covered by the accounts — account C goes negative by this much (М6), ≥ 0. */
  uncoveredAmount: Money;
  /** Accounts with free funds whose currency has no rate to the operation currency. */
  accountsWithoutRate: string[];
  ratesAsOfDate: string | null;
}
