import { ExpenseSplitProposal } from '../../../data-access/operations/operations-api.models';
import { buildSplitView, needsSplit, parseRateInput, SplitViewOptions } from './expense-split';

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

/** 150 EUR, only 100 EUR on account C; the GBP and JPY accounts have money but no rate to EUR. */
function withoutRateProposal(): ExpenseSplitProposal {
  return proposal({
    parts: [proposal().parts[0]],
    uncoveredAmount: money('50.00', 'c-eur'),
    accountsWithoutRate: ['acc-gbp', 'acc-jpy'],
  });
}

const currencyOf: Record<string, string> = { 'acc-gbp': 'c-gbp', 'acc-jpy': 'c-jpy', 'acc-usd': 'c-usd', 'acc-eur': 'c-eur' };

function options(rateInputs: Record<string, string> = {}): SplitViewOptions {
  return {
    rateInputs,
    accountCurrency: (id) => currencyOf[id] ?? null,
    fractionDigits: (currencyId) => (currencyId === 'c-jpy' ? 0 : 2),
  };
}

describe('expense split helpers (ADR-0012 §2)', () => {
  it('parseRateInput accepts a positive decimal with a dot or a comma', () => {
    expect(parseRateInput(' 1,2 ')).toBe('1.2');
    expect(parseRateInput('0.98')).toBe('0.98');
    expect(parseRateInput('0')).toBeNull();
    expect(parseRateInput('-1')).toBeNull();
    expect(parseRateInput('abc')).toBeNull();
    expect(parseRateInput('')).toBeNull();
  });

  it('needsSplit: more than one part or an uncovered rest', () => {
    expect(needsSplit(proposal())).toBe(true);
    expect(needsSplit(proposal({ parts: [proposal().parts[0]] }))).toBe(false);
    expect(needsSplit(proposal({ parts: [proposal().parts[0]], uncoveredAmount: money('5', 'c-eur') }))).toBe(true);
  });

  it('the proposal as it is: unsigned amounts, current rates, no explicit parts', () => {
    const view = buildSplitView(proposal(), options());
    expect(view.rows.map((row) => [row.kind, row.amount, row.rate, row.isManualRate])).toEqual([
      ['operation', '100.00', '1', false],
      ['spill', '55.20', '1.104', false],
    ]);
    expect(view.parts).toBeNull();
    expect(view.valid).toBe(true);
    expect(view.uncovered).toBe('0');
  });

  it('a corrected rate recomputes the part and makes the parts explicit (М7)', () => {
    const view = buildSplitView(proposal(), options({ 'acc-usd': '1,2' }));
    expect(view.rows[1]).toEqual(expect.objectContaining({ amount: '60.00', rate: '1.2', isManualRate: true, rateInput: '1,2' }));
    expect(view.parts).toEqual([{ accountId: 'acc-usd', amount: '60.00', coveredAmount: '50.00' }]);
  });

  it('the current rate typed again is not a manual rate', () => {
    const view = buildSplitView(proposal(), options({ 'acc-usd': '1.1040' }));
    expect(view.rows[1].isManualRate).toBe(false);
    expect(view.parts).toBeNull();
  });

  it('an invalid or cleared rate blocks saving and is not applied (R1)', () => {
    for (const raw of ['abc', '']) {
      const view = buildSplitView(proposal(), options({ 'acc-usd': raw }));
      expect(view.rows[1]).toEqual(expect.objectContaining({ rateInvalid: true, amount: '55.20', rate: '1.104' }));
      expect(view.valid).toBe(false);
    }
  });

  it('accounts without a rate are not needed when the other accounts cover the expense, but the parts are explicit', () => {
    const view = buildSplitView(proposal({ accountsWithoutRate: ['acc-gbp'] }), options());
    expect(view.rows.map((row) => row.kind)).toEqual(['operation', 'spill']);
    expect(view.unneededWithoutRate).toEqual(['acc-gbp']);
    expect(view.parts).toEqual([{ accountId: 'acc-usd', amount: '55.20', coveredAmount: '50.00' }]);
    expect(view.valid).toBe(true);
  });

  it('an account without a rate is offered with an empty rate field that is required while the expense is not covered (UC-12, C3)', () => {
    const view = buildSplitView(withoutRateProposal(), options());
    expect(view.rows.slice(1).map((row) => [row.kind, row.accountId, row.currencyId, row.rateInput, row.rateRequired])).toEqual([
      ['without-rate', 'acc-gbp', 'c-gbp', '', true],
      ['without-rate', 'acc-jpy', 'c-jpy', '', true],
    ]);
    expect(view.valid).toBe(false);
    expect(view.uncovered).toBe('50.00');
    expect(view.parts).toEqual([]);
  });

  it('a typed rate lets that account cover the rest; the other one is no longer required', () => {
    const view = buildSplitView(withoutRateProposal(), options({ 'acc-jpy': '160.5' }));
    const [, gbp, jpy] = view.rows;
    expect(jpy).toEqual(expect.objectContaining({ amount: '8025', coveredAmount: '50.00', rate: '160.5', rateRequired: false }));
    expect(gbp).toEqual(expect.objectContaining({ coveredAmount: '0', amount: '', rateRequired: false }));
    expect(view.uncovered).toBe('0');
    expect(view.valid).toBe(true);
    expect(view.parts).toEqual([{ accountId: 'acc-jpy', amount: '8025', coveredAmount: '50.00' }]);
  });

  it('accounts without a rate take the rest in their order', () => {
    const view = buildSplitView(withoutRateProposal(), options({ 'acc-gbp': '0.86', 'acc-jpy': '160' }));
    expect(view.parts).toEqual([{ accountId: 'acc-gbp', amount: '43.00', coveredAmount: '50.00' }]);
  });

  it('an invalid rate of an account without a rate is pointed out', () => {
    const view = buildSplitView(withoutRateProposal(), options({ 'acc-gbp': 'x' }));
    expect(view.rows[1]).toEqual(expect.objectContaining({ rateInvalid: true, rateRequired: true }));
    expect(view.valid).toBe(false);
  });
});
