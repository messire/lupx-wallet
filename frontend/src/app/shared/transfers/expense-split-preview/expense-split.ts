// Expense split preview helpers (ADR-0012 §2, М6, М7; UC-12): the server proposes the parts
// (POST /operations/expense-split), the user may correct the rate of a part taken from another account and must give
// a rate for an account with free funds that has none (the server answers 400 `rate-required` otherwise); the client
// then sends the parts explicitly. Amounts stay decimal strings (ADR-0005): the only arithmetic is the exact
// multiplication of shared/money/rate-math and the string comparisons of shared/money/money.

import { ExpenseSplitProposal, OperationPartRequest } from '../../../data-access/operations/operations-api.models';
import { compareAmounts, isPositiveAmount, isValidAmount, isZeroAmount } from '@shared/money/money';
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

/** The proposal spills onto other accounts or leaves an uncovered rest (account C goes negative). */
export function needsSplit(proposal: ExpenseSplitProposal): boolean {
  return proposal.parts.length > 1 || !isZeroAmount(proposal.uncoveredAmount.amount);
}

/**
 * One row of the preview.
 * - `operation` — account C (the expense currency): takes the rest and may go negative (М6); no rate.
 * - `spill` — a part of the proposal from another account; its rate may be corrected (М7).
 * - `without-rate` — an account with free funds that has no rate to the expense currency (UC-12): it takes part only
 *   with a rate typed by the user, and then covers what the other accounts leave uncovered.
 */
export interface SplitPreviewRow {
  kind: 'operation' | 'spill' | 'without-rate';
  /** null for account C when it does not exist yet (created with the operation, К1). */
  accountId: string | null;
  currencyId: string;
  /** Written off, in the account currency, unsigned; '' while a `without-rate` row has no rate. */
  amount: string;
  /** Covered, in the expense currency; '0' when the row takes nothing. */
  coveredAmount: string;
  /** The applied rate (units of the account currency for 1 unit of the expense currency); '' without one. */
  rate: string;
  /** The proposal's own (current) rate; null for a `without-rate` row. */
  proposedRate: string | null;
  isManualRate: boolean;
  /** Free funds of the account before the operation (balance − reserves, К2); null when the proposal does not say. */
  free: string | null;
  /** The text of the rate field: what the user typed, or the current rate. */
  rateInput: string;
  /** Something was typed in the rate field and it is not a positive number (or a `spill` field was cleared). */
  rateInvalid: boolean;
  /** A `without-rate` row without a valid rate while the expense is not covered: the rate must be given. */
  rateRequired: boolean;
}

export interface SplitView {
  rows: SplitPreviewRow[];
  /** Left uncovered after all rows — account C goes negative by this much (М6), ≥ 0. */
  uncovered: string;
  /** What the request carries as `parts`; null — the server splits by itself (the same policy, no manual rate). */
  parts: OperationPartRequest[] | null;
  /** No invalid rate and no missing required rate — the expense may be saved (R1, UC-12). */
  valid: boolean;
  /** Accounts without a rate that the expense does not need (the other accounts cover it). */
  unneededWithoutRate: string[];
}

export interface SplitViewOptions {
  /** The user's text in the rate fields, by account id. */
  rateInputs: Readonly<Record<string, string>>;
  /** Currency of each wallet account (to name and price an account without a rate). */
  accountCurrency: (accountId: string) => string | null;
  /** Decimal digits of a currency's minor unit, for the amount at a typed rate. */
  fractionDigits: (currencyId: string) => number;
  /** Shows a rate for the field ("1.0832" instead of "1.083200000"). */
  formatRate?: (rate: string) => string;
}

/**
 * The rows of the preview and what to send. A `spill` part at a corrected rate takes `covered × rate` from its account,
 * rounded to the currency's digits (or to the proposed amount's digits when it has more). The uncovered rest of the
 * proposal goes, in order, to the `without-rate` accounts with a valid typed rate (each takes the whole rest:
 * its free funds are not in the proposal). Explicit parts are sent after a corrected rate and whenever the proposal has
 * an account without a rate and the expense spills (otherwise the server answers 400 `rate-required`).
 */
