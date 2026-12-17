// Mirrors docs/api/openapi.yaml (Transfer, TransferFee, TransferFeeRequest, TransferCreateRequest, TransferPage schemas).

import { CursorPage } from '../../shared/pagination/cursor-page';
import { Money } from '../../shared/money/money';

/**
 * A transfer between two different accounts (ADR-0012 §3), of one wallet or of two: `amount` is taken from the source
 * account in its currency (G, the full debit), `targetAmount` is put on the target account in its currency (T). An
 * optional fee (issue #120, owner's decision of 2026-12-16) is charged on top of the transfer amount in the source
 * currency: `transferAmount` (N, the request's `amount`) is converted or credited, `amount` = N + fee is debited. The wallet ids stay for filters and links. It is the same transaction of kind Transfer as in
 * /operations (the id matches, ADR-0014 §3), without separate operation legs.
 */
export interface Transfer {
  id: string;
  sourceWalletId: string;
  targetWalletId: string;
  sourceAccountId: string;
  targetAccountId: string;
  /** Taken from the source account, in its currency (the debit G, the fee included). */
  amount: Money;
  /** Put on the target account, in its currency; equals `transferAmount` for one currency. */
  targetAmount: Money;
  /** Effective rate targetAmount / amount, the fee included (below 1 for one currency with a fee), decimal string (ADR-0005). */
  rate: string;
  /** Fee in the source currency, charged on top of `transferAmount` (issue #120); `null` — none. */
  fee: TransferFee | null;
  /** The transfer amount N as entered (the request's `amount`): amount − fee; equals `amount` without a fee. */
  transferAmount: Money;
  /** Conversion rate targetAmount / transferAmount, from the stored amounts; equals `rate` without a fee. */
  conversionRate: string;
  /** The target amount was set by the user (М2); false for transfers created before issue #46. */
  isManualRate: boolean;
  transferDate: string;
  createdAt: string;
  /** Soft-delete flag (ADR-0002): a deleted transfer stays in the list and can be restored. */
  isDeleted: boolean;
  /** Soft-delete timestamp (ISO 8601), `null` while the transfer is not deleted. */
  deletedAt: string | null;
}

export type TransferPage = CursorPage<Transfer>;

/** How a fee is given: a fixed amount in the source currency, or a percent of the transfer amount. */
export type TransferFeeMode = 'Fixed' | 'Percent';

/** The fee of a saved transfer (issue #120): the entered value and the fee itself, exact (never rounded). */
export interface TransferFee {
  mode: TransferFeeMode;
  value: string;
  amount: Money;
}

/** The fee of a new transfer as entered; the server computes the fee itself. A zero value — no fee. */
export interface TransferFeeRequest {
  mode: TransferFeeMode;
  value: string;
}

/**
 * TransferCreateRequest (openapi.yaml). The source is `sourceAccountId`. The target is `targetAccountId`, or
 * `targetWalletId` + `targetCurrencyId` — an account of that currency is created in the target wallet when it has none
 * (К7). `targetAmount` — the amount put on the target account (М2): `null`/absent means `amount` at the current rate;
 * for one currency it must equal `amount`. `fee` — optional (issue #120), absent means none; charged on top of `amount`.
 */
export interface CreateTransferRequest {
  sourceAccountId: string;
  targetAccountId?: string | null;
  targetWalletId?: string | null;
  targetCurrencyId?: string | null;
  /** The transfer amount N in the source currency, > 0; the source is debited N + fee. */
  amount: string;
  targetAmount?: string | null;
  transferDate: string;
  fee?: TransferFeeRequest | null;
}
