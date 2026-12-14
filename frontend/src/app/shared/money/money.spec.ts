import { FormControl } from '@angular/forms';
import {
  addAmounts,
  amountValidator,
  compareAmounts,
  evaluateAmountExpression,
  formatAmount,
  formatMoney,
  isAmountExpression,
  isPositiveAmount,
  isValidAmount,
  isZeroAmount,
  nonNegativeAmountValidator,
  parseAmountInput,
  positiveAmountValidator,
  ratioToPercent,
  roundAmount,
  roundToCurrency,
  subtractAmounts,
  trimFractionZeros,
} from './money';

describe('addAmounts', () => {
  it('adds exactly, keeping the larger scale', () => {
    expect(addAmounts('0.1', '0.2')).toBe('0.3');
    expect(addAmounts('100', '-0.50')).toBe('99.50');
    expect(addAmounts('-1', '-1')).toBe('-2');
  });
});

describe('compareAmounts', () => {
  it('compares exactly, independent of the number of decimal digits', () => {
    expect(compareAmounts('100', '100.00')).toBe(0);
    expect(compareAmounts('99.99', '100')).toBe(-1);
    expect(compareAmounts('100.01', '100')).toBe(1);
    expect(compareAmounts('-1', '0')).toBe(-1);
    expect(compareAmounts('12345678901234567890.000000000000000002', '12345678901234567890.000000000000000001')).toBe(1);
  });

  it('isPositiveAmount rejects zero, negatives and garbage', () => {
    expect(isPositiveAmount('0.01')).toBe(true);
    expect(isPositiveAmount('0.00')).toBe(false);
    expect(isPositiveAmount('-5')).toBe(false);
    expect(isPositiveAmount('abc')).toBe(false);
  });
});

describe('positiveAmountValidator / nonNegativeAmountValidator', () => {
  it('positive: rejects zero and negatives, ignores empty and malformed values', () => {
    expect(positiveAmountValidator(new FormControl('10'))).toBeNull();
    expect(positiveAmountValidator(new FormControl('0.00'))).toEqual({ positiveAmount: true });
    expect(positiveAmountValidator(new FormControl('-1'))).toEqual({ positiveAmount: true });
    expect(positiveAmountValidator(new FormControl(''))).toBeNull();
    expect(positiveAmountValidator(new FormControl('abc'))).toBeNull();
  });

  it('non-negative: allows zero, rejects negatives', () => {
    expect(nonNegativeAmountValidator(new FormControl('0'))).toBeNull();
    expect(nonNegativeAmountValidator(new FormControl('-0.01'))).toEqual({ negativeAmount: true });
  });
});

describe('ratioToPercent', () => {
  it('turns a decimal ratio into a whole percentage rounded down', () => {
    expect(ratioToPercent('0')).toBe('0');
    expect(ratioToPercent('0.355')).toBe('35');
    expect(ratioToPercent('0.5')).toBe('50');
    expect(ratioToPercent('1')).toBe('100');
    expect(ratioToPercent('1.2')).toBe('120');
    expect(ratioToPercent('0.0099')).toBe('0');
  });

  it('returns "0" for invalid or negative input', () => {
    expect(ratioToPercent('-0.5')).toBe('0');
    expect(ratioToPercent('n/a')).toBe('0');
  });
});

describe('isValidAmount', () => {
  it('accepts a plain integer', () => {
    expect(isValidAmount('100')).toBe(true);
  });

  it('accepts a decimal amount', () => {
    expect(isValidAmount('100.50')).toBe(true);
  });

  it('accepts a negative amount', () => {
    expect(isValidAmount('-42.5')).toBe(true);
  });

  it('accepts arbitrary decimal precision without limit (ADR-0005)', () => {
    expect(isValidAmount('0.123456789012345678')).toBe(true);
  });

  it('accepts surrounding whitespace by trimming', () => {
    expect(isValidAmount('  100.50  ')).toBe(true);
  });

  it('rejects an empty string', () => {
    expect(isValidAmount('')).toBe(false);
  });

  it('rejects a comma as decimal separator', () => {
    expect(isValidAmount('100,50')).toBe(false);
  });

  it('rejects a trailing decimal point with no digits', () => {
    expect(isValidAmount('100.')).toBe(false);
  });

  it('rejects a leading decimal point with no integer part', () => {
    expect(isValidAmount('.50')).toBe(false);
  });

  it('rejects non-numeric input', () => {
    expect(isValidAmount('abc')).toBe(false);
  });

  it('rejects a double negative sign', () => {
    expect(isValidAmount('--5')).toBe(false);
  });

  it('rejects a plus sign', () => {
    expect(isValidAmount('+5')).toBe(false);
  });
});

