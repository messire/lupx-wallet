import { meterWidth, percentOf } from './budgeting.models';

describe('budgeting.models', () => {
  it('computes an exact whole percent of the limit, rounded down', () => {
    expect(percentOf('50', '200')).toBe('25');
    expect(percentOf('199.99', '200.00')).toBe('99');
    expect(percentOf('300', '200')).toBe('150');
    expect(percentOf('0', '10')).toBe('0');
  });

  it('has no percentage for a zero, negative or invalid limit', () => {
    expect(percentOf('10', '0')).toBeNull();
    expect(percentOf('10', '0.00')).toBeNull();
    expect(percentOf('10', '-5')).toBeNull();
    expect(percentOf('x', '10')).toBeNull();
  });

  it('clamps the bar width but not the text', () => {
    expect(meterWidth('150')).toBe(100);
    expect(meterWidth('42')).toBe(42);
    expect(meterWidth(null)).toBe(0);
  });
});
