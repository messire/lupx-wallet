import { absAmount, divideAmounts, formatRate, multiplyAmounts, multiplyByRate, percentOfAmount } from './rate-math';

describe('rate-math', () => {
  it('multiplies by a rate exactly and rounds half away from zero', () => {
    expect(multiplyByRate('100', '1.0832')).toBe('108.32');
    expect(multiplyByRate('150', '0.92315')).toBe('138.47'); // 138.4725
    expect(multiplyByRate('0.005', '1')).toBe('0.01');
    expect(multiplyByRate('-10', '0.333')).toBe('-3.33');
    expect(multiplyByRate('12345678901234567890.12', '1')).toBe('12345678901234567890.12');
    expect(multiplyByRate('3', '2', 0)).toBe('6');
    expect(multiplyByRate('1.5', '2', 4)).toBe('3.0000');
  });

  it('returns null for an invalid value', () => {
    expect(multiplyByRate('abc', '1')).toBeNull();
    expect(multiplyByRate('1', '')).toBeNull();
  });

  it('divides with the given precision and trims trailing zeros', () => {
    expect(divideAmounts('108.32', '100')).toBe('1.0832');
    expect(divideAmounts('1', '3')).toBe('0.333333');
    expect(divideAmounts('2', '3', 2)).toBe('0.67');
    expect(divideAmounts('10', '2')).toBe('5');
    expect(divideAmounts('1', '0')).toBeNull();
    expect(divideAmounts('x', '1')).toBeNull();
  });

  it('formats a rate with at most six decimals', () => {
    expect(formatRate('1.083200000')).toBe('1.0832');
    expect(formatRate('0.0000001')).toBe('0');
    expect(formatRate('n/a')).toBe('n/a');
  });

  it('takes the absolute value of an amount', () => {
    expect(absAmount('-12.5')).toBe('12.5');
    expect(absAmount('3')).toBe('3');
  });

  it('multiplyByRate is exact and rounds half away from zero (the expense split preview, М7)', () => {
    expect(multiplyByRate('50.00', '1.104', 2)).toBe('55.20');
    expect(multiplyByRate('0.5', '0.05', 2)).toBe('0.03');
    expect(multiplyByRate('-0.5', '0.05', 2)).toBe('-0.03');
    expect(multiplyByRate('3', '2', 2)).toBe('6.00');
    expect(multiplyByRate('0.1', '0.2', 0)).toBe('0');
    expect(multiplyByRate('12345678901234567890.12', '1.000001', 4)).toBe('12345691246913469124.6879');
  });

  it('absAmount drops the sign only', () => {
    expect(absAmount('-55.20')).toBe('55.20');
    expect(absAmount(' 10 ')).toBe('10');
  });

  it('multiplies two amounts exactly, never rounded (issue #120)', () => {
    expect(multiplyAmounts('99.99', '0.025')).toBe('2.49975');
    expect(multiplyAmounts('97.49025', '1.1')).toBe('107.239275');
    expect(multiplyAmounts('-2', '1.50')).toBe('-3');
    expect(multiplyAmounts('x', '1')).toBeNull();
  });

  it('takes a percent of an amount exactly (issue #120)', () => {
    expect(percentOfAmount('99.99', '2.5')).toBe('2.49975');
    expect(percentOfAmount('100', '2')).toBe('2');
    expect(percentOfAmount('0.01', '33.333')).toBe('0.0033333');
    expect(percentOfAmount('100', 'abc')).toBeNull();
  });
});
