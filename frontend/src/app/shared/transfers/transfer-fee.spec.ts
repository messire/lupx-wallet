import { amountWithExact, computeTransferFee, exactAmountHint, exactAmountTitle, feeAmountText } from './transfer-fee';

/** Issue #120: the transfer fee — exact decimal strings, never rounded (ADR-0005). */
describe('transfer fee', () => {
  it('a fixed fee is the entered amount, charged on top: G = N + F (100 + 5 = 105)', () => {
    expect(computeTransferFee('100', 'Fixed', '5')).toEqual({ fee: '5', debit: '105' });
    expect(computeTransferFee('100', 'Fixed', '2')).toEqual({ fee: '2', debit: '102' });
    expect(computeTransferFee('1', 'Fixed', '5')).toEqual({ fee: '5', debit: '6' });
  });

  it('a percent is of the transfer amount, exactly: 2.5 % of 99.99 = 2.49975, G = 102.48975', () => {
    expect(computeTransferFee('99.99', 'Percent', '2.5')).toEqual({ fee: '2.49975', debit: '102.48975' });
    expect(computeTransferFee('100', 'Percent', '2')).toEqual({ fee: '2', debit: '102' });
    expect(computeTransferFee('0.01', 'Percent', '33.333')).toEqual({ fee: '0.0033333', debit: '0.0133333' });
  });

  it('empty or zero is no fee', () => {
    expect(computeTransferFee('100', 'Fixed', '')).toBeNull();
    expect(computeTransferFee('100', 'Fixed', '0')).toBeNull();
    expect(computeTransferFee('100', 'Percent', '0.00')).toBeNull();
  });

  it('refuses a negative fee, a percent of 100 or more and a malformed value', () => {
    expect(computeTransferFee('100', 'Fixed', '-1')).toEqual({ error: 'negative' });
    expect(computeTransferFee('100', 'Percent', '100')).toEqual({ error: 'percentTooBig' });
    expect(computeTransferFee('100', 'Percent', '150')).toEqual({ error: 'percentTooBig' });
    expect(computeTransferFee('100', 'Fixed', '1e2')).toEqual({ error: 'invalid' });
  });

  it('without a valid transfer amount there is nothing to compute a valid fee from', () => {
    expect(computeTransferFee('', 'Fixed', '2')).toBeNull();
    expect(computeTransferFee('0', 'Percent', '2')).toBeNull();
  });

  it('shows the exact value only when rounding to the currency hides digits', () => {
    expect(exactAmountHint('2.49975', 'EUR')).toBe('2.49975');
    expect(exactAmountHint('2.5', 'EUR')).toBeNull();
    expect(exactAmountHint('15732.5', 'JPY')).toBe('15\u00a0732.5');
    expect(exactAmountHint('1.234', 'KWD')).toBeNull();
    expect(amountWithExact('2.49975', 'EUR')).toBe('2.50 EUR (точно 2.49975)');
    expect(amountWithExact('98', 'EUR')).toBe('98 EUR');
  });

  it('cuts a long exact value inline and keeps the full one for a tooltip (review #120 R-120-3)', () => {
    expect(amountWithExact('108.30911479856281094594726335', 'USD')).toBe('108.31 USD (точно 108.30911479…)');
    expect(exactAmountTitle('108.30911479856281094594726335', 'USD')).toBe('Точно: 108.30911479856281094594726335 USD');
    expect(exactAmountTitle('2.49975', 'EUR')).toBeNull();
    expect(exactAmountTitle('2.5', 'EUR')).toBeNull();
  });

  it('a non-zero fee that rounds to zero is shown exactly, others as rounded (review #120 N4)', () => {
    expect(feeAmountText('0.001', 'EUR', '0.00 EUR')).toBe('0.001 EUR');
    expect(feeAmountText('2.49975', 'EUR', '2.50 EUR')).toBe('2.50 EUR');
    expect(feeAmountText('0.4', 'JPY', '0 JPY')).toBe('0.4 JPY');
  });
});
