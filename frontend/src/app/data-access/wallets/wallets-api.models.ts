// Mirrors docs/api/openapi.yaml (Wallet, Account, AccountCreateRequest, WalletCreateRequest,
// WalletUpdateRequest, WalletPage, Money schemas). Stage 2 (ADR-0012, ADR-0013): a wallet is a set of
// accounts in different currencies; its balance is shown in the display currency.

import { CursorPage } from '../../shared/pagination/cursor-page';
import { Money } from '../../shared/money/money';

export type { Money };

/**
 * Account — the part of a wallet in one currency (ADR-0012 §1, М1): at most one account per currency,
 * an archived one also occupies its currency. Operations, snapshots and stated balances belong to an account.
 * The account of a wallet migrated from stage 1 has the wallet's id (ADR-0013 §2).
 */
export interface Account {
  id: string;
  walletId: string;
  currencyId: string;
  initialBalance: Money;
  currentBalance: Money;
  /** The account's own accounting start (ADR-0012 М12, К4). */
  accountingStartDate: string;
  /** Postings exist (transactions of any kind, deleted ones included): the account can only be archived, not deleted (М16, К8). */
  hasHistory: boolean;
  /** Hidden from the choice for new operations, transfers and reserves; its balance and history still count (К8). */
  isArchived: boolean;
  createdAt: string;
}

export interface Wallet {
  id: string;
  name: string;
  walletTypeId: string;
  purposeDescription: string | null;
  /** Wallet currency = the currency of the primary account (ADR-0032 §1); balances and history are shown in it. */
  displayCurrencyId: string;
  /** The primary account (ADR-0032 §1): exactly one, active, of this wallet; changed via PATCH /wallets/{id}. */
  primaryAccountId: string;
  /** Accounting start of the wallet: the account created with it and auto-created accounts get it (К4). */
  accountingStartDate: string;
  /** Sum of the accounts (archived included) in the display currency at the latest rates. */
  currentBalance: Money;
  /** Earliest date of the applied rates; null when no conversion was needed. */
  balanceRatesAsOfDate: string | null;
  /** Accounts left out of `currentBalance` for a missing rate to the display currency. */
  excludedAccountIds: string[];
  /** All accounts of the wallet, archived included, in creation order. */
  accounts: Account[];
  includeInTotal: boolean;
  isPrimary: boolean;
  isArchived: boolean;
  displayOrder: number;
  color: string | null;
  icon: string | null;
  createdAt: string;
  updatedAt: string;
}

export type WalletPage = CursorPage<Wallet>;

export interface CreateWalletRequest {
  name: string;
  walletTypeId: string;
  /** Code from GET /currencies/available; the server activates the currency if it is not active yet. The wallet gets one account in it. */
  currencyCode: string;
  /** Decimal-point string, arbitrary precision (ADR-0005) — see shared/money/money.ts. */
  initialBalanceAmount: string;
  accountingStartDate: string;
  purposeDescription?: string;
  includeInTotal?: boolean;
  displayOrder?: number;
  color?: string;
  icon?: string;
}

/**
 * PATCH /wallets/{id} (UC-02). includeInTotal is ignored by the backend (stays true) for the primary
 * wallet (Q8) — silently ignored, not a 409. `primaryAccountId` — an active account of this wallet (ADR-0032 §1);
 * omitted or null keeps the current one. `displayCurrencyId` is deprecated (the active account of that currency becomes primary).
 */
export interface UpdateWalletRequest {
  name?: string;
  walletTypeId?: string;
  purposeDescription?: string | null;
  includeInTotal?: boolean;
  displayOrder?: number;
  color?: string | null;
  icon?: string | null;
  primaryAccountId?: string | null;
  /** @deprecated ADR-0032 §1 — use primaryAccountId. */
  displayCurrencyId?: string | null;
}

/** POST /wallets/{id}/accounts (AccountCreateRequest): the currency by code, as at wallet creation (ADR-0004 §7). */
export interface CreateAccountRequest {
  currencyCode: string;
  /** Decimal-point string (ADR-0005). */
  initialBalanceAmount: string;
  /** yyyy-MM-dd; the server defaults to today (К4). */
  accountingStartDate?: string | null;
}