describe('parseAmountInput', () => {
  it('returns the trimmed value unchanged when already valid', () => {
    expect(parseAmountInput('  100.50  ')).toBe('100.50');
  });

  it('normalizes a comma decimal separator to a dot', () => {
    expect(parseAmountInput('100,50')).toBe('100.50');
  });

  it('preserves arbitrary precision without rounding (ADR-0005)', () => {
    expect(parseAmountInput('0,123456789012345678')).toBe('0.123456789012345678');
  });

  it('preserves the negative sign', () => {
    expect(parseAmountInput('-42,5')).toBe('-42.5');
  });

  it('returns null for an empty string', () => {
    expect(parseAmountInput('')).toBeNull();
  });

  it('returns null for input that is still invalid after normalization', () => {
    expect(parseAmountInput('abc')).toBeNull();
  });

  it('returns null when there is more than one comma/decimal separator', () => {
    expect(parseAmountInput('1,2,3')).toBeNull();
    expect(parseAmountInput('1.2,3')).toBeNull();
    expect(parseAmountInput('1,000.50')).toBeNull();
  });

  it('treats a comma and a dot alike', () => {
    expect(parseAmountInput('1,5')).toBe(parseAmountInput('1.5'));
  });

  it('evaluates an arithmetic expression (ADR-0005, «Ввод суммы»)', () => {
    expect(parseAmountInput('110 + 34')).toBe('144');
    expect(parseAmountInput('1,5+2.5')).toBe('4');
  });

  it('keeps a plain number as typed, trailing zeros included', () => {
    expect(parseAmountInput('100.50')).toBe('100.50');
    expect(parseAmountInput('007')).toBe('007');
  });

  it('returns null for a malformed expression or a division by zero', () => {
    expect(parseAmountInput('110 +')).toBeNull();
    expect(parseAmountInput('1/0')).toBeNull();
  });
});

describe('evaluateAmountExpression', () => {
  const cases: [string, string][] = [
    // The owner's examples.
    ['110 + 34', '144'],
    ['219 - 73', '146'],
    ['20*5', '100'],
    ['(100-55)/9', '5'],
    // Decimal separators: a comma and a dot alike, mixed in one expression.
    ['1,5+2.5', '4'],
    ['0,1 + 0,2', '0.3'],
    ['10,25 * 2', '20.5'],
    // Precedence and associativity.
    ['2+3*4', '14'],
    ['2*3+4', '10'],
    ['100-10-5', '85'],
    ['100/10/5', '2'],
    ['10-2*3+8/4', '6'],
    // Parentheses, nested.
    ['(2+3)*4', '20'],
    ['((1+2)*(3+4))', '21'],
    ['(((10)))', '10'],
    ['2*(3+(4-1)*2)/3', '6'],
    // A unary minus.
    ['-5+10', '5'],
    ['(-5+10)', '5'],
    ['10*-2', '-20'],
    ['5--3', '8'],
    ['-(2+3)', '-5'],
    ['-(-5)', '5'],
    ['3-5', '-2'],
    // Spaces anywhere between tokens.
    ['  ( 100 - 55 ) / 9  ', '5'],
    ['1 + 2 * 3', '7'],
    // A finite decimal result is exact, without trailing zeros.
    ['1/8', '0.125'],
    ['1/4', '0.25'],
    ['1,50*2', '3'],
    ['0.001/2', '0.0005'],
    ['1/1024', '0.0009765625'],
    // An infinite one is rounded half away from zero to 2 digits.
    ['100/3', '33.33'],
    ['2/3', '0.67'],
    ['1/6', '0.17'],
    ['-2/3', '-0.67'],
    ['29.99/3', '10'],
    ['0.01/3', '0'],
    ['-0.01/3', '0'],
    // A plain number is a valid expression too.
    ['42', '42'],
    ['-42.50', '-42.5'],
    ['0', '0'],
    // Huge numbers stay exact (no `number`).
    ['99999999999999999999 + 1', '100000000000000000000'],
    ['123456789012345678.123456789 * 1000', '123456789012345678123.456789'],
    ['0.1 + 0.2 - 0.3', '0'],
    ['12345678901234567890 / 10', '1234567890123456789'],
  ];

  for (const [expression, result] of cases) {
    it(`evaluates "${expression}" to ${result}`, () => {
      expect(evaluateAmountExpression(expression)).toBe(result);
    });
  }

  const invalid = ['', '   ', 'abc', '1/0', '5/(2-2)', '0/0', '1+', '*2', '2**3', '(1+2', '1+2)', '()', '--5', '+5', '1 2', '1 000',
    '1,2,3', '1.', '.5', '1e3', '2^3', '5%', '1,5.5', '1/(3-3)*0', '12abc'];
  for (const expression of invalid) {
    it(`rejects "${expression}"`, () => {
      expect(evaluateAmountExpression(expression)).toBeNull();
    });
  }

  it('rejects a pathological nesting instead of throwing', () => {
    expect(evaluateAmountExpression('('.repeat(100_000) + '1' + ')'.repeat(100_000))).toBeNull();
  });
});

