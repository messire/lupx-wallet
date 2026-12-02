import { currencyFractionDigits } from './currency-precision';

describe('currencyFractionDigits', () => {
  it('takes the ISO 4217 minor unit of the currency', () => {
    expect(currencyFractionDigits('EUR')).toBe(2);
    expect(currencyFractionDigits('JPY')).toBe(0);
    expect(currencyFractionDigits('KWD')).toBe(3);
    expect(currencyFractionDigits('usd')).toBe(2);
  });

  it('falls back to two digits for a missing or malformed code', () => {
    expect(currencyFractionDigits('')).toBe(2);
    expect(currencyFractionDigits(null)).toBe(2);
    expect(currencyFractionDigits('BITCOIN')).toBe(2);
  });
});
