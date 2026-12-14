import { Directive, ElementRef, Renderer2, forwardRef, inject } from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { isAmountExpression, parseAmountInput } from './money';

/**
 * An amount field (ADR-0005, «Ввод суммы»): a text input bound to a Reactive Forms control whose model is always the
 * amount the user means, while the field shows what was typed.
 * - `1,5` and `1.5` are the same amount: the control gets `"1.5"`;
 * - an arithmetic expression (`110 + 34`, `(100-55)/9`) is evaluated exactly ({@link parseAmountInput}): the control
 *   gets the result, and once the user leaves the field its text is replaced by the result;
 * - anything else reaches the control as typed, so `amountValidator` reports it.
 *
 * The field is `inputmode="text"`: the decimal keypad of a phone has no `+ * / ( )`.
 */
@Directive({
  selector: 'input[appAmountInput]',
  standalone: true,
  host: {
    inputmode: 'text',
    autocomplete: 'off',
    '(input)': 'onInput()',
    '(blur)': 'onBlur()',
  },
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => AmountInputDirective), multi: true }],
})
export class AmountInputDirective implements ControlValueAccessor {
  private readonly element = inject<ElementRef<HTMLInputElement>>(ElementRef);
  private readonly renderer = inject(Renderer2);
  private onChange: (value: string) => void = () => undefined;
  private onTouched: () => void = () => undefined;

  writeValue(value: unknown): void {
    this.renderer.setProperty(this.element.nativeElement, 'value', value === null || value === undefined ? '' : String(value));
  }

  registerOnChange(fn: (value: string) => void): void {
    this.onChange = fn;
  }

  registerOnTouched(fn: () => void): void {
    this.onTouched = fn;
  }

  setDisabledState(isDisabled: boolean): void {
    this.renderer.setProperty(this.element.nativeElement, 'disabled', isDisabled);
  }

  protected onInput(): void {
    this.onChange(amountModelValue(this.element.nativeElement.value));
  }

  protected onBlur(): void {
    const text = this.element.nativeElement.value;
    if (isAmountExpression(text)) {
      const result = parseAmountInput(text);
      if (result !== null) {
        this.renderer.setProperty(this.element.nativeElement, 'value', result);
      }
    }
    this.onTouched();
  }
}

/** The control value of a typed text: the amount it means, or the text itself when it is not an amount. */
export function amountModelValue(text: string): string {
  return parseAmountInput(text) ?? text;
}