export function buildSplitView(proposal: ExpenseSplitProposal, options: SplitViewOptions): SplitView {
  const showRate = options.formatRate ?? ((rate: string) => rate);
  const rows: SplitPreviewRow[] = proposal.parts.map((part, index) => {
    const proposedAmount = absAmount(part.amount.amount);
    if (index === 0) {
      return {
        kind: 'operation',
        accountId: part.accountId,
        currencyId: part.currencyId,
        amount: proposedAmount,
        coveredAmount: part.coveredAmount.amount,
        rate: part.rate,
        proposedRate: part.rate,
        isManualRate: false,
        free: part.free.amount,
        rateInput: '',
        rateInvalid: false,
        rateRequired: false,
      };
    }
    const raw = part.accountId ? options.rateInputs[part.accountId] : undefined;
    const typed = raw === undefined ? null : parseRateInput(raw);
    const rate = typed ?? part.rate;
    const isManualRate = typed !== null && compareAmounts(typed, part.rate) !== 0;
    const digits = Math.max(options.fractionDigits(part.currencyId), decimals(proposedAmount));
    const amount = isManualRate ? (multiplyByRate(part.coveredAmount.amount, rate, digits) ?? proposedAmount) : proposedAmount;
    return {
      kind: 'spill',
      accountId: part.accountId,
      currencyId: part.currencyId,
      amount,
      coveredAmount: part.coveredAmount.amount,
      rate,
      proposedRate: part.rate,
      isManualRate,
      free: part.free.amount,
      rateInput: raw ?? showRate(part.rate),
      rateInvalid: raw !== undefined && typed === null,
      rateRequired: false,
    };
  });

  let uncovered = isPositiveAmount(proposal.uncoveredAmount.amount) ? proposal.uncoveredAmount.amount : '0';
  const unneededWithoutRate: string[] = [];
  const withoutRate: SplitPreviewRow[] = [];
  for (const accountId of proposal.accountsWithoutRate) {
    if (!isPositiveAmount(proposal.uncoveredAmount.amount)) {
      unneededWithoutRate.push(accountId);
      continue;
    }
    const currencyId = options.accountCurrency(accountId) ?? '';
    const raw = options.rateInputs[accountId];
    const typed = raw === undefined ? null : parseRateInput(raw);
    const covers = typed !== null && isPositiveAmount(uncovered);
    const covered = covers ? uncovered : '0';
    const amount = covers ? (multiplyByRate(covered, typed, options.fractionDigits(currencyId)) ?? '') : '';
    if (covers) {
      uncovered = '0';
    }
    withoutRate.push({
      kind: 'without-rate',
      accountId,
      currencyId,
      amount,
      coveredAmount: covered,
      rate: typed ?? '',
      proposedRate: null,
      isManualRate: typed !== null,
      free: null,
      rateInput: raw ?? '',
      rateInvalid: raw !== undefined && raw.trim() !== '' && typed === null,
      rateRequired: false,
    });
  }
  const stillUncovered = isPositiveAmount(uncovered);
  for (const row of withoutRate) {
    row.rateRequired = stillUncovered && row.rate === '';
    rows.push(row);
  }

  const edited = rows.some((row) => row.kind === 'spill' && row.isManualRate);
  const rateMissing = proposal.accountsWithoutRate.length > 0 && needsSplit(proposal);
  const parts =
    edited || rateMissing
      ? rows
          .filter(
            (row): row is SplitPreviewRow & { accountId: string } =>
              row.kind !== 'operation' && row.accountId !== null && isPositiveAmount(row.coveredAmount) && isPositiveAmount(row.amount),
          )
          .map((row) => ({ accountId: row.accountId, amount: row.amount, coveredAmount: row.coveredAmount }))
      : null;

  return {
    rows,
    uncovered,
    parts,
    valid: !rows.some((row) => row.rateInvalid || row.rateRequired),
    unneededWithoutRate,
  };
}
