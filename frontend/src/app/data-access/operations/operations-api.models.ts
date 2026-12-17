// Mirrors docs/api/openapi.yaml (OperationKind, OperationTypeBehavior, PostingRole, Posting, OperationTransferInfo,
// Operation, OperationPartRequest, OperationCreateRequest, OperationUpdateRequest, StatedBalanceRequest,
// ExpenseSplitRequest, ExpenseSplitProposalPart, ExpenseSplitProposal, OperationPage schemas). ADR-0014: an operation is
// one financial transaction with postings on accounts.

import { CursorPage } from '../../shared/pagination/cursor-page';
import { Money } from '../../shared/money/money';
import { TransferFee } from '../transfers/transfers-api.models';

/** The only adjustment mode: a signed change of the balance (ADR-0003 §6). */
export type AdjustmentMode = 'Delta';

/**
 * The kind of a financial transaction (ADR-0014 §2). Only `Expense` is an expense: a transfer and the corrections
 * are not.
 */
export type OperationKind = 'Income' | 'Expense' | 'Transfer' | 'DeltaAdjustment' | 'StatedBalanceCorrection';

/** The behavior of an operation type — the kind of transaction it creates (ADR-0014 §2). */
export type OperationTypeBehavior = 'Income' | 'Expense' | 'DeltaAdjustment';

/**
 * The role of a posting (ADR-0014 §1): `Main` — account C of an income, expense, adjustment or correction amount;
 * `Spill` — an expense written off another account of the wallet (ADR-0012 §2); `TransferSource`/`TransferTarget` —
 * the debit and the credit of a transfer.
 */
export type PostingRole = 'Main' | 'Spill' | 'TransferSource' | 'TransferTarget';

/** A change of one account's balance within a transaction (ADR-0014 §1). */
export interface Posting {
  role: PostingRole;
  walletId: string;
  accountId: string;
  /** Change of the account balance, in the account currency, signed (negative for an expense and a transfer debit). */
  amount: Money;
  /** `Spill` only — covered by this posting, in the operation currency (unsigned); null for the other roles. */
  coveredAmount: Money | null;
  /** `Spill` — |amount| / coveredAmount; `TransferTarget` — the transfer rate; null for `Main`/`TransferSource`. */
  rate: string | null;
  /** The rate was set by the user (М2, М7); false for `Main`/`TransferSource`. */
  isManualRate: boolean;
}

/** The target side of a transfer (posting `TransferTarget`, ADR-0014 §3). */
export interface OperationTransferInfo {
  targetWalletId: string;
  targetAccountId: string;
  /** Put on the target account, in its currency; equals `transferAmount` for one currency. */
  targetAmount: Money;
  /** targetAmount / amount of the operation (the debit, the fee included) — the effective rate; 1 for one currency without a fee. */
  rate: string;
  /** The target amount was set by the user (М2); false for transfers created before issue #46. */
  isManualRate: boolean;
  /** Transfer fee in the source currency, charged on top of `transferAmount` (issue #120); `null` — none. */
  fee: TransferFee | null;
  /** The transfer amount as entered: operation amount − fee (the operation amount is the debit); equals it without a fee. */
  transferAmount: Money;
  /** targetAmount / transferAmount — the conversion rate; equals `rate` without a fee. */
  conversionRate: string;
}

export interface Operation {
  id: string;
  kind: OperationKind;
  /** The wallet of the primary posting (`Main`; for a transfer — `TransferSource`, the source wallet). */
  walletId: string;
  /** The account of the primary posting: account C (ADR-0012 §2); for a transfer — the source account. */
  accountId: string;
  /** All postings in order, never empty: the primary one first, then `Spill` postings or `TransferTarget`. */
  postings: Posting[];
  /** Null for a transfer and a correction amount; set for an income, expense and delta adjustment. */
  operationTypeId: string | null;
  /**
   * The amount of the user's action: unsigned for an income/expense; signed delta for an adjustment; the debited amount
   * in the source currency for a transfer; the signed amount calculated by the system for a correction amount.
   */
  amount: Money;
  operationDate: string;
  /** `Delta` for kind = DeltaAdjustment, null otherwise. */
  adjustmentMode: AdjustmentMode | null;
  /** The balance at the end of `operationDate` stated by the user; set only for kind = StatedBalanceCorrection. */
  statedBalance: Money | null;
  /** The target of a transfer; set only for kind = Transfer. */
  transfer: OperationTransferInfo | null;
  /**
   * Issue #130: what exactly was bought/received (an income or an expense only), trimmed, ≤ 255 characters; null when
   * none and for any other kind. Optional for responses of an older server.
   */
  description?: string | null;
  /** ADR-0002 §3: a soft-deleted transaction stays in the list (excluded from balance
   *  calculations), cannot be edited (409) and can be restored. */
  isDeleted: boolean;
  /** Moment of soft deletion (ISO date-time); null while the transaction is active. */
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
  /** Operation currency (active), required (ADR-0014 §7). No account in it — one is created (К1). */
  currencyId: string;
  /** Expense only: explicit parts from other accounts (М7); null/omitted — the server splits; [] — no spill. */
  parts?: OperationPartRequest[] | null;
  adjustmentMode?: AdjustmentMode;
  /** Issue #130: income/expense only; omitted, null or blank — none. */
  description?: string | null;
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
 *  the backend. Only an income, expense or delta adjustment is edited: a transfer and a correction amount — 409. */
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
  /** Issue #130: omitted — unchanged; null or "" — cleared; text — replaced. */
  description?: string | null;
}

/** GET /operations/description-suggestions (issue #130). */
export interface DescriptionSuggestions {
  data: string[];
}

/** POST /operations/expense-split — a proposal of spill parts, nothing is stored. */
export interface ExpenseSplitRequest {
  walletId: string;
  currencyId: string;
  /** Expense amount in `currencyId`, > 0. */
  amount: string;
  /** Editing an existing operation: its current effect on the accounts is ignored. */
  operationId?: string | null;
  /** The expense date (`yyyy-MM-dd`): accounts whose accounting starts after it are not proposed. */
  operationDate?: string | null;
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
