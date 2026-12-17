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

  // Issue #120: the server recognizes the prefill rounded to these digits (CurrencyMinorUnits, CurrencyMinorUnitsTests —
  // the same list): a difference here would mark an ordinary prefill as a manual rate.
  it('matches the server table of minor units for the rate currencies and the 0/3-digit ones', () => {
    const table: Record<string, number> = {
      AUD: 2, BGN: 2, BRL: 2, CAD: 2, CHF: 2, CNY: 2, CZK: 2, DKK: 2, EUR: 2, GBP: 2, HKD: 2, HUF: 0, IDR: 0, ILS: 2, INR: 2,
      ISK: 0, JPY: 0, KRW: 0, MXN: 2, MYR: 2, NOK: 2, NZD: 2, PHP: 2, PLN: 2, RON: 2, SEK: 2, SGD: 2, THB: 2, TRY: 2, USD: 2,
      ZAR: 2, KWD: 3, BHD: 3, JOD: 3, OMR: 3, TND: 3, CLP: 0, VND: 0, IQD: 0, COP: 0, LYD: 3, CLF: 4,
    };
    const actual = Object.fromEntries(Object.keys(table).map((code) => [code, currencyFractionDigits(code)]));
    expect(actual).toEqual(table);
  });
});
