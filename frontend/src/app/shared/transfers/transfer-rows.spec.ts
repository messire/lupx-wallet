import { Operation } from '../../data-access/operations/operations-api.models';
import { formatMoney, Money } from '../money/money';
import { TRANSFER_ROW_MODE, TransferLabelLookups, toOperationRows, transferAmountText, transferFeeText, transferRouteText, transferSideForWallet } from './transfer-rows';

const money = (amount: string, currencyId: string): Money => ({ amount, currencyId });

const expense: Operation = {
  id: 'op-1',
  kind: 'Expense',
  walletId: 'w-a',
  accountId: 'acc-a-eur',
  postings: [{ role: 'Main', walletId: 'w-a', accountId: 'acc-a-eur', amount: money('-5.00', 'c-eur'), coveredAmount: null, rate: null, isManualRate: false }],
  operationTypeId: 'ot-1',
  amount: money('5.00', 'c-eur'),
  operationDate: '2026-12-01',
  adjustmentMode: null,
  statedBalance: null,
  transfer: null,
  isDeleted: false,
  deletedAt: null,
  createdAt: '',
  updatedAt: '',
};

const transfer: Operation = {
  ...expense,
  id: 't-1',
  kind: 'Transfer',
  operationTypeId: null,
  amount: money('100.00', 'c-eur'),
  postings: [
    { role: 'TransferSource', walletId: 'w-a', accountId: 'acc-a-eur', amount: money('-100.00', 'c-eur'), coveredAmount: null, rate: null, isManualRate: false },
    { role: 'TransferTarget', walletId: 'w-b', accountId: 'acc-b-usd', amount: money('110.00', 'c-usd'), coveredAmount: null, rate: '1.1', isManualRate: true },
  ],
  transfer: { targetWalletId: 'w-b', targetAccountId: 'acc-b-usd', targetAmount: money('110.00', 'c-usd'), rate: '1.1', isManualRate: true, fee: null, transferAmount: money('100.00', 'c-eur'), conversionRate: '1.1' },
};

const lookups: TransferLabelLookups = {
  walletName: (id) => ({ 'w-a': 'Кошелёк A', 'w-b': 'Кошелёк B' })[id] ?? id,
  currencyCode: (id) => ({ 'c-eur': 'EUR', 'c-usd': 'USD' })[id],
  money: (value) => `${value.amount.replace(/^-/, '')} ${({ 'c-eur': 'EUR', 'c-usd': 'USD' } as Record<string, string>)[value.currencyId]}`,
};

describe('transfer rows (issue #46, question 2)', () => {
  it('shows a transfer as one row by default (option A)', () => {
    expect(TRANSFER_ROW_MODE).toBe('single');
    const rows = toOperationRows([expense, transfer]);
    expect(rows.map((row) => [row.key, row.side])).toEqual([
      ['op-1', null],
      ['t-1', 'both'],
    ]);
  });

  it('switches to one row per side (option B) and keeps only the sides of the given wallet', () => {
    expect(toOperationRows([transfer], { mode: 'perSide' }).map((row) => row.key)).toEqual(['t-1:source', 't-1:target']);
    expect(toOperationRows([transfer], { mode: 'perSide', walletId: 'w-b' }).map((row) => row.side)).toEqual(['target']);
  });

  it('names both wallets with their currencies, or one wallet with both currencies', () => {
    expect(transferRouteText(transfer, lookups)).toBe('Кошелёк A (EUR) → Кошелёк B (USD)');
    const sameWallet: Operation = { ...transfer, transfer: { ...transfer.transfer!, targetWalletId: 'w-a' } };
    expect(transferRouteText(sameWallet, lookups)).toBe('Кошелёк A: EUR → USD');
  });

  it('shows both amounts in one row and the signed amount of one side', () => {
    expect(transferAmountText(transfer, 'both', lookups)).toBe('100.00 EUR → 110.00 USD');
    expect(transferAmountText(transfer, 'source', lookups)).toBe('−100.00 EUR');
    expect(transferAmountText(transfer, 'target', lookups)).toBe('+110.00 USD');
    const oneCurrency: Operation = { ...transfer, transfer: { ...transfer.transfer!, targetAmount: money('100.00', 'c-eur') } };
    expect(transferAmountText(oneCurrency, 'both', lookups)).toBe('100.00 EUR');
  });

  it('picks the side a wallet history shows', () => {
    expect(transferSideForWallet(transfer, 'w-a')).toBe('source');
    expect(transferSideForWallet(transfer, 'w-b')).toBe('target');
    expect(transferSideForWallet({ ...transfer, transfer: { ...transfer.transfer!, targetWalletId: 'w-a' } }, 'w-a')).toBe('both');
  });

  it('shows the fee of a transfer in its own row (issue #120)', () => {
    expect(transferFeeText(transfer, lookups)).toBeNull();
    const withFee: Operation = {
      ...transfer,
      transfer: { ...transfer.transfer!, fee: { mode: 'Percent', value: '2.5', amount: money('2.49975', 'c-eur') } },
    };
    expect(transferFeeText(withFee, lookups)).toBe('Комиссия 2.49975 EUR (2.5\u00a0%)');
    const fixed: Operation = { ...transfer, transfer: { ...transfer.transfer!, fee: { mode: 'Fixed', value: '2', amount: money('2', 'c-eur') } } };
    expect(transferFeeText(fixed, lookups)).toBe('Комиссия 2 EUR');
  });

  it('a small fee never collapses both sides into one amount or shows as «0.00» (review #120 N4)', () => {
    const rounding: TransferLabelLookups = { ...lookups, money: (value) => formatMoney(value, lookups.currencyCode(value.currencyId)) };
    const smallFee: Operation = {
      ...transfer,
      amount: money('100.001', 'c-eur'),
      transfer: {
        ...transfer.transfer!,
        targetAmount: money('100', 'c-eur'),
        fee: { mode: 'Fixed', value: '0.001', amount: money('0.001', 'c-eur') },
      },
    };
    expect(transferAmountText(smallFee, 'both', rounding)).toBe('100.00 EUR → 100 EUR');
    expect(transferFeeText(smallFee, rounding)).toBe('Комиссия 0.001 EUR');
  });
});
