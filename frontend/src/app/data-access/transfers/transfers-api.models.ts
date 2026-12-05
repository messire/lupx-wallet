// Mirrors docs/api/openapi.yaml (Transfer, TransferCreateRequest, TransferPage schemas).

import { CursorPage } from '../../shared/pagination/cursor-page';
import { Money } from '../../shared/money/money';

/**
 * A transfer between two different accounts (ADR-0012 §3), of one wallet or of two: `amount` is taken from the source
 * account in its currency, `targetAmount` is put on the target account in its currency, `rate` = targetAmount / amount
 * (1 for one currency). The wallet ids stay for filters and links. It is the same transaction of kind Transfer as in
 * /operations (the id matches, ADR-0014 §3), without separate operation legs.
 */
export interface Transfer {
  id: string;
  sourceWalletId: string;
  targetWalletId: string;
  sourceAccountId: string;
  targetAccountId: string;
  /** Taken from the source account, in its currency. */
  amount: Money;
  /** Put on the target account, in its currency; equals `amount` for one currency. */
  targetAmount: Money;
  /** targetAmount / amount, decimal string (ADR-0005). */
  rate: string;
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

/**
 * TransferCreateRequest (openapi.yaml). The source is `sourceAccountId`. The target is `targetAccountId`, or
 * `targetWalletId` + `targetCurrencyId` — an account of that currency is created in the target wallet when it has none
 * (К7). `targetAmount` — the amount put on the target account (М2): `null`/absent means the current rate; for one
 * currency it must equal `amount`.
 */
export interface CreateTransferRequest {
  sourceAccountId: string;
  targetAccountId?: string | null;
  targetWalletId?: string | null;
  targetCurrencyId?: string | null;
  /** Taken from the source, in its currency, > 0. */
  amount: string;
  targetAmount?: string | null;
  transferDate: string;
}
