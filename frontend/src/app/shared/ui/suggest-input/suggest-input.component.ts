import { ChangeDetectionStrategy, Component, ElementRef, computed, forwardRef, inject, input, output, signal, viewChild } from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { FieldComponent } from '../field/field.component';
import { AnchoredPanelDirective } from '../popover/anchored-panel.directive';

let nextSuggestId = 0;

/**
 * Free-text input with suggestions (ARIA 1.2 combobox, `aria-autocomplete="list"`): any text is accepted, a suggestion
 * only fills the field. The caller owns the list (`suggestions`, e.g. loaded for what is typed) — the component only
 * shows it while the field has focus, hides an entry equal to the current text and lets the user pick with the mouse or
 * ArrowUp/ArrowDown + Enter (Escape closes). Entries not containing the
 * current text are hidden at once, before the caller's newer list arrives. The panel reuses the themed `.app-select__panel` / `.app-listbox` styles
 * of `app-select`, so every theme draws it. No `maxlength`: a too long value must stay visible with an error, never
 * be cut by the browser (issue #130).
 */
@Component({
  selector: 'app-suggest-input',
  standalone: true,
  imports: [AnchoredPanelDirective],
  templateUrl: './suggest-input.component.html',
  styleUrl: './suggest-input.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => SuggestInputComponent), multi: true }],
})
export class SuggestInputComponent implements ControlValueAccessor {
  protected readonly field = inject(FieldComponent, { optional: true });

  readonly suggestions = input<readonly string[]>([]);
  readonly placeholder = input<string>('');
  readonly ariaLabel = input<string | null>(null);
  /** Accessible name of the suggestion list. */
  readonly listLabel = input<string>('Подсказки');
  /** The field got focus (the caller may load suggestions for an empty text). */
  readonly focused = output<void>();

  private readonly inputRef = viewChild.required<ElementRef<HTMLInputElement>>('textInput');

  readonly value = signal('');
  readonly disabled = signal(false);
  readonly hasFocus = signal(false);
  readonly dismissed = signal(false);
  readonly highlightedIndex = signal(-1);

  readonly listboxId = `app-suggest-${nextSuggestId++}-list`;

  /**
   * Suggestions that contain the text (case-insensitive) — so a list loaded for an earlier text never offers what no
   * longer matches while a newer one is on its way — without the one equal to the text (nothing to offer then).
   */
  readonly visibleSuggestions = computed(() => {
    const current = this.value().trim().toLocaleLowerCase();
    return this.suggestions().filter((item) => {
      const candidate = item.toLocaleLowerCase();
      return candidate !== current && candidate.includes(current);
    });
  });

  readonly isOpen = computed(() => this.hasFocus() && !this.dismissed() && !this.disabled() && this.visibleSuggestions().length > 0);

  readonly activeOptionId = computed(() => {
    const index = this.highlightedIndex();
    return this.isOpen() && index >= 0 && index < this.visibleSuggestions().length ? this.optionId(index) : null;
  });

  readonly inputElement = computed(() => this.inputRef().nativeElement);

  private onChange: (value: string) => void = () => undefined;
  private onTouched: () => void = () => undefined;

  writeValue(value: string | null): void {
    this.value.set(value ?? '');
  }

  registerOnChange(fn: (value: string) => void): void {
    this.onChange = fn;
  }

  registerOnTouched(fn: () => void): void {
    this.onTouched = fn;
  }

  setDisabledState(isDisabled: boolean): void {
    this.disabled.set(isDisabled);
  }

  optionId(index: number): string {
    return `${this.listboxId}-${index}`;
  }

  onInput(event: Event): void {
    const text = (event.target as HTMLInputElement).value;
    this.value.set(text);
    this.dismissed.set(false);
    this.highlightedIndex.set(-1);
    this.onChange(text);
  }

  onFocus(): void {
    this.hasFocus.set(true);
    this.dismissed.set(false);
    this.focused.emit();
  }

  onBlur(): void {
    this.hasFocus.set(false);
    this.highlightedIndex.set(-1);
    this.onTouched();
  }

  onKeydown(event: KeyboardEvent): void {
    const count = this.visibleSuggestions().length;
    switch (event.key) {
      case 'ArrowDown':
        if (count === 0) {
          return;
        }
        event.preventDefault();
        this.dismissed.set(false);
        this.highlightedIndex.update((index) => (index + 1) % count);
        return;
      case 'ArrowUp':
        if (count === 0) {
          return;
        }
        event.preventDefault();
        this.dismissed.set(false);
        this.highlightedIndex.update((index) => (index <= 0 ? count - 1 : index - 1));
        return;
      case 'Enter': {
        const index = this.highlightedIndex();
        if (this.isOpen() && index >= 0 && index < count) {
          // Picks the suggestion instead of submitting the form.
          event.preventDefault();
          this.choose(index);
        }
        return;
      }
      case 'Escape':
        if (this.isOpen()) {
          event.preventDefault();
          event.stopPropagation();
          this.dismissed.set(true);
          this.highlightedIndex.set(-1);
        }
        return;
      default:
        return;
    }
  }

  choose(index: number): void {
    const item = this.visibleSuggestions()[index];
    if (item === undefined) {
      return;
    }
    this.value.set(item);
    this.onChange(item);
    this.dismissed.set(true);
    this.highlightedIndex.set(-1);
    this.inputRef().nativeElement.value = item;
  }
}
