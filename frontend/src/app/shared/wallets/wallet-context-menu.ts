import { ContextMenuEntry } from '../ui/context-menu/context-menu.models';

/**
 * The wallet context menu (issue #65 §2) — one builder for every place that shows a wallet: the cards of «Кошельки»,
 * the wallet detail header and the rows of the Dashboard block «Кошельки». The owners only open it (right click, touch
 * long press, ContextMenu key / Shift+F10) and handle the chosen action with the existing forms and commands.
 */

/** Items of the wallet context menu, strictly in this order (separator before «Архивировать»). */
export type WalletContextAction = 'add-expense' | 'add-income' | 'adjust-balance' | 'add-account' | 'history' | 'archive';

const ACTIONS: readonly WalletContextAction[] = ['add-expense', 'add-income', 'adjust-balance', 'add-account', 'history', 'archive'];

export function isWalletContextAction(value: string | null | undefined): value is WalletContextAction {
  return !!value && (ACTIONS as readonly string[]).includes(value);
}

/**
 * Query parameter of «Кошельки» that runs a wallet command there (`?walletAction=<add-account|archive>&walletId=`):
 * the menu outside the wallets page leads to the page's own «Добавить счёт» form and archive confirmation.
 */
export const WALLET_CONTEXT_ACTION_PARAM = 'walletAction';

/**
 * Where an item of the wallet context menu leads: the existing operation forms and the operations filter;
 * «Добавить счёт» and «Архивировать» — the commands of the wallets page (handled in place when the menu is there).
 */
export function walletContextRoute(action: WalletContextAction, walletId: string): { path: string; queryParams: Record<string, string> } {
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
    case 'add-account':
    case 'archive':
      return { path: '/wallets', queryParams: { [WALLET_CONTEXT_ACTION_PARAM]: action, walletId } };
  }
}

export const ARCHIVED_WALLET_REASON = 'Кошелёк в архиве';
export const PRIMARY_WALLET_ARCHIVE_REASON = 'Основной кошелёк нельзя архивировать — сначала назначьте другой основным';

/**
 * Entries of the wallet context menu (right click, long press, ContextMenu key / Shift+F10). Unavailable actions stay
 * in place, disabled with the reason: an archived wallet takes no new operations, corrections or accounts and is not
 * archived again; the primary wallet can not be archived (the domain rule of Wallet.Archive).
 */
export function walletContextMenuEntries(wallet: { readonly isArchived: boolean; readonly isPrimary: boolean }): readonly ContextMenuEntry[] {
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
