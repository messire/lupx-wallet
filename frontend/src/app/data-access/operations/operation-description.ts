// Issue #130: the optional description of an income/expense — the same rules as the server (OperationDescription.cs).
/** Issue #130: the longest description of an income/expense, in characters (Unicode code points, as the server counts). */
export const OPERATION_DESCRIPTION_MAX_LENGTH = 255;

/** Length of a description in characters — code points, not UTF-16 units (an emoji is one), the server's unit. */
export function descriptionLength(text: string): number {
  return [...text].length;
}

/** The description as the server stores it: trimmed, `null` when empty (issue #130). */
export function normalizeDescription(text: string | null | undefined): string | null {
  const trimmed = (text ?? '').trim();
  return trimmed === '' ? null : trimmed;
}

/** Validator: `{ descriptionLength: { actual } }` when the trimmed text is longer than {@link OPERATION_DESCRIPTION_MAX_LENGTH}. */
export function descriptionLengthValidator(control: { value: unknown }): { descriptionLength: { actual: number } } | null {
  const text = typeof control.value === 'string' ? control.value.trim() : '';
  const actual = descriptionLength(text);
  return actual > OPERATION_DESCRIPTION_MAX_LENGTH ? { descriptionLength: { actual } } : null;
}

/** Only an income and an expense carry a description (a delta adjustment, a transfer and a correction do not). */
export function kindHasDescription(kind: string | null | undefined): boolean {
  return kind === 'Expense' || kind === 'Income';
}
