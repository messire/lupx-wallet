import { meterWidth, percentOf } from './percent';

/** Shared progress percentages of budgets (03 §3.3), repayments (03 §3.4) and the Dashboard (D07, D08). */
describe('percent', () => {
  it('computes an exact whole percent of the limit, rounded down', () => {
    expect(percentOf('50', '200')).toBe('25');
    expect(percentOf('199.99', '200.00')).toBe('99');
    expect(percentOf('300', '200')).toBe('150');
    expect(percentOf('0', '10')).toBe('0');
    expect(percentOf('250.50', '1000')).toBe('25');
    expect(percentOf('1000', '1000.00')).toBe('100');
    expect(percentOf('0.1', '0.3')).toBe('33');
    expect(percentOf('99999999999999999999.99', '99999999999999999999.99')).toBe('100');
  });

  it('has no percentage for a zero, negative or invalid whole', () => {
    expect(percentOf('10', '0')).toBeNull();
    expect(percentOf('10', '0.00')).toBeNull();
    expect(percentOf('10', '-5')).toBeNull();
    expect(percentOf('x', '10')).toBeNull();
  });

  it('clamps the bar width but not the text', () => {
    const percent = percentOf('4800', '4000');
    expect(percent).toBe('120');
    expect(meterWidth(percent)).toBe(100);
    expect(meterWidth('42')).toBe(42);
    expect(meterWidth(null)).toBe(0);
    expect(meterWidth(percentOf('-10', '100'))).toBe(0);
  });
});
