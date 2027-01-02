// Wallets screen view helpers (UI v2, docs/design/v2/03 §3.1). Pure presentation: no business rules,
// no amounts computed here — balances, reserves and free funds come from the server as they are (the one display
// figure derived on the client is the share of a wallet in the summary, walletShare, #163).

import { IconName } from '@shared/ui/icon/icon.component';
import { addDays, todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { Account, Wallet } from '../../data-access/wallets/wallets-api.models';
import { FundAllocation } from '../../data-access/funds/funds-api.models';
import { FreeFunds, WalletFreeFunds } from '../../data-access/reporting/reporting-api.models';
import { Money, compareAmounts, isPositiveAmount, subtractAmounts } from '@shared/money/money';

/**
 * Actions of a wallet card's «···» menu and of the wallet detail panel. The currency of a wallet is no longer
 * changed (ADR-0012 §1): another currency is a new account («Добавить счёт»), the display currency is in «Изменить».
 */
export type WalletMenuAction = 'edit' | 'primary' | 'archive' | 'add-account' | 'delete';

/** Lifecycle of one account (ADR-0012 М16, К8): without operations it is deleted, with operations archived. */
export type AccountAction = 'archive' | 'delete';

/** An account action requested from the wallet detail; the page owns the confirmation and the API call. */
export interface WalletAccountActionEvent {
  action: AccountAction;
  wallet: Wallet;
  account: Account;
}

/** Accounts offered for new operations, transfers and reserves: archived ones are hidden from the choice (К8). */
export function activeAccounts(wallet: Wallet): Account[] {
  return wallet.accounts.filter((account) => !account.isArchived);
}

/**
 * What the detail offers for an account: «Удалить» without history, «Архивировать» with it; nothing for an archived
 * account (no manual un-archiving: a new operation or transfer in its currency returns it from the archive, К10 «Б»,
 * ADR-0012 М18) or for the last active account of the wallet (`account-is-last`).
 * The server checks the same rules (409); the client only avoids offering an action that is bound to fail.
 */
export function accountActionFor(wallet: Wallet, account: Account): AccountAction | null {
  if (wallet.isArchived || wallet.accounts.length <= 1) {
    return null;
  }
  if (account.isArchived) {
    return account.hasHistory ? null : 'delete';
  }
  if (activeAccounts(wallet).length <= 1) {
    return null;
  }
  return account.hasHistory ? 'archive' : 'delete';
}

/**
 * Transfer-form options built from `Wallet.accounts` (the FE-A ↔ FE-B contract of stage 2, docs/PROGRESS.md
 * «Входы transfer-form»): every account of the wallet, archived ones with `isArchived = true` (the form does
 * not offer them).
 */
export interface WalletTransferAccountOption {
  id: string;
  currencyId: string;
  currencyCode: string;
  accountingStartDate: string;
  isArchived: boolean;
}

export interface WalletTransferOption {
  id: string;
  name: string;
  /** The wallet's display currency: the target of «Конвертация» (К13, ADR-0012 М21). */
  displayCurrencyId: string;
  displayCurrencyCode: string;
  accounts: WalletTransferAccountOption[];
}

export function toTransferWalletOptions(
  wallets: readonly Wallet[],
  currencyCode: (currencyId: string) => string | undefined,
): WalletTransferOption[] {
  return wallets.map((wallet) => ({
    id: wallet.id,
    name: wallet.name,
    displayCurrencyId: wallet.displayCurrencyId,
    displayCurrencyCode: currencyCode(wallet.displayCurrencyId) ?? '',
    accounts: wallet.accounts.map((account) => ({
      id: account.id,
      currencyId: account.currencyId,
      currencyCode: currencyCode(account.currencyId) ?? '',
      accountingStartDate: account.accountingStartDate,
      isArchived: account.isArchived,
    })),
  }));
}

/** Tabs of the wallet list: active wallets (default) and archived ones. */
export type WalletListTab = 'active' | 'archived';

/**
 * Allowlist of wallet icons by stable string id (03 §3.1 «Форма»: «иконка — выбор из allowlist по
 * стабильным строковым ID, fallback для старых значений»). The id is what the API stores in `icon`.
 */
export const WALLET_ICON_OPTIONS: readonly { id: string; label: string; icon: IconName }[] = [
  { id: 'wallet', label: 'Кошелёк', icon: 'wallet' },
  { id: 'card', label: 'Карта', icon: 'card' },
  { id: 'cash', label: 'Наличные', icon: 'cash' },
  { id: 'fund', label: 'Копилка', icon: 'fund' },
  { id: 'chart', label: 'Инвестиции', icon: 'chart' },
  { id: 'debt', label: 'Счёт', icon: 'debt' },
];

/** Icon of a wallet card: the stored id when it is in the allowlist, otherwise the generic wallet icon. */
export function walletIcon(icon: string | null): IconName {
  return WALLET_ICON_OPTIONS.find((option) => option.id === icon)?.icon ?? 'wallet';
}

/** True for a stored icon value that is not in the allowlist (an older free-text value) — kept as is. */
export function isLegacyIcon(icon: string | null | undefined): icon is string {
  return !!icon && !WALLET_ICON_OPTIONS.some((option) => option.id === icon);
}

const HEX_COLOR = /^#[0-9a-fA-F]{6}$/;

/**
 * The wallet's own colour (user data, `#RRGGBB`) for the card accent; anything else is not applied
 * (`null`), so a free-text value from an older version never reaches a style binding.
 */
export function walletAccentColor(color: string | null | undefined): string | null {
  return color && HEX_COLOR.test(color.trim()) ? color.trim() : null;
}

/** List order of 03 §3.1: the primary wallet first, then the server order (`displayOrder`), stable. */
export function orderWallets(wallets: readonly Wallet[]): Wallet[] {
  return [...wallets.filter((wallet) => wallet.isPrimary), ...wallets.filter((wallet) => !wallet.isPrimary)];
}

/** yyyy-MM-dd of the business date «today» (ADR-0020 §1) and of `days` before it — query bounds only. */
export function isoDate(daysBack = 0): string {
  return addDays(todayIsoDate(), -daysBack);
}

// ---- Context menu of a wallet (issue #65 §2): the one builder lives in shared (the Dashboard uses it too) ----

export type { WalletContextAction } from '@shared/wallets/wallet-context-menu';
export {
  ARCHIVED_WALLET_REASON,
  PRIMARY_WALLET_ARCHIVE_REASON,
  WALLET_CONTEXT_ACTION_PARAM,
  isWalletContextAction,
  walletContextMenuEntries,
  walletContextRoute,
} from '@shared/wallets/wallet-context-menu';

/** A reserve position of a fund in one wallet (ADR-0032 §2): the fund's name and the server's allocation. */
export interface WalletReservePosition {
  readonly fundId: string;
  readonly fundName: string;
  /** The fund currency: the equivalent of the position and its missing pair are in it (the same as the fund card). */
  readonly fundCurrencyId: string;
  readonly allocation: FundAllocation;
}

/** The reserve positions of one wallet for its detail (#163), with the state of the funds request. */
export interface WalletReservePositions {
  readonly status: 'loading' | 'success' | 'error';
  /** More funds than one page: the positions may be incomplete. */
  readonly partial: boolean;
  readonly positions: readonly WalletReservePosition[];
}

/** «Доля общего баланса» and «Остальные кошельки» of the wallet detail (#163, the «Стало» prototype). */
export interface WalletShare {
  /** «18.2%», rounded down to one decimal. */
  readonly percentText: string;
  /** The same share for the width of a bar, 0…100. */
  readonly percent: number;
  /** The actual balance of the other wallets of the summary, in its currency. */
  readonly restText: string;
}

/**
 * The share of a wallet in the summary's actual balance (#163), or null when it would not be a correct figure: only for
 * a wallet included in the total, when the summary is complete (no wallet or account left out for a missing rate), the
 * wallet is whole (no account left out) and in the summary currency (so no currencies are added), the denominator is
 * positive and the wallet's balance is between 0 and the total. Display only: both amounts are the server's; the
 * division is exact on decimal strings (never through `number`).
 */
export function walletShare(summary: FreeFunds, wallet: WalletFreeFunds, format: (value: Money) => string): WalletShare | null {
  const total = summary.actualAmount;
  const balance = wallet.balance;
  if (
    !wallet.includeInTotal ||
    summary.excludedWallets.length > 0 ||
    summary.excludedAccounts.length > 0 ||
    wallet.excludedAccountIds.length > 0 ||
    balance.currencyId !== total.currencyId ||
    wallet.displayCurrencyId !== total.currencyId ||
    !isPositiveAmount(total.amount) ||
    compareAmounts(balance.amount, '0') < 0 ||
    compareAmounts(balance.amount, total.amount) > 0
  ) {
    return null;
  }
  const permille = permilleOf(balance.amount, total.amount);
  const whole = permille / 10n;
  const tenth = permille % 10n;
  return {
    percentText: `${whole}.${tenth}%`,
    percent: Number(permille) / 10,
    restText: format({ ...total, amount: subtractAmounts(total.amount, balance.amount) }),
  };
}

/** floor(part / whole × 1000) on scaled BigInts; both are valid non-negative amounts, `whole` > 0. */
function permilleOf(part: string, whole: string): bigint {
  const [partUnits, partScale] = scaled(part);
  const [wholeUnits, wholeScale] = scaled(whole);
  const scale = Math.max(partScale, wholeScale);
  const left = partUnits * 10n ** BigInt(scale - partScale);
  const right = wholeUnits * 10n ** BigInt(scale - wholeScale);
  return (left * 1000n) / right;
}

function scaled(amount: string): [bigint, number] {
  const [integerPart, fractionPart = ''] = amount.trim().replace(/^-/, '').split('.');
  return [BigInt(`${integerPart}${fractionPart}` || '0'), fractionPart.length];
}
