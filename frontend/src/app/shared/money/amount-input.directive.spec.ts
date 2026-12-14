import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { AmountInputDirective, amountModelValue } from './amount-input.directive';
import { amountValidator, positiveAmountValidator } from './money';

@Component({
  standalone: true,
  imports: [ReactiveFormsModule, AmountInputDirective],
  template: `<input appAmountInput type="text" [formControl]="amount" />`,
})
class AmountHostComponent {
  readonly amount = new FormControl('', { nonNullable: true, validators: [Validators.required, amountValidator, positiveAmountValidator] });
}

describe('AmountInputDirective', () => {
  let fixture: ComponentFixture<AmountHostComponent>;
  let control: FormControl<string>;
  let input: HTMLInputElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [AmountHostComponent] }).compileComponents();
    fixture = TestBed.createComponent(AmountHostComponent);
    fixture.detectChanges();
    control = fixture.componentInstance.amount;
    input = (fixture.nativeElement as HTMLElement).querySelector('input') as HTMLInputElement;
  });

  function type(text: string): void {
    input.value = text;
    input.dispatchEvent(new Event('input'));
  }

  function blur(): void {
    input.dispatchEvent(new Event('blur'));
  }

  it('lets a phone keyboard type the operators: a text input mode, no autocomplete', () => {
    expect(input.type).toBe('text');
    expect(input.getAttribute('inputmode')).toBe('text');
    expect(input.getAttribute('autocomplete')).toBe('off');
  });

  it('passes a plain number to the control as typed', () => {
    type('100.50');
    expect(control.value).toBe('100.50');
    expect(control.valid).toBe(true);
  });

  it('passes a comma amount to the control with a dot, while the field keeps the comma', () => {
    type('1,5');
    expect(control.value).toBe('1.5');
    expect(control.valid).toBe(true);
    blur();
    expect(input.value).toBe('1,5');
  });

  it('passes the result of an expression to the control and shows it once the field is left', () => {
    type('110 + 34');
    expect(control.value).toBe('144');
    expect(input.value).toBe('110 + 34');
    expect(control.valid).toBe(true);

    blur();

    expect(input.value).toBe('144');
    expect(control.value).toBe('144');
    expect(control.touched).toBe(true);
  });

  it('evaluates parentheses and rounds an infinite result to 2 digits', () => {
    type('(100-55)/9');
    blur();
    expect(input.value).toBe('5');
    type('100/3');
    blur();
    expect(control.value).toBe('33.33');
    expect(input.value).toBe('33.33');
  });

  it('keeps a malformed expression or a division by zero as typed: the control reports a bad amount', () => {
    type('110 +');
    blur();
    expect(input.value).toBe('110 +');
    expect(control.hasError('amount')).toBe(true);

    type('5/0');
    blur();
    expect(input.value).toBe('5/0');
    expect(control.hasError('amount')).toBe(true);
  });

  it('applies the sign validators to the result', () => {
    type('5-10');
    expect(control.value).toBe('-5');
    expect(control.hasError('positiveAmount')).toBe(true);
    type('(-5+10)');
    expect(control.valid).toBe(true);
  });

  it('shows a value written by the code, and an empty one for null', () => {
    control.setValue('350.00');
    expect(input.value).toBe('350.00');
    control.reset();
    expect(input.value).toBe('');
  });

  it('follows the disabled state of the control', () => {
    control.disable();
    expect(input.disabled).toBe(true);
    control.enable();
    expect(input.disabled).toBe(false);
  });

  it('marks the control as touched on blur even without an expression', () => {
    type('12');
    blur();
    expect(input.value).toBe('12');
    expect(control.touched).toBe(true);
  });
});

describe('amountModelValue', () => {
  it('is the amount the text means, or the text itself', () => {
    expect(amountModelValue('2*3')).toBe('6');
    expect(amountModelValue(' 7,25 ')).toBe('7.25');
    expect(amountModelValue('abc')).toBe('abc');
    expect(amountModelValue('')).toBe('');
  });
});