describe('isAmountExpression', () => {
  it('is true for an operator or a parenthesis', () => {
    for (const text of ['1+2', '5-3', '2*3', '6/2', '(5)', '-5+10', '- 5 - 1']) {
      expect(isAmountExpression(text), text).toBe(true);
    }
  });

  it('is false for a plain number, a single leading minus included', () => {
    for (const text of ['', '12', '1,5', '-42.5', ' -7 ', 'abc']) {
      expect(isAmountExpression(text), text).toBe(false);
    }
  });
});

describe('amountValidator', () => {
  function control(value: unknown) {
    return { value } as any;
  }

  it('returns null (valid) for an empty value — required is a separate validator', () => {
    expect(amountValidator(control(''))).toBeNull();
    expect(amountValidator(control(null))).toBeNull();
    expect(amountValidator(control(undefined))).toBeNull();
  });

  it('returns null (valid) for a well-formed amount string', () => {
    expect(amountValidator(control('100.50'))).toBeNull();
  });

  it('returns an amount validation error for a malformed amount string', () => {
    expect(amountValidator(control('100,50'))).toEqual({ amount: true });
  });

  it('coerces a non-string control value to string before validating', () => {
    expect(amountValidator(control(100))).toBeNull();
  });
});

// formatAmount separates thousands with a non-breaking space (U+00A0), not a regular one.
const NBSP = ' ';

describe('formatAmount', () => {
  it('adds thousands separators to the integer part', () => {
    expect(formatAmount('1000000')).toBe(`1${NBSP}000${NBSP}000`);
  });

  it('keeps the decimal part untouched without a currency code (no rounding)', () => {
    expect(formatAmount('1000000.123456789012345678')).toBe(`1${NBSP}000${NBSP}000.123456789012345678`);
  });

  it('formats a negative amount, keeping the sign before the separators', () => {
    expect(formatAmount('-1000000.5')).toBe(`-1${NBSP}000${NBSP}000.5`);
  });

  it('does not add separators for amounts under 1000', () => {
    expect(formatAmount('999')).toBe('999');
  });

  it('formats zero as-is', () => {
    expect(formatAmount('0')).toBe('0');
  });

  it('does not add a trailing dot for integer amounts', () => {
    expect(formatAmount('1000')).toBe(`1${NBSP}000`);
  });

  it('rounds to the minor unit of the given currency for display (ADR-0012 М19)', () => {
    expect(formatAmount('1234.5678', 'EUR')).toBe(`1${NBSP}234.57`);
    expect(formatAmount('1234.5', 'JPY')).toBe(`1${NBSP}235`);
    expect(formatAmount('-999.9996', 'KWD')).toBe(`-1${NBSP}000.000`);
  });

  it('does not pad an amount that has fewer decimals than the currency', () => {
    expect(formatAmount('108.3', 'EUR')).toBe('108.3');
    expect(formatAmount('100', 'USD')).toBe('100');
  });
});

describe('roundAmount', () => {
  it('rounds half away from zero on the decimal string', () => {
    expect(roundAmount('1.005', 2)).toBe('1.01');
    expect(roundAmount('1.004999', 2)).toBe('1.00');
    expect(roundAmount('-1.005', 2)).toBe('-1.01');
    expect(roundAmount('-1.0049', 2)).toBe('-1.00');
  });

  it('carries into the integer part without losing precision', () => {
    expect(roundAmount('99999999999999999999.995', 2)).toBe('100000000000000000000.00');
    expect(roundAmount('0.5', 0)).toBe('1');
    expect(roundAmount('-0.5', 0)).toBe('-1');
  });

  it('drops the minus of a value that rounds to zero', () => {
    expect(roundAmount('-0.004', 2)).toBe('0.00');
    expect(roundAmount('-0.4', 0)).toBe('0');
  });

  it('returns an amount with no more decimals than asked unchanged, and an invalid string as-is', () => {
    expect(roundAmount('12.5', 2)).toBe('12.5');
    expect(roundAmount('12', 2)).toBe('12');
    expect(roundAmount('abc', 2)).toBe('abc');
  });
});

