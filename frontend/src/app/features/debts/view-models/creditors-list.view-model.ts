/**
 * Slot `creditors.list` — the dictionary of loan creditors on «Кредиторы» with its states (docs/design/v2/03 §3.4,
 * ADR-0010 §3, ADR-0015 §4). Owner: features/debts/pages/creditors-page/CreditorsComponent (the «Новый кредитор» form,
 * the rename and delete dialogs, writes). Default renderer: components/creditors-list/CreditorsListComponent.
 *
 * A fund's creditor is free text in the fund, not this dictionary. Only an unused creditor can be deleted (the server
 * answers 409 otherwise and the owner shows why); an inactive one stays listed and can still be renamed or deleted.
 */

/** A route with query parameters, for `[routerLink]` + `[queryParams]`. */
export interface CreditorRouteLink {
  readonly path: string;
  readonly query: Readonly<Record<string, string>>;
}

export interface CreditorRowViewModel {
  readonly id: string;
  readonly name: string;
  readonly active: boolean;
  /** «Кредиты» — the loans of this creditor (`/obligations/loans?creditorId=`). */
  readonly loans: CreditorRouteLink;
}

/** `loading` — the list is loading (no rows yet); `error` — it failed (retry); `empty` — no creditors yet. */
export type CreditorsListStatus = 'loading' | 'error' | 'empty' | 'success';

export interface CreditorsListViewModel {
  readonly status: CreditorsListStatus;
  readonly error: string | null;
  /** Active and inactive creditors, sorted by name. */
  readonly creditors: readonly CreditorRowViewModel[];
}

/**
 * `rename` — open the rename dialog; `deactivate` — deactivate an active creditor; `delete` — ask to delete it;
 * `retry` — reload the list.
 */
export type CreditorsListIntent =
  | { readonly type: 'rename' | 'deactivate' | 'delete'; readonly creditorId: string }
  | { readonly type: 'retry' };
