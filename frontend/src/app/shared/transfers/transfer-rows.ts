// How a transfer (one transaction of kind Transfer with two postings, ADR-0014 §3) is shown in the transaction list
// («Операции») and in the history of a wallet. The single switch is TRANSFER_ROW_MODE.

import { compareAmounts, Money } from '../money/money';
import { feeAmountText } from './transfer-fee';
import { Operation } from '../../data-access/operations/operations-api.models';

/**
 * `single` — one row «A → B» with both amounts (issue #46, question 2, option A — the default until the owner decides);
 * `perSide` — one row per side (debit of the source, credit of the target), as before issue #46 (option B).
 */
export type TransferRowMode = 'single' | 'perSide';

/** The one place to switch the transfer presentation of the operations list and the wallet history. */
export const TRANSFER_ROW_MODE: TransferRowMode = 'single';

/** Which side of a transfer a row shows: `both` — the whole transfer in one row. */
export type TransferSide = 'both' | 'source' | 'target';

/** A row of a transaction list: `side` is set only for a transfer. */
export interface OperationRow {
  /** Unique within the list (a transfer shown per side has two rows of one transaction). */
  key: string;
  operation: Operation;
  side: TransferSide | null;
}

/**
 * Rows of a transaction list. With `walletId` (the history of one wallet) a transfer shown per side keeps only the
 * sides of that wallet; in the `single` mode a transfer is one row anyway.
 */
export function toOperationRows(
  operations: readonly Operation[],
  options: { mode?: TransferRowMode; walletId?: string | null } = {},
): OperationRow[] {
  const mode = options.mode ?? TRANSFER_ROW_MODE;
  const rows: OperationRow[] = [];
  for (const operation of operations) {
    if (operation.kind !== 'Transfer' || !operation.transfer) {
      rows.push({ key: operation.id, operation, side: null });
      continue;
    }
    if (mode === 'single') {
      rows.push({ key: operation.id, operation, side: 'both' });
      continue;
    }
    const sides = ['source', 'target'] as const;
    for (const side of sides) {
      if (!options.walletId || transferSideWalletId(operation, side) === options.walletId) {
        rows.push({ key: `${operation.id}:${side}`, operation, side });
      }
    }
  }
  return rows;
}

function transferSideWalletId(operation: Operation, side: 'source' | 'target'): string {
  return side === 'source' ? operation.walletId : (operation.transfer?.targetWalletId ?? operation.walletId);
}

/** Name of a wallet and code of an account currency — supplied by the screen from its lookups. */
export interface TransferLabelLookups {
  walletName: (walletId: string) => string;
  currencyCode: (currencyId: string) => string | undefined;
  /** An amount with its currency code, as the screen formats money. */
  money: (value: Money) => string;
}

/** «Кошелёк A (EUR) → Кошелёк B (USD)»; one wallet: «Кошелёк A: EUR → USD». */
export function transferRouteText(operation: Operation, lookups: TransferLabelLookups): string {
  const transfer = operation.transfer;
  if (!transfer) {
    return '';
  }
  const sourceCode = lookups.currencyCode(operation.amount.currencyId) ?? '';
  const targetCode = lookups.currencyCode(transfer.targetAmount.currencyId) ?? '';
  if (transfer.targetWalletId === operation.walletId) {
    return `${lookups.walletName(operation.walletId)}: ${sourceCode} → ${targetCode}`;
  }
  const source = sourceCode ? `${lookups.walletName(operation.walletId)} (${sourceCode})` : lookups.walletName(operation.walletId);
  const target = targetCode ? `${lookups.walletName(transfer.targetWalletId)} (${targetCode})` : lookups.walletName(transfer.targetWalletId);
  return `${source} → ${target}`;
}

/**
 * The amount of a transfer row: `both` — «100 EUR → 110 USD» (one amount when the currencies are equal);
 * `source` — «−100 EUR»; `target` — «+110 USD».
 */
export function transferAmountText(operation: Operation, side: TransferSide, lookups: TransferLabelLookups): string {
  const transfer = operation.transfer;
  if (!transfer) {
    return lookups.money(operation.amount);
  }
  const debit = lookups.money(operation.amount);
  const credit = lookups.money(transfer.targetAmount);
  if (side === 'source') {
    return `−${debit}`;
  }
  if (side === 'target') {
    return `+${credit}`;
  }
  // The stored amounts are compared, not the rounded texts: a small fee (100.001 EUR → 100 EUR) must not collapse the
  // two sides into one amount (review #120 N4).
  const sameAmount =
    operation.amount.currencyId === transfer.targetAmount.currencyId && compareAmounts(operation.amount.amount, transfer.targetAmount.amount) === 0;
  return sameAmount ? debit : `${debit} → ${credit}`;
}

/**
 * The side of a transfer a wallet's history shows in the `single` mode: the wallet is the source only, the target
 * only, or both (a transfer between accounts of one wallet).
 */
export function transferSideForWallet(operation: Operation, walletId: string): TransferSide {
  const transfer = operation.transfer;
  if (!transfer || transfer.targetWalletId === operation.walletId) {
    return 'both';
  }
  return transfer.targetWalletId === walletId ? 'target' : operation.walletId === walletId ? 'source' : 'both';
}

/**
 * The fee of a transfer row (issue #120): «Комиссия 2.00 EUR» or «Комиссия 2.50 EUR (2.5 %)» — in the source currency,
 * rounded for display (the exact value is in the transfer's details; a fee that would round to zero is shown exactly);
 * `null` without a fee. Shown in the row of the
 * transfer itself, never as a row of its own; on the target side (another wallet) it is the same informational note.
 */
export function transferFeeText(operation: Operation, lookups: TransferLabelLookups): string | null {
  const fee = operation.transfer?.fee;
  if (!fee) {
    return null;
  }
  const amount = feeAmountText(fee.amount.amount, fee.amount.currencyCode ?? lookups.currencyCode(fee.amount.currencyId), lookups.money(fee.amount));
  return fee.mode === 'Percent' ? `Комиссия ${amount} (${fee.value}\u00a0%)` : `Комиссия ${amount}`;
}