describe('roundToCurrency', () => {
  it('uses the ISO 4217 minor unit of the currency, two digits for an unknown code', () => {
    expect(roundToCurrency('108.3249999', 'EUR')).toBe('108.32');
    expect(roundToCurrency('1499.5', 'JPY')).toBe('1500');
    expect(roundToCurrency('1.23456', 'KWD')).toBe('1.235');
    expect(roundToCurrency('1.23456', null)).toBe('1.23');
  });
});

describe('formatMoney', () => {
  it('formats the amount alone when no currency code is provided', () => {
    expect(formatMoney({ amount: '1000.50', currencyId: 'cur-1' })).toBe(`1${NBSP}000.50`);
  });

  it('appends the currency code when provided', () => {
    expect(formatMoney({ amount: '1000.50', currencyId: 'cur-1' }, 'USD')).toBe(`1${NBSP}000.50 USD`);
  });

  it('rounds a converted amount to the currency for display, the stored value is untouched', () => {
    const money = { amount: '108.3249999', currencyId: 'cur-1' };
    expect(formatMoney(money, 'EUR')).toBe('108.32 EUR');
    expect(money.amount).toBe('108.3249999');
  });

  it("rounds by the money's own currency code when no code is passed", () => {
    expect(formatMoney({ amount: '1499.5', currencyId: 'cur-1', currencyCode: 'JPY' })).toBe(`1${NBSP}500`);
  });
});

describe('isZeroAmount', () => {
  it('recognises zero in every written form', () => {
    for (const amount of ['0', '0.00', '-0', '-0.000', '000.0']) {
      expect(isZeroAmount(amount), amount).toBe(true);
    }
  });

  it('rejects non-zero and malformed amounts', () => {
    for (const amount of ['0.01', '-0.01', '10', '', 'abc', '0.']) {
      expect(isZeroAmount(amount), amount).toBe(false);
    }
  });
});

describe('subtractAmounts', () => {
  it('subtracts with the larger number of decimal digits kept', () => {
    expect(subtractAmounts('350.00', '50')).toBe('300.00');
    expect(subtractAmounts('100', '0.5')).toBe('99.5');
    expect(subtractAmounts('0.30', '0.1')).toBe('0.20');
  });

  it('handles negative operands and negative results', () => {
    expect(subtractAmounts('100', '-50.00')).toBe('150.00');
    expect(subtractAmounts('-100.00', '50')).toBe('-150.00');
    expect(subtractAmounts('10', '350.5')).toBe('-340.5');
    expect(subtractAmounts('0.5', '0.75')).toBe('-0.25');
  });

  it('returns a plain zero without a sign when the operands are equal', () => {
    expect(subtractAmounts('5.00', '5')).toBe('0.00');
    expect(subtractAmounts('-5', '-5')).toBe('0');
  });

  it('is exact where a double would lose precision', () => {
    expect(subtractAmounts('0.3', '0.1')).toBe('0.2');
    expect(subtractAmounts('12345678901234567890.123456789012345678', '0.000000000000000001')).toBe(
      '12345678901234567890.123456789012345677',
    );
  });

  it('keeps leading zeros of the fraction', () => {
    expect(subtractAmounts('1', '0.995')).toBe('0.005');
  });
});

describe('trimFractionZeros', () => {
  it('drops padding zeros beyond two digits, never rounds', () => {
    expect(trimFractionZeros('0.00000')).toBe('0.00');
    expect(trimFractionZeros('12.500')).toBe('12.50');
    expect(trimFractionZeros('396.26797100000000000000000000')).toBe('396.267971');
    expect(trimFractionZeros('-1.234500')).toBe('-1.2345');
    expect(trimFractionZeros('5.1')).toBe('5.1');
    expect(trimFractionZeros('100')).toBe('100');
    expect(trimFractionZeros('12.000', 0)).toBe('12');
  });
});
