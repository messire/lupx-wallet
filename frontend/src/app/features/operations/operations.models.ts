// Operations screen state model (not part of the API contract — a derived view
// of OperationType, enriched with the behaviorKind code, for the form/filter).

/** Operation type enriched with its behaviorKind code, for the form/filter. */
export interface OperationTypeOption {
  id: string;
  name: string;
  behaviorKindCode: string;
}

/** Kind of a directly created operation — the quick form's segments (docs/design/v2/03 §3.2 «Быстрая форма»). */
export type OperationKind = 'Expense' | 'Income' | 'Adjustment';

export const OPERATION_KINDS: readonly { value: OperationKind; label: string }[] = [
  { value: 'Expense', label: 'Расход' },
  { value: 'Income', label: 'Доход' },
  { value: 'Adjustment', label: 'Корректировка' },
];

/** An account of a wallet as the operation forms need it (ADR-0012 §1). */
export interface OperationAccountOption {
  id: string;
  currencyId: string;
  currencyCode: string;
  /** The account's own accounting start (К4) — the lower bound of its stated-balance date. */
  accountingStartDate: string;
  /** Hidden from the choice for new operations (К8); a stated balance is still allowed. */
  isArchived: boolean;
}

/** An active currency offered as the operation currency (any active currency — a missing account is created, К1). */
export interface OperationCurrencyOption {
  id: string;
  code: string;
  name: string;
}

/**
 * Default currency of a new operation in a wallet: the only active account's currency, else the active account in the
 * display currency, else the first active account; the display currency when the wallet has no active account.
 */
export function defaultOperationCurrencyId(accounts: readonly OperationAccountOption[], displayCurrencyId: string | null): string | null {
  const active = accounts.filter((account) => !account.isArchived);
  if (active.length === 1) {
    return active[0].currencyId;
  }
  return active.find((account) => account.currencyId === displayCurrencyId)?.currencyId ?? active[0]?.currencyId ?? displayCurrencyId;
}

/**
 * What happens with the account of the chosen operation currency — a hint under the currency field, `null` when the
 * wallet has an active account in it. No account: it is created with the operation (вопрос 8, К1). An archived
 * account: the operation is written to it and the account is returned from the archive (К10 «Б», ADR-0012 М18 — kept here only).
 */
export function operationCurrencyNote(accounts: readonly OperationAccountOption[], currencyId: string, currencyCode: string): string | null {
  const account = accounts.find((candidate) => candidate.currencyId === currencyId);
  if (!account) {
    return `Счёта в ${currencyCode} в кошельке нет — он будет создан вместе с операцией.`;
  }
  return account.isArchived ? `Счёт в ${currencyCode} в архиве — он будет возвращён из архива, операция будет записана на него.` : null;
}

/** Parses an `OperationKind` from a URL query value (`?kind=`); anything else is `null`. */
export function parseOperationKind(value: string | null): OperationKind | null {
  return value === 'Expense' || value === 'Income' || value === 'Adjustment' ? value : null;
}
