import { IconName } from '@shared/ui/icon/icon.component';

/**
 * Slot `wallets.list` — the wallet rows of «Кошельки» (docs/design/v2/03 §3.1, ADR-0012, ADR-0015 §4; issue #163: a
 * compact list — icon, name, marks, the balance in the wallet currency, «···»; free/reserve and accounts are in the
 * detail panel beside it). The selected row (`selected`) is marked with `aria-current` and its theme's accent.
 * Owner: pages/wallets-page/WalletsComponent (tabs, loading/error/empty states, the «···» popover, the detail panel /
 * narrow overlay and the selection, forms, drag-to-transfer state and the transfer dialog). Default renderer:
 * components/wallets-list/WalletsListComponent.
 *
 * Amounts are formatted server values (ADR-0005), each in its own currency. The wallet colour is user data: show it
 * only as a swatch/line with a contrasting ring, never as text colour (ADR-0015 §6).
 *
 * DOM contract the owner relies on (keep it in a theme renderer, or the feature degrades):
 * - the wallet name is a link `a[href]` to `?wallet=<id>` (the selection; the owner focuses it after ArrowUp/ArrowDown
 *   and when the narrow overlay closes);
 * - each card element carries the shared `WalletCardGestureDirective` (`[lwWalletCard]="wallet.id"
 *   (lwWalletCardIntent)="action.emit($event)"`, wallet-card-gesture.directive.ts): it sets `data-wallet-id` and the
 *   marker `data-wallet-card` (the owner's drop target lookup by `elementFromPoint` — never a renderer's own class,
 *   issue #128) and forwards the card's pointer/touch/context-menu events as the intents below — one implementation for
 *   every theme, a renderer does not bind these events itself;
 * - the «···» button carries `data-wallet-menu-trigger="<id>"` and sits inside an element with class
 *   `wallet-card__menu` (the page positions its popover from the trigger and returns focus to it);
 * - the wallet context menu (issue #65 §2) is required in every theme: forward the card's `contextmenu` as
 *   `context-menu` (right click, the browser's long press, ContextMenu key / Shift+F10 on the focused card) and its
 *   pointer events as `pointer` (the touch long press, ~500 ms, is detected by the owner; a move cancels it, so the
 *   page still scrolls); the owner builds the menu, the renderer never does;
 * - drag-to-transfer (UC-16) uses the same `pointer`/`touch-move` intents (mouse: a move; touch: a move after the long
 *   press); the renderer only shows `drag` state of the view model (source, drop target, blocked).
 */

export interface WalletAccountViewModel {
  readonly id: string;
  readonly currencyCode: string;
  readonly archived: boolean;
  readonly balanceText: string;
  readonly negative: boolean;
}

export interface WalletCardViewModel {
  readonly id: string;
  readonly name: string;
  /** Wallet type name ('' when none). */
  readonly typeName: string;
  readonly displayCurrencyCode: string;
  readonly icon: IconName;
  /** Validated `#RRGGBB` of the wallet, or null. */
  readonly color: string | null;
  readonly isPrimary: boolean;
  readonly isArchived: boolean;
  readonly includeInTotal: boolean;
  /** The edit or «Добавить счёт» form of this wallet is open. */
  readonly editing: boolean;
  /** Highlighted: being edited or open in the detail drawer. */
  readonly selected: boolean;
  /** Query params that open the wallet detail on the current page (`?wallet=<id>`, merged). */
  readonly detailQueryParams: Readonly<Record<string, string>>;
  readonly balanceText: string;
  readonly balanceNegative: boolean;
  /** Accounts, shown when the wallet holds more than one currency (archived ones included, marked). */
  readonly accounts: readonly WalletAccountViewModel[];
  /** Currency codes of accounts left out of the balance for a missing rate. */
  readonly excludedAccountCodes: readonly string[];
  /** Free/reserved of this wallet (free-funds report), or null when unknown. */
  readonly funds: { readonly freeText: string; readonly freeNegative: boolean; readonly reservedText: string; readonly deficitText: string | null } | null;
  readonly menuOpen: boolean;
  /** Drag-to-transfer state. */
  readonly drag: { readonly draggable: boolean; readonly source: boolean; readonly dropTarget: boolean; readonly dropBlocked: boolean };
}

export interface WalletsListViewModel {
  readonly wallets: readonly WalletCardViewModel[];
  /** A card is being dragged. */
  readonly dragging: boolean;
}

export type WalletPointerPhase = 'down' | 'move' | 'up' | 'cancel';

/**
 * `menu` — toggle the «···» actions of a wallet; `context-menu` — the card's `contextmenu` event (opens the wallet
 * context menu); `pointer`/`touch-move` — the card gestures of the touch long press and of drag-to-transfer (raw DOM
 * events; the owner decides what they mean).
 */
export type WalletsListIntent =
  | { readonly type: 'menu'; readonly walletId: string }
  | { readonly type: 'pointer'; readonly phase: WalletPointerPhase; readonly walletId: string; readonly event: PointerEvent }
  | { readonly type: 'touch-move'; readonly event: TouchEvent }
  | { readonly type: 'context-menu'; readonly walletId: string; readonly event: MouseEvent };
