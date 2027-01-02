import { IconName } from '@shared/ui/icon/icon.component';
import { ContextMenuPointerPhase } from '@shared/ui/context-menu/context-menu-gestures';

/**
 * Slot `wallets.detail` — the content of the wallet detail panel (#163; the drawer over the list on a narrow screen;
 * `/wallets?wallet=<id>`, docs/design/v2/03 §3.1
 * «Деталь», ADR-0012, ADR-0015 §4). Owner: components/wallet-detail/WalletDetailComponent (reads the wallet, its
 * display-balance history and the last operations, keeps the request state, emits lifecycle commands to the page,
 * which owns the dialogs). Default renderer: components/wallet-detail-view/WalletDetailViewComponent.
 *
 * Every amount is the server's value formatted for display with its own currency (ADR-0005): the wallet in its display
 * currency, an account or an operation in theirs. The wallet colour is user data: a swatch/line only (ADR-0015 §6).
 *
 * DOM contract (unit and e2e tests rely on it): each account row carries `data-account-id` and class `account`
 * (inside `.account-list`) with `.account__code`, `.account__amount` and `.account__action`; the settings block
 * is `.detail__section--settings` with its buttons in `.detail__settings`; the CTA links are in `.detail__cta`;
 * the history rows are in `.history-table tbody`.
 */

/** A route with query parameters, for `[routerLink]` + `[queryParams]`. */
export interface WalletDetailLink {
  readonly path: string;
  readonly query: Readonly<Record<string, string>> | null;
}

/** State of one block of the detail (the wallet, its operations, its history). */
export type WalletDetailBlockStatus = 'loading' | 'success' | 'error';

/** Lifecycle commands of the wallet (the page confirms and calls the API). */
export type WalletDetailCommand = 'edit' | 'primary' | 'archive' | 'add-account' | 'delete';

export interface WalletDetailAccountViewModel {
  readonly id: string;
  readonly currencyCode: string;
  readonly archived: boolean;
  /** The primary account of the wallet (ADR-0032 §1; changed in «Изменить», #161). */
  readonly primary: boolean;
  /** Left out of the wallet balance for a missing rate. */
  readonly excluded: boolean;
  readonly accountingStartText: string;
  readonly balanceText: string;
  readonly negative: boolean;
  /** «Архивировать»/«Удалить» this account, or null when neither is allowed (one active account, history…). */
  readonly action: 'archive' | 'delete' | null;
  /** «Указать баланс» of this account. */
  readonly statedBalance: WalletDetailLink;
}

export interface WalletDetailOperationViewModel {
  /** Unique within the list (a transfer shown per side has two rows). */
  readonly key: string;
  readonly title: string;
  /** Issue #130: the description of an income/expense, a line under the title; null — no line. */
  readonly description: string | null;
  /** Date and notes («списано со счетов: …», «система», «удалена»). */
  readonly meta: string;
  /** Signed amount text («+100 EUR», «−5 USD»). */
  readonly amountText: string;
  readonly tone: 'positive' | 'negative' | 'neutral';
  readonly deleted: boolean;
}

export interface WalletDetailHistoryPointViewModel {
  /** ISO date of the end-of-day snapshot. */
  readonly date: string;
  /** Server balance in the display currency as a decimal string (plot coordinate only, e.g. a sparkline). */
  readonly amount: string;
  readonly balanceText: string;
  readonly negative: boolean;
  /** Currency codes of accounts left out of this point for a missing rate, or null. */
  readonly excludedText: string | null;
}

export interface WalletDetailFundsViewModel {
  /** State of the page's free-funds report. */
  readonly status: 'loading' | 'success' | 'no-primary' | 'error';
  /** Reserved/free of this wallet, or null when the report has none for it (yet). */
  readonly values: { readonly reservedText: string; readonly freeText: string; readonly freeNegative: boolean } | null;
  /** Reserve coverage deficit of this wallet, or null when there is none. */
  readonly deficitText: string | null;
  /** #160: reserve pairs without a rate of this wallet («EUR → USD: 300.00 EUR»): the reserve is a lower bound. */
  readonly missingRates: readonly string[];
}

/**
 * One reserve position of a fund in this wallet (ADR-0032 §2, #161, #163). A whole-wallet position stays «Весь кошелёк»
 * whatever accounts cover it now (the coverage never makes it addressed). Amounts are the server's, each in its own
 * currency; parts in different currencies are listed, never added.
 */
export interface WalletDetailReservePositionViewModel {
  /** The allocation id (stable, #157). */
  readonly id: string;
  readonly fundName: string;
  /** «Весь кошелёк» or the code of the addressed account. */
  readonly targetText: string;
  /** The nominal in the position currency («300.00 EUR»). */
  readonly nominalText: string;
  /**
   * The current coverage in the account currencies («330.00 USD», «500.00 EUR + 220.00 USD»), shown when a part is in
   * another currency than the nominal; null otherwise. Without a deficit it is the equivalent of the nominal
   * («Эквивалент»), with one — the covered part («Покрыто»).
   */
  readonly equivalentText: string | null;
  /** The uncovered part in the position currency, or null when there is none. */
  readonly deficitText: string | null;
  /** Pairs without a current rate with the affected amount («EUR → USD: 300.00 EUR»). */
  readonly missingRates: readonly string[];
}

