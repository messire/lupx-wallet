import { BadgeTone } from '@shared/ui/badge/badge.component';

/**
 * Slot `operations.journal` — the transaction journal of «Операции» (docs/design/v2/03 §3.2, ADR-0002, ADR-0003 §6,
 * ADR-0012, ADR-0014, ADR-0015 §4): the loading/error/empty states, the rows and «Загрузить ещё».
 * Owner: pages/operations-page/OperationsComponent (filters and the URL, requests, the row-actions dialog, the
 * operation and «Указать баланс» forms, the delete confirmation, restore, toasts).
 * Default renderer: components/operations-journal/OperationsJournalComponent.
 *
 * Amounts are server values formatted for display, each in the operation's own currency (ADR-0005, ADR-0012 §2).
 * Semantics a theme must keep:
 * - a `correction` row is a system record (ADR-0003 §6): marked «Система», it is never edited, deleted or restored —
 *   it offers only its change history;
 * - a `transfer` row is not an expense or income of the user (ADR-0014 §3): it is managed on «Переводы»;
 * - a deleted row stays in the list, excluded from the balances, and can be restored (ADR-0002 §3).
 *
 * DOM contract (e2e and behaviour): rows are `tbody tr` (or other elements) with classes `is-deleted`, `is-system`
 * (correction) and `transfer-row` (transfer); the «···» button's accessible name starts with «Действия с операцией»
 * (`actionsLabel`); a correction's history link is named by `historyLink.ariaLabel` inside `td.actions`; the delta
 * adjustment note is `td.type-col .row-note`; a transfer row has the link «Открыть перевод».
 */

/** A route with query parameters, for `[routerLink]` + `[queryParams]`. */
export interface OperationRouteLink {
  readonly path: string;
  readonly query: Readonly<Record<string, string>>;
}

/** `operation` — income/expense/delta adjustment (row «···»); `transfer`; `correction` — system correction amount. */
export type OperationJournalRowKind = 'operation' | 'transfer' | 'correction';

export interface OperationJournalRowViewModel {
  /** Unique within the list (a transfer shown per side has two rows of one transaction). */
  readonly key: string;
  readonly operationId: string;
  readonly kind: OperationJournalRowKind;
  /** Operation date (ISO `yyyy-mm-dd`, as the server sends it). */
  readonly date: string;
  /** First row of its date — the mobile list shows the date as a group heading there. */
  readonly groupStart: boolean;
  /** Type badge: the operation type name, «Перевод», or the correction title («Неизвестные траты/доходы»). */
  readonly typeLabel: string;
  readonly typeTone: BadgeTone;
  /**
   * Under the type: the stated balance of a correction, «Изменение на сумму» of a delta adjustment, or the fee of a
   * transfer («Комиссия 2.00 EUR», issue #120).
   */
  readonly note: string | null;
  /**
   * Issue #130: the description of an income/expense — a second line under the category (`.row-description` inside
   * `td.type-col`), shown in every theme; null (no line at all, not an empty one) when there is none and for any other kind.
   */
  readonly description: string | null;
  /** Wallet name, or «A (EUR) → B (USD)» of a transfer. */
  readonly walletText: string;
  /** Signed amount text with its currency (e.g. «+100.00 EUR», «−50.00 USD», both amounts of a transfer). */
  readonly amountText: string;
  /** Colour cue of the amount; always duplicated by the sign or `amountCategory` text. */
  readonly amountDirection: 'income' | 'expense' | 'neutral';
  /** «доход» / «расход» next to the amount of an income/expense, otherwise null. */
  readonly amountCategory: string | null;
  /** Postings of an expense taken from several accounts («Списано: …»), otherwise null. */
  readonly partsText: string | null;
  /** «Система» badge (correction) with its tooltip. */
  readonly system: { readonly title: string } | null;
  /** Deleted (soft): the «Удалена» badge and its tooltip with the deletion date. */
  readonly deleted: { readonly title: string } | null;
  /** Accessible name of the «···» button; null when the row has no actions menu (transfer, correction). */
  readonly actionsLabel: string | null;
  /** Direct actions a theme may offer besides «···» (the owner checks them again). */
  readonly canEdit: boolean;
  readonly canDelete: boolean;
  readonly canRestore: boolean;
  /** «Открыть перевод» of a transfer row. */
  readonly transferLink: OperationRouteLink | null;
  /** «История изменений» link of a transfer/correction row (`ariaLabel` null — the visible text is the name). */
  readonly historyLink: (OperationRouteLink & { readonly ariaLabel: string | null }) | null;
}

/**
 * `loading` — the first page is loading (no rows yet); `error` — the list failed to load (`errorMessage`, retry);
 * `empty-filtered` — nothing matches the applied filters; `empty` — no operations at all; `list` — `rows`.
 */
export type OperationsJournalState = 'loading' | 'error' | 'empty-filtered' | 'empty' | 'list';

export interface OperationsJournalViewModel {
  readonly state: OperationsJournalState;
  readonly errorMessage: string | null;
  readonly rows: readonly OperationJournalRowViewModel[];
  /** «Загрузить ещё» is available. */
  readonly hasMore: boolean;
  /** A request is in flight (next page or a reload with rows on screen). */
  readonly loadingMore: boolean;
}

/**
 * `actions` — open the row's actions («···»: details, edit, delete/restore, history); `edit` / `delete` (asks for
 * confirmation) / `restore` — direct row actions; `retry` — reload after an error; `load-more` — the next page.
 */
export type OperationsJournalIntent =
  | { readonly type: 'actions' | 'edit' | 'delete' | 'restore'; readonly operationId: string }
  | { readonly type: 'retry' | 'load-more' };
