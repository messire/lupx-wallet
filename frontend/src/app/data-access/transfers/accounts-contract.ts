// W1 local typing of the FE-A ↔ FE-B contract (docs/PROGRESS.md, «Этап 2», section 4, W1: FE-A publishes
// `Wallet.accounts: Account[]`, `Account` in wallets-api.models.ts, `ExchangeRatesApiService.getRate(from, to)`,
// `OperationsApiService.proposeExpenseSplit(request)` and `OperationPartRequest`). FE-A owns
// data-access/{wallets,exchange-rates,operations}; FE-B is built in parallel, so this file mirrors the fixed names
// structurally (by openapi.yaml schemas) and reaches the FE-A members through the fixed names only.
//
// W1.5: replace the interfaces below with imports from FE-A's models and the three helpers with direct calls
// (`wallet.accounts`, `exchangeRatesApi.getRate(...)`, `operationsApi.proposeExpenseSplit(...)`).

import { Observable } from 'rxjs';
import { Money } from '../../shared/money/money';
import { ExchangeRatesApiService } from '../exchange-rates/exchange-rates-api.service';
import { OperationsApiService } from '../operations/operations-api.service';
import { Wallet } from '../wallets/wallets-api.models';

/** openapi.yaml `Account` — a part of a wallet in one currency (ADR-0012 §1, М1). */
export interface Account {
  id: string;
  walletId: string;
  currencyId: string;
  initialBalance: Money;
  currentBalance: Money;
  accountingStartDate: string;
  hasHistory: boolean;
  /** Hidden from the choice for new operations, transfers and reserves; balance and history still count (К8). */
  isArchived: boolean;
  createdAt: string;
}

/** openapi.yaml `ExchangeRatePair` (GET /exchange-rates/rate). */
export interface ExchangeRatePair {
  fromCurrencyId: string;
  toCurrencyId: string;
  /** Units of `to` for 1 unit of `from`, decimal string (ADR-0005). */
  rate: string;
  /** For a cross rate — the earlier of the two dates. */
  ratesAsOfDate: string;
  source: string;
  isCross: boolean;
}

/** openapi.yaml `OperationPartRequest` — an explicit part of an expense taken from another account (М7). */
export interface OperationPartRequest {
  accountId: string;
  /** To take from the account, in the account currency, > 0. */
  amount: string;
  /** Covered by this part, in the operation currency, > 0. */
  coveredAmount: string;
}

/** openapi.yaml `ExpenseSplitRequest` (POST /operations/expense-split). */
export interface ExpenseSplitRequest {
  walletId: string;
  currencyId: string;
  amount: string;
  operationId?: string | null;
}

/** openapi.yaml `ExpenseSplitProposalPart`. */
export interface ExpenseSplitProposalPart {
  /** null only for the first part when the account of the operation currency does not exist yet (К1). */
  accountId: string | null;
  currencyId: string;
  /** To take, in the account currency, signed. */
  amount: Money;
  /** Covered, in the operation currency. */
  coveredAmount: Money;
  /** Current rate: units of the account currency for 1 unit of the operation currency. */
  rate: string;
  /** Free funds of the account before the operation (balance − fund reserves, К2). */
  free: Money;
}

/** openapi.yaml `ExpenseSplitProposal`. */
export interface ExpenseSplitProposal {
  walletId: string;
  amount: Money;
  /** The first one is the account of the operation currency (may go negative), then the accounts in taking order. */
  parts: ExpenseSplitProposalPart[];
  /** Not covered by money of the accounts — the account of the operation currency goes negative by it (М6). */
  uncoveredAmount: Money;
  accountsWithoutRate: string[];
  ratesAsOfDate: string | null;
}

/**
 * The wallet's accounts (`Wallet.accounts`, archived included). A response without accounts (an old backend or a
 * fixture) is read as the migrated single-account wallet: one account with the wallet's id and currency (ADR-0013,
 * account id = wallet id).
 */
export function walletAccounts(wallet: Wallet): Account[] {
  const accounts = (wallet as Wallet & { accounts?: Account[] }).accounts;
  if (accounts) {
    return accounts;
  }
  return [
    {
      id: wallet.id,
      walletId: wallet.id,
      currencyId: wallet.currencyId,
      initialBalance: wallet.initialBalance,
      currentBalance: wallet.currentBalance,
      accountingStartDate: wallet.accountingStartDate,
      hasHistory: false,
      isArchived: false,
      createdAt: wallet.createdAt,
    },
  ];
}

/** `ExchangeRatesApiService.getRate(fromCurrencyId, toCurrencyId)` (FE-A); 404 — no rate for the pair. */
export function getRatePair(api: ExchangeRatesApiService, fromCurrencyId: string, toCurrencyId: string): Observable<ExchangeRatePair> {
  return (api as unknown as { getRate(from: string, to: string): Observable<ExchangeRatePair> }).getRate(fromCurrencyId, toCurrencyId);
}

/** `OperationsApiService.proposeExpenseSplit(request)` (FE-A): the split of an expense over the wallet's accounts, nothing is written. */
export function proposeExpenseSplit(api: OperationsApiService, request: ExpenseSplitRequest): Observable<ExpenseSplitProposal> {
  return (api as unknown as { proposeExpenseSplit(request: ExpenseSplitRequest): Observable<ExpenseSplitProposal> }).proposeExpenseSplit(
    request,
  );
}