export interface WalletDetailReservesViewModel {
  readonly status: 'loading' | 'success' | 'error';
  readonly positions: readonly WalletDetailReservePositionViewModel[];
  /** More funds than one page were found: the list may be incomplete. */
  readonly partial: boolean;
}

/** #163: «Доля общего баланса» + «Остальные кошельки», only when the figure is correct (walletShare). */
export interface WalletDetailShareViewModel {
  readonly percentText: string;
  /** 0…100, the width of the bar. */
  readonly percent: number;
  readonly restText: string;
}

export interface WalletDetailWalletViewModel {
  readonly id: string;
  readonly name: string;
  readonly icon: IconName;
  /** Validated `#RRGGBB` of the wallet, or null. */
  readonly color: string | null;
  /** Wallet type name ('' when none). */
  readonly typeName: string;
  /** Display currency code ('' while the currencies are unknown). */
  readonly currencyCode: string;
  readonly isPrimary: boolean;
  readonly isArchived: boolean;
  readonly includeInTotal: boolean;
  readonly description: string | null;
  readonly balanceText: string;
  readonly balanceNegative: boolean;
  /** «по курсам на …» date text of a multi-currency balance, or null. */
  readonly ratesAsOfText: string | null;
  /** Currency codes of accounts left out of the balance for a missing rate. */
  readonly excludedAccountCodes: readonly string[];
  readonly funds: WalletDetailFundsViewModel;
  /** #163: the share in the summary, or null (hidden) when there is no correct figure. */
  readonly share: WalletDetailShareViewModel | null;
  /** #163: the reserve positions of the wallet. */
  readonly reserves: WalletDetailReservesViewModel;
  /** All accounts, archived ones last. */
  readonly accounts: readonly WalletDetailAccountViewModel[];
  readonly links: {
    readonly addOperation: WalletDetailLink;
    readonly transfer: WalletDetailLink;
    readonly statedBalance: WalletDetailLink;
    readonly allOperations: WalletDetailLink;
    readonly transfers: WalletDetailLink;
    readonly balanceHistory: WalletDetailLink;
    readonly funds: WalletDetailLink;
    readonly audit: WalletDetailLink;
  };
}

export interface WalletDetailViewModel {
  /**
   * #163: `panel` — the detail beside the wallet rows (it names the wallet itself); `drawer` — inside the drawer over the
   * list on a narrow screen (the drawer title names it).
   */
  readonly layout: 'panel' | 'drawer';
  /**
   * `loading` — no wallet data yet; `error` — the wallet could not be read (retry); `success` — `wallet` is set.
   * A reload of the same wallet keeps `success` with `refreshing = true` (the previous data stays on screen).
   */
  readonly status: WalletDetailBlockStatus;
  readonly error: string | null;
  readonly refreshing: boolean;
  /** Days back covered by the operations and history blocks. */
  readonly windowDays: number;
  readonly wallet: WalletDetailWalletViewModel | null;
  /** The last operations of the window (newest first); `partial` — the window holds more than one page. */
  readonly operations: {
    readonly status: WalletDetailBlockStatus;
    readonly error: string | null;
    readonly rows: readonly WalletDetailOperationViewModel[];
    readonly partial: boolean;
  };
  /**
   * End-of-day balances of the window in the display currency. `newestFirst` — rows are newest first (complete
   * window); a partial window keeps the server order (oldest first) so no false «latest» is shown.
   */
  readonly history: {
    readonly status: WalletDetailBlockStatus;
    readonly error: string | null;
    readonly points: readonly WalletDetailHistoryPointViewModel[];
    readonly partial: boolean;
    readonly newestFirst: boolean;
  };
  /** Outcome of an account action (archived/deleted), dismissible. */
  readonly accountNotice: string | null;
  /** Outcome of a wallet action started here (saved, made primary, archived), dismissible. */
  readonly walletNotice: string | null;
  /** Error of a wallet action started here («Сделать основным»). */
  readonly walletError: string | null;
}

/**
 * `retry` — re-read the wallet, its operations and history; `command` — a lifecycle command of the wallet;
 * `account` — archive/delete one account (the page confirms); `dismiss-notice` — hide the account/wallet notice;
 * `context-menu` / `pointer` / `keydown` — the wallet context menu of the header (issue #65 §2): the renderer forwards the
 * header's `contextmenu`, its pointer events (touch long press) and keys (ContextMenu / Shift+F10); the owner builds the
 * menu. The header carries `data-wallet-header` and is focusable.
 */
export type WalletDetailIntent =
  | { readonly type: 'retry' }
  | { readonly type: 'context-menu'; readonly event: MouseEvent }
  | { readonly type: 'pointer'; readonly phase: ContextMenuPointerPhase; readonly event: PointerEvent }
  | { readonly type: 'keydown'; readonly event: KeyboardEvent }
  | { readonly type: 'command'; readonly command: WalletDetailCommand }
  | { readonly type: 'account'; readonly action: 'archive' | 'delete'; readonly accountId: string }
  | { readonly type: 'dismiss-notice'; readonly notice: 'account' | 'wallet' };
