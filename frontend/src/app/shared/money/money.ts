import { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';
import { currencyFractionDigits } from './currency-precision';

/**
 * Money (docs/api/openapi.yaml, Money schema) — ADR-0005: a monetary amount is
 * transferred as a string with a dot as the decimal separator, arbitrary precision.
 *
 * IMPORTANT: the amount must never be converted to a JS `number`, neither for
 * calculations nor for display — this can silently lose precision for amounts
 * with many decimal digits. The only operations allowed on `amount` in this file
 * are string-based (format validation, parsing user input, display formatting) or exact
 * `BigInt` arithmetic (the decimal sum/difference, the user's amount expressions).
 */
export interface Money {
  amount: string;
  currencyId: string;
  /** Read-only code of the currency, filled by the server where available (openapi.yaml Money.currencyCode). */
  currencyCode?: string;
}

const AMOUNT_PATTERN = /^-?\d+(\.\d+)?$/;

/** True if the string is a valid monetary amount in the contract format (ADR-0005). */
export function isValidAmount(value: string): boolean {
  return AMOUNT_PATTERN.test(value.trim());
}

/** A plain number as typed by the user: an optional leading minus, digits, at most one `.` or `,` decimal separator. */
const PLAIN_AMOUNT_INPUT_PATTERN = /^-?\d+([.,]\d+)?$/;

/**
 * Normalizes user amount input (ADR-0005, «Ввод суммы»): a plain number keeps its digits as typed, a comma and a dot
 * are both the decimal separator ("1,5" → "1.5"); an arithmetic expression is evaluated exactly
 * ({@link evaluateAmountExpression}, "110 + 34" → "144"). Returns `null` if the input is neither.
 */
export function parseAmountInput(raw: string): string | null {
  const trimmed = raw.trim();
  if (PLAIN_AMOUNT_INPUT_PATTERN.test(trimmed)) {
    return trimmed.replace(',', '.');
  }
  return evaluateAmountExpression(trimmed);
}

/**
 * True if the input is an arithmetic expression (an operator or a parenthesis besides a single leading minus), so the
 * amount field shows its result instead of the text once the user leaves it.
 */
export function isAmountExpression(raw: string): boolean {
  return /[-+*/()]/.test(raw.trim().replace(/^-/, ''));
}

/** Decimal digits kept when an expression's exact result has no finite decimal expansion (100/3 → "33.33"). */
export const AMOUNT_EXPRESSION_FRACTION_DIGITS = 2;

/**
 * Evaluates an arithmetic expression typed into an amount field (ADR-0005, «Ввод суммы»): numbers with `.` or `,` as
 * the decimal separator, `+ - * /`, parentheses, a unary minus, spaces anywhere between tokens. The arithmetic is exact,
 * on `BigInt` fractions — never through `number`. A result with a finite decimal expansion is returned exactly (no
 * trailing zeros: "1.50*2" → "3"); an infinite one is rounded half away from zero to
 * {@link AMOUNT_EXPRESSION_FRACTION_DIGITS} digits ("100/3" → "33.33", "2/3" → "0.67"). Returns `null` for a malformed
 * expression or a division by zero.
 */
export function evaluateAmountExpression(raw: string): string | null {
  const tokens = tokenizeExpression(raw);
  if (!tokens || tokens.length === 0) {
    return null;
  }
  try {
    const parser = new ExpressionParser(tokens);
    const value = parser.parseExpression();
    if (!value || !parser.atEnd()) {
      return null;
    }
    return formatFraction(value);
  } catch {
    // A pathological nesting depth (stack overflow) is just an invalid amount.
    return null;
  }
}

type ExpressionToken = { kind: 'number'; value: Fraction } | { kind: 'operator'; value: '+' | '-' | '*' | '/' | '(' | ')' };

/** An exact rational number: `numerator / denominator`, the denominator always positive. */
interface Fraction {
  numerator: bigint;
  denominator: bigint;
}

function tokenizeExpression(raw: string): ExpressionToken[] | null {
  const tokens: ExpressionToken[] = [];
  const pattern = /\s*(?:(\d+(?:[.,]\d+)?)|([-+*/()]))/y;
  const text = raw.trim();
  let index = 0;
  while (index < text.length) {
    pattern.lastIndex = index;
    const match = pattern.exec(text);
    if (!match) {
      return null;
    }
    if (match[1] !== undefined) {
      const [integerPart, decimalPart = ''] = match[1].split(/[.,]/);
      tokens.push({
        kind: 'number',
        value: { numerator: BigInt(integerPart + decimalPart), denominator: 10n ** BigInt(decimalPart.length) },
      });
    } else {
      tokens.push({ kind: 'operator', value: match[2] as '+' | '-' | '*' | '/' | '(' | ')' });
    }
    index = pattern.lastIndex;
  }
  return tokens;
}

/**
 * Recursive descent: expression := term (('+' | '-') term)*; term := factor (('*' | '/') factor)*;
 * factor := '-'? primary; primary := number | '(' expression ')'. A unary minus is not repeated ("--5" is invalid,
 * "5--3" is 5 − (−3), "-(-5)" is 5). Every method returns `null` on a syntax error or a division by zero.
 */
class ExpressionParser {
  private position = 0;

  constructor(private readonly tokens: ExpressionToken[]) {}

  atEnd(): boolean {
    return this.position === this.tokens.length;
  }

  parseExpression(): Fraction | null {
    let left = this.parseTerm();
    while (left && (this.peekOperator('+') || this.peekOperator('-'))) {
      const operator = this.next().value;
      const right = this.parseTerm();
      left = right ? (operator === '+' ? addFractions(left, right) : addFractions(left, negateFraction(right))) : null;
    }
    return left;
  }

  private parseTerm(): Fraction | null {
    let left = this.parseFactor();
    while (left && (this.peekOperator('*') || this.peekOperator('/'))) {
      const operator = this.next().value;
      const right = this.parseFactor();
      left = right ? (operator === '*' ? multiplyFractions(left, right) : divideFractions(left, right)) : null;
    }
    return left;
  }

  private parseFactor(): Fraction | null {
    if (this.peekOperator('-')) {
      this.position++;
      const operand = this.parsePrimary();
      return operand ? negateFraction(operand) : null;
    }
    return this.parsePrimary();
  }

  private parsePrimary(): Fraction | null {
    const token = this.tokens[this.position];
    if (!token) {
      return null;
    }
    if (token.kind === 'number') {
      this.position++;
      return token.value;
    }
    if (token.value === '(') {
      this.position++;
      const inner = this.parseExpression();
      if (!inner || !this.peekOperator(')')) {
        return null;
      }
      this.position++;
      return inner;
    }
    return null;
  }

  private peekOperator(operator: string): boolean {
    const token = this.tokens[this.position];
    return token?.kind === 'operator' && token.value === operator;
  }

  private next(): ExpressionToken {
    return this.tokens[this.position++];
  }
}

function gcd(left: bigint, right: bigint): bigint {
  let a = left < 0n ? -left : left;
  let b = right < 0n ? -right : right;
  while (b !== 0n) {
    [a, b] = [b, a % b];
  }
  return a;
}

function reduceFraction(numerator: bigint, denominator: bigint): Fraction {
  const sign = denominator < 0n ? -1n : 1n;
  const divisor = gcd(numerator, denominator) || 1n;
  return { numerator: (sign * numerator) / divisor, denominator: (sign * denominator) / divisor };
}

function addFractions(left: Fraction, right: Fraction): Fraction {
  return reduceFraction(left.numerator * right.denominator + right.numerator * left.denominator, left.denominator * right.denominator);
}

function negateFraction(value: Fraction): Fraction {
  return { numerator: -value.numerator, denominator: value.denominator };
}

function multiplyFractions(left: Fraction, right: Fraction): Fraction {
  return reduceFraction(left.numerator * right.numerator, left.denominator * right.denominator);
}

function divideFractions(left: Fraction, right: Fraction): Fraction | null {
  if (right.numerator === 0n) {
    return null;
  }
  return reduceFraction(left.numerator * right.denominator, left.denominator * right.numerator);
}

/** The decimal string of a reduced fraction: exact when finite, otherwise rounded (see {@link evaluateAmountExpression}). */
function formatFraction(value: Fraction): string {
  const { numerator, denominator } = reduceFraction(value.numerator, value.denominator);
  const negative = numerator < 0n;
  const magnitude = negative ? -numerator : numerator;

  // A reduced fraction has a finite decimal expansion iff its denominator is 2^a·5^b; then it is exact at max(a, b) digits.
  let rest = denominator;
  let twos = 0;
  let fives = 0;
  while (rest % 2n === 0n) {
    rest /= 2n;
    twos++;
  }
  while (rest % 5n === 0n) {
    rest /= 5n;
    fives++;
  }
  let digits: number;
  let units: bigint;
  if (rest === 1n) {
    digits = Math.max(twos, fives);
    units = (magnitude * 10n ** BigInt(digits)) / denominator;
  } else {
    digits = AMOUNT_EXPRESSION_FRACTION_DIGITS;
    const scaled = magnitude * 10n ** BigInt(digits);
    units = scaled / denominator;
    if ((scaled % denominator) * 2n >= denominator) {
      units++;
    }
  }

  let text = units.toString().padStart(digits + 1, '0');
  if (digits > 0) {
    text = `${text.slice(0, text.length - digits)}.${text.slice(text.length - digits)}`.replace(/\.?0+$/, '');
  }
  return negative && units !== 0n ? `-${text}` : text;
}

/**
 * Reactive Forms amount validator built on {@link isValidAmount}: the control value must be an amount in the contract
 * format. What the user types (a comma, an expression) reaches the control already normalized by
 * `AmountInputDirective` ({@link parseAmountInput}), so a valid control always holds a contract-format amount that the
 * rest of a form may compare and send as is.
 */
export const amountValidator: ValidatorFn = (control: AbstractControl): ValidationErrors | null => {
  const value = control.value;
  if (value === null || value === undefined || value === '') {
    // Required-ness is Validators.required's job; this validator only checks the format.
    return null;
  }
  return isValidAmount(String(value)) ? null : { amount: true };
};

/**
 * Reactive Forms validator: the amount must be strictly greater than zero (`{ positiveAmount: true }`).
 * Format errors are left to {@link amountValidator}; an empty value is left to `Validators.required`.
 */
export const positiveAmountValidator: ValidatorFn = (control: AbstractControl): ValidationErrors | null => {
  const value = control.value;
  if (value === null || value === undefined || value === '' || !isValidAmount(String(value))) {
    return null;
  }
  return compareAmounts(String(value).trim(), '0') > 0 ? null : { positiveAmount: true };
};

/** Same as {@link positiveAmountValidator}, but zero is allowed (`{ negativeAmount: true }`), e.g. a budget limit. */
export const nonNegativeAmountValidator: ValidatorFn = (control: AbstractControl): ValidationErrors | null => {
  const value = control.value;
  if (value === null || value === undefined || value === '' || !isValidAmount(String(value))) {
    return null;
  }
  return compareAmounts(String(value).trim(), '0') >= 0 ? null : { negativeAmount: true };
};

/**
 * Formats a monetary amount for display (thousands separators), without converting it to a `number`.
 * With a currency code the amount is first rounded for display to the currency's minor unit ({@link roundToCurrency},
 * ADR-0012 М19: converted sums are stored unrounded, only what is shown is rounded); without one the string's precision
 * is preserved as-is.
 */
export function formatAmount(amount: string, currencyCode?: string | null): string {
  const shown = currencyCode ? roundToCurrency(amount, currencyCode) : amount;
  const negative = shown.startsWith('-');
  const unsigned = negative ? shown.slice(1) : shown;
  const [integerPart, decimalPart] = unsigned.split('.');
  const withSeparators = integerPart.replace(/\B(?=(\d{3})+(?!\d))/g, '\u00a0');
  const sign = negative ? '-' : '';
  return decimalPart !== undefined ? `${sign}${withSeparators}.${decimalPart}` : `${sign}${withSeparators}`;
}

/**
 * Rounds an amount half away from zero to at most `fractionDigits` decimals, on the decimal string (never through
 * `number`, ADR-0005). Only for display (ADR-0012 М19): an amount with fewer decimals is returned unchanged (never
 * padded), an invalid string as-is; a value that rounds to zero loses its minus ("-0.004" → "0.00").
 */
export function roundAmount(amount: string, fractionDigits: number): string {
  const trimmed = amount.trim();
  if (!isValidAmount(trimmed)) {
    return amount;
  }
  const negative = trimmed.startsWith('-');
  const [integerPart, decimalPart = ''] = (negative ? trimmed.slice(1) : trimmed).split('.');
  const digits = Math.max(0, Math.floor(fractionDigits));
  if (decimalPart.length <= digits) {
    return trimmed;
  }
  const kept = BigInt(integerPart + decimalPart.slice(0, digits));
  const rounded = decimalPart.charCodeAt(digits) >= 53 /* '5' */ ? kept + 1n : kept;
  const text = rounded.toString().padStart(digits + 1, '0');
  const result = digits > 0 ? `${text.slice(0, text.length - digits)}.${text.slice(text.length - digits)}` : text;
  return negative && rounded !== 0n ? `-${result}` : result;
}

/** {@link roundAmount} to the minor unit of a currency (ISO 4217, {@link currencyFractionDigits}; unknown code — 2). */
export function roundToCurrency(amount: string, currencyCode: string | null | undefined): string {
  return roundAmount(amount, currencyFractionDigits(currencyCode));
}

/**
 * Drops the trailing zeros of the fraction beyond `minFractionDigits` ("0.00000" → "0.00", "12.500" → "12.50",
 * "1.234500" → "1.2345"). Lossless — a value is never rounded, only its padding zeros go (ADR-0005); the server sends
 * converted sums with the scale of the computation.
 */
export function trimFractionZeros(amount: string, minFractionDigits = 2): string {
  const trimmed = amount.trim();
  const dot = trimmed.indexOf('.');
  if (dot < 0 || !isValidAmount(trimmed)) {
    return amount;
  }
  let end = trimmed.length;
  const minEnd = dot + 1 + minFractionDigits;
  while (end > minEnd && trimmed[end - 1] === '0') {
    end--;
  }
  return trimmed.slice(0, end === dot + 1 ? dot : end);
}

/**
 * Formats a whole {@link Money}: amount + optional currency code. The amount is rounded for display to the minor unit
 * of `currencyCode` (or of `money.currencyCode` when no code is given) — see {@link formatAmount}.
 */
export function formatMoney(money: Money, currencyCode?: string | null): string {
  const formatted = formatAmount(money.amount, currencyCode || money.currencyCode);
  return currencyCode ? `${formatted} ${currencyCode}` : formatted;
}

/** True if the string is a valid amount equal to zero ("0", "0.00", "-0.0"). Works on the string, not on a `number`. */
export function isZeroAmount(amount: string): boolean {
  return /^-?0+(\.0+)?$/.test(amount.trim());
}

/**
 * Exact decimal difference `minuend - subtrahend` of two amounts in the contract format (ADR-0005).
 * Computed on scaled `BigInt`s, never through `number`; the result keeps the larger number of decimal digits
 * of the operands ("350.00" - "50" = "300.00"). Both arguments must be valid amounts ({@link isValidAmount}).
 */
export function subtractAmounts(minuend: string, subtrahend: string): string {
  const left = parseDecimal(minuend);
  const right = parseDecimal(subtrahend);
  const scale = Math.max(left.scale, right.scale);
  const difference = scaleUp(left, scale) - scaleUp(right, scale);

  const negative = difference < 0n;
  const digits = (negative ? -difference : difference).toString().padStart(scale + 1, '0');
  const integerPart = digits.slice(0, digits.length - scale);
  const decimalPart = digits.slice(digits.length - scale);
  return `${negative ? '-' : ''}${integerPart}${scale > 0 ? `.${decimalPart}` : ''}`;
}

/** Exact decimal sum of two amounts (ADR-0005), via {@link subtractAmounts}; both must be valid amounts. */
export function addAmounts(left: string, right: string): string {
  const trimmed = right.trim();
  return subtractAmounts(left, trimmed.startsWith('-') ? trimmed.slice(1) : `-${trimmed}`);
}

/**
 * Exact comparison of two amounts in the contract format (ADR-0005): negative if `left < right`,
 * zero if equal, positive if `left > right`. String/`BigInt`-based, never through `number`.
 */
export function compareAmounts(left: string, right: string): number {
  const difference = subtractAmounts(left, right);
  if (isZeroAmount(difference)) {
    return 0;
  }
  return difference.startsWith('-') ? -1 : 1;
}

/** True if the amount is valid and strictly greater than zero (string-based, ADR-0005). */
export function isPositiveAmount(amount: string): boolean {
  return isValidAmount(amount) && compareAmounts(amount, '0') > 0;
}

/**
 * A ratio in the contract's decimal-string format ("0.355", "1.2" — e.g. `Fund.progress`) as a whole
 * percentage rounded down ("35", "120"). Computed by moving the decimal point, not through `number`, so
 * a huge ratio never turns into "Infinity"; an invalid or negative value yields "0".
 */
export function ratioToPercent(ratio: string): string {
  const trimmed = ratio.trim();
  if (!isValidAmount(trimmed) || trimmed.startsWith('-')) {
    return '0';
  }
  const [integerPart, decimalPart = ''] = trimmed.split('.');
  return BigInt(`${integerPart}${decimalPart.padEnd(2, '0').slice(0, 2)}`).toString();
}

interface ParsedDecimal {
  /** Signed integer: the amount multiplied by 10^scale. */
  units: bigint;
  scale: number;
}

function parseDecimal(amount: string): ParsedDecimal {
  const trimmed = amount.trim();
  const negative = trimmed.startsWith('-');
  const [integerPart, decimalPart = ''] = (negative ? trimmed.slice(1) : trimmed).split('.');
  const units = BigInt(integerPart + decimalPart);
  return { units: negative ? -units : units, scale: decimalPart.length };
}

function scaleUp(value: ParsedDecimal, scale: number): bigint {
  return value.units * 10n ** BigInt(scale - value.scale);
}
