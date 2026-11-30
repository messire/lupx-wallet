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

/** Parses an `OperationKind` from a URL query value (`?kind=`); anything else is `null`. */
export function parseOperationKind(value: string | null): OperationKind | null {
  return value === 'Expense' || value === 'Income' || value === 'Adjustment' ? value : null;
}
