// Wallets screen view helpers (UI v2, docs/design/v2/03 §3.1). Pure presentation: no business rules,
// no amounts computed here — balances, reserves and free funds come from the server as they are.

import { IconName } from '@shared/ui/icon/icon.component';
import { Account, Wallet } from '../../data-access/wallets/wallets-api.models';
import { ContextMenuEntry } from '@shared/ui/context-menu/context-menu.models';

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

/** yyyy-MM-dd of today (UTC, as elsewhere in the app) and of `days` before it — query bounds only. */
export function isoDate(daysBack = 0): string {
  const date = new Date();
  date.setUTCDate(date.getUTCDate() - daysBack);
  return date.toISOString().slice(0, 10);
}

// ---- Context menu of a wallet card (issue #65 §2) ----

/** Items of the wallet context menu, strictly in this order (separator before «Архивировать»). */
export type WalletContextAction = 'add-expense' | 'add-income' | 'adjust-balance' | 'add-account' | 'history' | 'archive';

/** Where a navigating item of the wallet context menu leads: the existing forms and the operations filter. */
export function walletContextRoute(action: WalletContextAction, walletId: string): { path: string; queryParams: Record<string, string> } | null {
  switch (action) {
    case 'add-expense':
      return { path: '/operations', queryParams: { create: 'operation', kind: 'Expense', walletId } };
    case 'add-income':
      return { path: '/operations', queryParams: { create: 'operation', kind: 'Income', walletId } };
    case 'adjust-balance':
      // The existing balance correction («Указать баланс», ADR-0003 §6) — never a direct write of the balance.
      return { path: '/operations', queryParams: { create: 'stated-balance', walletId } };
    case 'history':
      return { path: '/operations', queryParams: { walletId } };
    default:
      return null;
  }
}

export const ARCHIVED_WALLET_REASON = 'Кошелёк в архиве';
export const PRIMARY_WALLET_ARCHIVE_REASON = 'Основной кошелёк нельзя архивировать — сначала назначьте другой основным';

/**
 * Entries of the wallet context menu (right click, long press, ContextMenu key / Shift+F10). Unavailable actions stay
 * in place, disabled with the reason: an archived wallet takes no new operations, corrections or accounts and is not
 * archived again; the primary wallet can not be archived (the domain rule of Wallet.Archive).
 */
export function walletContextMenuEntries(wallet: Pick<Wallet, 'isArchived' | 'isPrimary'>): readonly ContextMenuEntry[] {
  const archived = wallet.isArchived ? ARCHIVED_WALLET_REASON : null;
  const item = (id: WalletContextAction, label: string, reason: string | null) => ({ id, label, disabled: reason !== null, disabledReason: reason });
  return [
    item('add-expense', 'Добавить трату', archived),
    item('add-income', 'Добавить доход', archived),
    item('adjust-balance', 'Изменить остаток', archived),
    item('add-account', 'Добавить счёт', archived),
    item('history', 'История', null),
    { separator: true },
    { ...item('archive', 'Архивировать', wallet.isArchived ? 'Кошелёк уже в архиве' : wallet.isPrimary ? PRIMARY_WALLET_ARCHIVE_REASON : null), danger: true },
  ];
}
