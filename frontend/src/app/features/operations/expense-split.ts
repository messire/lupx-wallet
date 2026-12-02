// Expense split preview helpers (ADR-0012 §2, М7): the server proposes the parts (POST /operations/expense-split),
// the user may correct the rate of a part taken from another account; the client then sends the parts explicitly.
// Amounts stay decimal strings (ADR-0005): the only arithmetic is the exact multiplication of shared/money/rate-math.

import { ExpenseSplitProposal, OperationPartRequest } from '../../data-access/operations/operations-api.models';
import { isValidAmount } from '@shared/money/money';
import { absAmount, multiplyByRate } from '@shared/money/rate-math';

function decimals(amount: string): number {
  const dot = amount.indexOf('.');
  return dot < 0 ? 0 : amount.length - dot - 1;
}

/** A rate the user typed: a valid, strictly positive decimal (a comma is accepted as the separator). */
export function parseRateInput(raw: string): string | null {
  const normalized = raw.trim().replace(',', '.');
  if (!isValidAmount(normalized) || normalized.startsWith('-') || /^0*\.?0*$/.test(normalized)) {
    return null;
  }
  return normalized;
}

/** One row of the preview: a proposal part with the rate the user may have corrected. */
export interface SplitPreviewRow {
  /** null for account C when it does not exist yet (created with the operation, К1). */
  accountId: string | null;
  currencyId: string;
  /** Account C — the operation currency; its part is the rest and may go negative (М6). */
  isOperationAccount: boolean;
  /** Write off, in the account currency, unsigned. */
  amount: string;
  /** Cover, in the operation currency. */
  coveredAmount: string;
  /** Units of the account currency for 1 unit of the operation currency. */
  rate: string;
  /** The proposal's own (current) rate. */
  proposedRate: string;
  isManualRate: boolean;
  /** Free funds of the account before the operation (balance − reserves, К2), in the account currency. */
  free: string;
}

/**
 * Rows of the preview: the proposal's parts, the user's rate (by account) replacing the current one for the
 * accounts other than C. The written-off amount of such a part is `coveredAmount × rate`, rounded to the
 * precision of the proposed amount (at least two digits).
 */
export function previewRows(proposal: ExpenseSplitProposal, rateOverrides: Readonly<Record<string, string>>): SplitPreviewRow[] {
  return proposal.parts.map((part, index) => {
    const isOperationAccount = index === 0;
    const proposedAmount = absAmount(part.amount.amount);
    const override = !isOperationAccount && part.accountId ? rateOverrides[part.accountId] : undefined;
    const rate = override ?? part.rate;
    const isManualRate = override !== undefined && override !== part.rate;
    const amount = isManualRate
      ? (multiplyByRate(part.coveredAmount.amount, rate, Math.max(2, decimals(proposedAmount))) ?? proposedAmount)
      : proposedAmount;
    return {
      accountId: part.accountId,
      currencyId: part.currencyId,
      isOperationAccount,
      amount,
      coveredAmount: part.coveredAmount.amount,
      rate,
      proposedRate: part.rate,
      isManualRate,
      free: part.free.amount,
    };
  });
}

/** The proposal spills onto other accounts or leaves an uncovered rest (account C goes negative). */
export function needsSplit(proposal: ExpenseSplitProposal): boolean {
  return proposal.parts.length > 1 || !/^-?0+(\.0+)?$/.test(proposal.uncoveredAmount.amount.trim());
}

/**
 * Parts to send with the operation, or `undefined` to let the server split by itself (the same policy).
 * Explicit parts are needed when the user corrected a rate (М7) and when an account has no rate to the operation
 * currency: without parts the server would answer 400 `rate-required`, so the proposal is accepted as it is.
 */
export function explicitParts(proposal: ExpenseSplitProposal, rows: readonly SplitPreviewRow[]): OperationPartRequest[] | undefined {
  const edited = rows.some((row) => row.isManualRate);
  const rateMissing = proposal.accountsWithoutRate.length > 0 && needsSplit(proposal);
  if (!edited && !rateMissing) {
    return undefined;
  }
  return rows
    .filter((row): row is SplitPreviewRow & { accountId: string } => !row.isOperationAccount && row.accountId !== null)
    .map((row) => ({ accountId: row.accountId, amount: row.amount, coveredAmount: row.coveredAmount }));
}
