import {
  ChangeDetectionStrategy,
  Component,
  forwardRef,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import {
  CreatedOperationType,
  OperationTypeCreateDialogComponent,
} from '../operation-type-create-dialog/operation-type-create-dialog.component';
import {
  OperationTypeCreateRequest,
  OperationTypePickerDirection,
  OperationTypeTreePickerComponent,
} from '../operation-type-tree-picker/operation-type-tree-picker.component';

export { DIRECTION_LABELS } from '../operation-type-tree-picker/operation-type-tree-picker.component';
export type { OperationTypePickerDirection, OperationTypePickerItem } from '../operation-type-tree-picker/operation-type-tree-picker.component';

/**
 * The tree selector of an operation type (ADR-0018 §3, issue #65 §1/§5) for every form that chooses an income or
 * expense type: operations (create and edit), plans, fund spendings, loan payments; also filters and the merge target.
 * A form control (value — the type id, '' — none) inside an `app-field`.
 *
 * The tree, search, keyboard and ARIA are the shared core `app-operation-type-tree-picker` (issue #109); this wrapper
 * adds the form wiring and quick create:
 *
 * - «Добавить новую» is always the first row — with an empty reference, while searching, above «Недавние»;
 * - «Недавние» — active types of the direction recently used in saved operations/plans (recorded on save);
 * - `directions` — the direction(s) the form allows; with two, a switch «Траты / Доходы» is shown in the panel;
 * - quick create opens the shared create dialog with the direction preset and the search text as the name; the new
 *   node is selected, a cancel/error keeps the value (and the caller's draft);
 * - «Открыть справочник» (`editorLink`) emits `editorRequested` — the caller saves its draft and navigates.
 */
@Component({
  selector: 'app-operation-type-picker',
  standalone: true,
  imports: [OperationTypeTreePickerComponent, OperationTypeCreateDialogComponent],
  templateUrl: './operation-type-picker.component.html',
  styles: [':host { display: block; min-width: 0; }'],
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => OperationTypePickerComponent), multi: true }],
})
export class OperationTypePickerComponent implements ControlValueAccessor {
  private readonly core = viewChild.required(OperationTypeTreePickerComponent);

  readonly directions = input.required<readonly OperationTypePickerDirection[]>();
  readonly placeholder = input('— выберите тип —');
  readonly ariaLabel = input<string | null>(null);
  readonly allowCreate = input(true);
  /** Shows «Открыть справочник» in the panel; the caller handles `editorRequested`. */
  readonly editorLink = input(false);
  /** Filters: archived nodes are offered too (history of an archived type), marked «в архиве». */
  readonly includeArchived = input(false);
  /** Filters: a first row that clears the value (e.g. «Все типы»); null — none. */
  readonly clearLabel = input<string | null>(null);
  /** Hides this node and its branch (e.g. the merge target cannot be the source or its descendant). */
  readonly excludeBranchOf = input<string | null>(null);

  readonly typeCreated = output<CreatedOperationType>();
  readonly editorRequested = output<OperationTypePickerDirection>();

  readonly value = signal<string | null>(null);
  readonly disabled = signal(false);
  readonly isCreating = signal(false);
  readonly createName = signal('');
  readonly createDirection = signal<OperationTypePickerDirection>('Expense');

  private onChange: (value: string) => void = () => {};
  private onTouched: () => void = () => {};

  // ---- ControlValueAccessor ----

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

  // ---- Core events ----

  onValueChange(value: string | null): void {
    this.value.set(value);
    this.onChange(value ?? '');
  }

  onTouchedByCore(): void {
    this.onTouched();
  }

  startCreate(request: OperationTypeCreateRequest): void {
    this.createName.set(request.name);
    this.createDirection.set(request.direction);
    this.isCreating.set(true);
  }

  onCreated(created: CreatedOperationType): void {
    this.isCreating.set(false);
    this.typeCreated.emit(created);
    const direction = created.behaviorKindCode;
    if (direction !== 'Transfer') {
      this.core().preferDirection(direction);
    }
    const id = created.operationType.id;
    if (id !== this.value()) {
      this.onValueChange(id);
    }
    this.onTouched();
    this.focus();
  }

  onCreateDismissed(): void {
    this.isCreating.set(false);
    this.focus();
  }
}
