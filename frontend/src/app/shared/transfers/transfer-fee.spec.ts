import { amountWithExact, computeTransferFee, exactAmountHint } from './transfer-fee';

/** Issue #120: the transfer fee — exact decimal strings, never rounded (ADR-0005). */
describe('transfer fee', () => {
  it('a fixed fee is the entered amount; N = G − F', () => {
    expect(computeTransferFee('100', 'Fixed', '2')).toEqual({ fee: '2', net: '98' });
    expect(computeTransferFee('102', 'Fixed', '2')).toEqual({ fee: '2', net: '100' });
  });

  it('a percent is of the full debit, exactly: 2.5 % of 99.99 = 2.49975, N = 97.49025', () => {
    expect(computeTransferFee('99.99', 'Percent', '2.5')).toEqual({ fee: '2.49975', net: '97.49025' });
    expect(computeTransferFee('100', 'Percent', '2')).toEqual({ fee: '2', net: '98' });
    expect(computeTransferFee('0.01', 'Percent', '33.333')).toEqual({ fee: '0.0033333', net: '0.0066667' });
  });

  it('empty or zero is no fee', () => {
    expect(computeTransferFee('100', 'Fixed', '')).toBeNull();
    expect(computeTransferFee('100', 'Fixed', '0')).toBeNull();
    expect(computeTransferFee('100', 'Percent', '0.00')).toBeNull();
  });

  it('refuses a negative fee, a percent of 100 or more, a fee not less than the debit and a malformed value', () => {
    expect(computeTransferFee('100', 'Fixed', '-1')).toEqual({ error: 'negative' });
    expect(computeTransferFee('100', 'Percent', '100')).toEqual({ error: 'percentTooBig' });
    expect(computeTransferFee('100', 'Percent', '150')).toEqual({ error: 'percentTooBig' });
    expect(computeTransferFee('100', 'Fixed', '100')).toEqual({ error: 'notLessThanAmount' });
    expect(computeTransferFee('100', 'Fixed', '100.01')).toEqual({ error: 'notLessThanAmount' });
    expect(computeTransferFee('100', 'Fixed', '1e2')).toEqual({ error: 'invalid' });
  });

  it('without a valid debit there is nothing to compare a valid fee with', () => {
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
});
