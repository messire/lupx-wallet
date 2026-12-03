// Mirrors docs/api/openapi.yaml (BalanceSnapshot, BalanceSnapshotPage, WalletDisplayBalancePoint,
// WalletDisplayBalancePointPage schemas).

import { CursorPage } from '../../shared/pagination/cursor-page';
import { Money } from '../../shared/money/money';

export interface BalanceSnapshot {
  walletId: string;
  /** The snapshot's account; null — the wallet balance in its display currency (GET …/balance without accountId). */
  accountId: string | null;
  date: string;
  balance: Money;
  /** Wallet balance only: the earliest date of the applied rates; null when no conversion was needed. */
  ratesAsOfDate?: string | null;
  /** Wallet balance only: accounts without a rate, not included in `balance`. */
  excludedAccountIds?: string[];
}

export type BalanceSnapshotPage = CursorPage<BalanceSnapshot>;

/** One point of the wallet chart in the display currency (ADR-0012 М13, К5): each account at the rate of that date. */
export interface WalletDisplayBalancePoint {
  date: string;
  balance: Money;
  /** Earliest date of the applied historical rates (≤ date); null when no conversion was needed. */
  ratesAsOfDate: string | null;
  /** Accounts without a rate for that date — not included in `balance`. */
  excludedAccountIds: string[];
}

export interface WalletDisplayBalancePointPage extends CursorPage<WalletDisplayBalancePoint> {
  walletId: string;
  displayCurrencyId: string;
}
