/**
 * Slot `transfers.list` — the transfer list of «Переводы» (docs/design/v2/03 §3.2, ADR-0002, ADR-0012 §3,
 * ADR-0014 §3, ADR-0015 §4): the loading/error/empty states, the rows and «Загрузить ещё».
 * Owner: pages/transfers-page/TransfersComponent (the wallet filter and the URL, requests, the row-actions dialog,
 * the transfer form, the delete confirmation, restore, toasts).
 * Default renderer: components/transfers-list/TransfersListComponent.
 *
 * Amounts are server values formatted for display, each in its own currency (ADR-0005). Semantics a theme must keep:
 * a transfer moves money between the user's own wallets — it is neither an expense nor an income; a conversion shows
 * both amounts and the rate (ADR-0012 §3); a deleted transfer stays in the list, excluded from the balances of both
 * wallets, and can be restored (ADR-0002 §3). Transfers are not edited.
 *
 * DOM contract (e2e and behaviour): rows are `tbody tr` (or other elements) with class `is-deleted` when deleted; the
 * «···» button's accessible name starts with «Действия с переводом» (`actionsLabel`).
 */

export interface TransferListRowViewModel {
  readonly id: string;
  /** Transfer date (ISO `yyyy-mm-dd`, as the server sends it). */
  readonly date: string;
  /** First row of its date — the mobile list shows the date as a group heading there. */
  readonly groupStart: boolean;
  readonly sourceWalletName: string;
  readonly targetWalletName: string;
  /** «100.00 EUR» or, for a conversion or with a fee, «100.00 EUR → 108.32 USD» / «100.00 EUR → 98.00 EUR». */
  readonly amountText: string;
  /**
   * Rate of a conversion («1 EUR = 1.0832 USD»; with a fee the conversion rate and the effective one:
   * «1 EUR = 1.1 USD · с комиссией 1.078»), otherwise null.
   */
  readonly rateText: string | null;
  /**
   * The fee of the transfer («Комиссия 2.00 EUR (2.5 %)», issue #120), otherwise null. Part of the transfer, not an
   * expense: a theme shows it next to the amount/rate of the same row, never as a row of its own.
   */
  readonly feeText: string | null;
  readonly deleted: boolean;
  /** Accessible name of the «···» button: route, amount and date. */
  readonly actionsLabel: string;
}

/**
 * `loading` — the first page is loading (no rows yet); `error` — the list failed to load (`errorMessage`, retry);
 * `empty-filtered` — nothing matches the applied wallet filter; `empty` — no transfers at all; `list` — `rows`.
 */
export type TransfersListState = 'loading' | 'error' | 'empty-filtered' | 'empty' | 'list';

export interface TransfersListViewModel {
  readonly state: TransfersListState;
  readonly errorMessage: string | null;
  readonly rows: readonly TransferListRowViewModel[];
  /** «Загрузить ещё» is available. */
  readonly hasMore: boolean;
  /** A request is in flight (next page or a reload with rows on screen). */
  readonly loadingMore: boolean;
}

/**
 * `actions` — open the row's actions («···»: details, delete/restore, history); `delete` (asks for confirmation) /
 * `restore` — direct row actions (`delete` for a transfer that is not deleted, `restore` for a deleted one);
 * `retry` — reload after an error; `load-more` — the next page.
 */
export type TransfersListIntent =
  | { readonly type: 'actions' | 'delete' | 'restore'; readonly transferId: string }
  | { readonly type: 'retry' | 'load-more' };
