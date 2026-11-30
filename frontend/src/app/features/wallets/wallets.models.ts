// Wallets screen view helpers (UI v2, docs/design/v2/03 §3.1). Pure presentation: no business rules,
// no amounts computed here — balances, reserves and free funds come from the server as they are.

import { IconName } from '@shared/ui/icon/icon.component';
import { Wallet } from '../../data-access/wallets/wallets-api.models';

/** Actions of a wallet card's «···» menu and of the wallet detail panel. */
export type WalletMenuAction = 'edit' | 'primary' | 'archive' | 'currency' | 'delete';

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
