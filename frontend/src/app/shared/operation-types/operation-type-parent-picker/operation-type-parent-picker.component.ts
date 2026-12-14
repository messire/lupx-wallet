import { ChangeDetectionStrategy, Component, computed, forwardRef, input, signal, viewChild } from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { OperationTypeDirection } from '../../../data-access/reference-data/operation-type-tree';
import { OperationTypeTreePickerComponent } from '../operation-type-tree-picker/operation-type-tree-picker.component';

/** The empty value of the parent field: a root (the forms keep '' and send `parentId: null`/none). */
export const ROOT_PARENT_LABEL = 'Без родителя (корень)';

/**
 * The parent field of an operation type (issue #109, ADR-0018 §3) — the shared tree selector core in the parent mode:
 * «Без родителя (корень)» first (also while searching), then the tree of active types of `behavior`, branches collapsed;
 * the node being edited/moved and its whole branch are excluded (`excludeBranchOf`). No «Добавить новую», «Недавние» or
 * «Открыть справочник». Value: the parent id, '' — a root. Used by the create dialog (also quick create from a form),
 * the editor card and the «Переместить» dialog; DeltaAdjustment types have no parent, so the field is not shown there.
 */
@Component({
  selector: 'app-operation-type-parent-picker',
  standalone: true,
  imports: [OperationTypeTreePickerComponent],
  template: `
    <app-operation-type-tree-picker
      [directions]="directions()"
      [ariaLabel]="ariaLabel()"
      panelLabel="Выбор родителя"
      [emptyLabel]="rootLabel"
      [clearLabel]="rootLabel"
      [allowCreate]="false"
      [showRecent]="false"
      [editorLink]="false"
      [excludeBranchOf]="excludeBranchOf()"
      [disabled]="disabled()"
      [value]="value()"
      (valueChange)="onValueChange($event)"
      (touched)="onTouched()"
    />
  `,
  styles: [':host { display: block; min-width: 0; }'],
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => OperationTypeParentPickerComponent), multi: true }],
})
export class OperationTypeParentPickerComponent implements ControlValueAccessor {
  private readonly core = viewChild.required(OperationTypeTreePickerComponent);

  /** The direction of the type whose parent is chosen (Expense or Income). */
  readonly behavior = input.required<OperationTypeDirection>();
  /** The node being edited/moved: it and its descendants are not offered. */
  readonly excludeBranchOf = input<string | null>(null);
  readonly ariaLabel = input<string | null>(null);

  protected readonly rootLabel = ROOT_PARENT_LABEL;
  readonly directions = computed(() => [this.behavior()] as const);
  readonly value = signal<string | null>(null);
  readonly disabled = signal(false);

  private onChange: (value: string) => void = () => {};
  protected onTouched: () => void = () => {};

  writeValue(value: string | null): void {
    this.value.set(value || null);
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

  focus(): void {
    this.core().focus();
  }

  onValueChange(value: string | null): void {
    this.value.set(value);
    this.onChange(value ?? '');
  }
}
