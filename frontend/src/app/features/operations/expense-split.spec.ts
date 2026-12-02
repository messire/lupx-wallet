import { ExpenseSplitProposal } from '../../data-access/operations/operations-api.models';
import { absAmount, explicitParts, multiplyAmounts, needsSplit, parseRateInput, previewRows } from './expense-split';

const money = (amount: string, currencyId: string) => ({ amount, currencyId });

/** 150 EUR: 100 EUR from the EUR account (C), 50 EUR covered by the USD account at 1.104 USD per EUR. */
function proposal(overrides: Partial<ExpenseSplitProposal> = {}): ExpenseSplitProposal {
  return {
    walletId: 'w-1',
    amount: money('150.00', 'c-eur'),
    parts: [
      { accountId: 'acc-eur', currencyId: 'c-eur', amount: money('-100.00', 'c-eur'), coveredAmount: money('100.00', 'c-eur'), rate: '1', free: money('100.00', 'c-eur') },
      { accountId: 'acc-usd', currencyId: 'c-usd', amount: money('-55.20', 'c-usd'), coveredAmount: money('50.00', 'c-eur'), rate: '1.104', free: money('500.00', 'c-usd') },
    ],
    uncoveredAmount: money('0', 'c-eur'),
    accountsWithoutRate: [],
    ratesAsOfDate: '2026-11-30',
    ...overrides,
  };
}

describe('expense split helpers (ADR-0012 §2)', () => {
  it('absAmount drops the sign only', () => {
    expect(absAmount('-55.20')).toBe('55.20');
    expect(absAmount(' 10 ')).toBe('10');
  });

  it('multiplyAmounts is exact and rounds half away from zero', () => {
    expect(multiplyAmounts('50.00', '1.104', 2)).toBe('55.20');
    expect(multiplyAmounts('0.5', '0.05', 2)).toBe('0.03');
    expect(multiplyAmounts('-0.5', '0.05', 2)).toBe('-0.03');
    expect(multiplyAmounts('3', '2', 2)).toBe('6.00');
    expect(multiplyAmounts('0.1', '0.2', 0)).toBe('0');
    expect(multiplyAmounts('12345678901234567890.12', '1.000001', 4)).toBe('12345691246913469124.6879');
  });

  it('parseRateInput accepts a positive decimal with a dot or a comma', () => {
    expect(parseRateInput(' 1,2 ')).toBe('1.2');
    expect(parseRateInput('0.98')).toBe('0.98');
    expect(parseRateInput('0')).toBeNull();
    expect(parseRateInput('-1')).toBeNull();
    expect(parseRateInput('abc')).toBeNull();
    expect(parseRateInput('')).toBeNull();
  });

  it('previewRows keeps the proposal as is without a corrected rate', () => {
    const rows = previewRows(proposal(), {});
    expect(rows.map((row) => [row.accountId, row.amount, row.rate, row.isManualRate, row.isOperationAccount])).toEqual([
      ['acc-eur', '100.00', '1', false, true],
      ['acc-usd', '55.20', '1.104', false, false],
    ]);
  });

  it('previewRows recomputes the written-off amount at a corrected rate; account C keeps its rate', () => {
    const rows = previewRows(proposal(), { 'acc-usd': '1.2', 'acc-eur': '5' });
    expect(rows[0]).toEqual(expect.objectContaining({ rate: '1', isManualRate: false, amount: '100.00' }));
    expect(rows[1]).toEqual(expect.objectContaining({ rate: '1.2', proposedRate: '1.104', isManualRate: true, amount: '60.00' }));
  });

  it('a rate equal to the proposed one is not manual', () => {
    expect(previewRows(proposal(), { 'acc-usd': '1.104' })[1].isManualRate).toBe(false);
  });

  it('needsSplit: several parts or an uncovered rest', () => {
    expect(needsSplit(proposal())).toBe(true);
    const single = proposal({ parts: [proposal().parts[0]] });
    expect(needsSplit(single)).toBe(false);
    expect(needsSplit({ ...single, uncoveredAmount: money('5.00', 'c-eur') })).toBe(true);
  });

  it('explicitParts: none when nothing was corrected, so the server splits by the same policy', () => {
    const p = proposal();
    expect(explicitParts(p, previewRows(p, {}))).toBeUndefined();
  });

  it('explicitParts: the parts other than account C after a corrected rate (М7)', () => {
    const p = proposal();
    expect(explicitParts(p, previewRows(p, { 'acc-usd': '1.2' }))).toEqual([{ accountId: 'acc-usd', amount: '60.00', coveredAmount: '50.00' }]);
  });

  it('explicitParts: the proposal as is when an account has no rate (otherwise 400 rate-required)', () => {
    const p = proposal({ accountsWithoutRate: ['acc-gel'] });
    expect(explicitParts(p, previewRows(p, {}))).toEqual([{ accountId: 'acc-usd', amount: '55.20', coveredAmount: '50.00' }]);
  });
});
