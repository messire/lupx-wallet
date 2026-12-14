import {
  ChangeDetectionStrategy,
  Component,
  computed,
  untracked,
  effect,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { finalize } from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { extractErrorMessage } from '../../../core/http/problem-details';
import {
  OperationBehaviorKind,
  OperationType,
  OperationTypeBehavior,
} from '../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../data-access/reference-data/reference-data-api.service';
import { OperationTypesStore } from '../../../data-access/reference-data/operation-types.store';
import { OperationTypeDirection } from '../../../data-access/reference-data/operation-type-tree';
import { OperationTypeParentPickerComponent } from '../operation-type-parent-picker/operation-type-parent-picker.component';
import { fieldError } from '@shared/forms/field-error';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';

/** A created operation type together with the code of its behavior kind (the form needs it to detect an adjustment). */
export interface CreatedOperationType {
  operationType: OperationType;
  behaviorKindCode: OperationType['behaviorKind'];
}

/**
 * The one quick-create dialog of an operation type (ADR-0009 §7, ADR-0018 §3, issue #65 §1): name, behavior kind and an
 * optional parent (POST /operation-types). The list of behaviors is Income, Expense and DeltaAdjustment only
 * (ADR-0014 §2): a transfer has no operation type. A caller that knows the direction passes `presetKind` (the field
 * is then fixed) and may pass `presetParentId`; the parent is any active type of the same behavior or none (a root),
 * chosen in the shared tree (`app-operation-type-parent-picker`, issue #109); changing the behavior drops a parent of
 * the other one; a DeltaAdjustment type is a root only (no parent field). On success the store is refreshed and the created type emitted — the caller
 * selects it. Cancel or an error leaves the caller's form untouched.
 */
@Component({
  selector: 'app-operation-type-create-dialog',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    DialogComponent,
    FieldComponent,
    FieldControlDirective,
    SelectComponent,
    SelectOptionDirective,
    ButtonComponent,
    OperationTypeParentPickerComponent,
  ],
  templateUrl: './operation-type-create-dialog.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OperationTypeCreateDialogComponent {
  private readonly referenceDataService = inject(ReferenceDataApiService);
  private readonly store = inject(OperationTypesStore);

  readonly open = input(false);
  /** Behaviors the caller accepts (the plan form takes only Income/Expense); null offers every one. */
  readonly allowedKinds = input<readonly OperationTypeBehavior[] | null>(null);
  /** The behavior is given by the caller's form (the field is shown fixed). */
  readonly presetKind = input<OperationTypeBehavior | null>(null);
  /** Parent preselected on open (e.g. «Добавить подкатегорию» in the editor); null — a root. */
  readonly presetParentId = input<string | null>(null);
  /** Name prefilled on open (e.g. the selector's search text). */
  readonly presetName = input('');
  readonly created = output<CreatedOperationType>();
  /** Closed without creating (Отмена, Escape, backdrop). */
  readonly dismissed = output<void>();

  readonly behaviorKinds = signal<OperationBehaviorKind[]>([]);
  readonly visibleBehaviorKinds = computed(() => {
    const allowed = this.allowedKinds();
    return allowed ? this.behaviorKinds().filter((kind) => allowed.includes(kind.code)) : this.behaviorKinds();
  });
  readonly kindsLoadError = signal<string | null>(null);
  readonly isSubmitting = signal(false);
  readonly error = signal<string | null>(null);

  readonly form = inject(FormBuilder).nonNullable.group({
    name: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(200)]],
    behaviorKind: ['' as OperationTypeBehavior | '', Validators.required],
    parentId: [''],
  });

  /** The chosen behavior (signal copy of the form value, for the parent list). */
  readonly chosenKind = signal<OperationTypeBehavior | ''>('');

  /** The tree the parent is chosen in; null — no parent field (no behavior yet, or a manual adjustment). */
  readonly parentBehavior = computed<OperationTypeDirection | null>(() => {
    const kind = this.chosenKind();
    return kind === 'Expense' || kind === 'Income' ? kind : null;
  });

  readonly canHaveParent = computed(() => this.parentBehavior() !== null);

  constructor() {
    this.form.controls.behaviorKind.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.onKindChange());
    effect(() => {
      if (this.open()) {
        untracked(() => {
          const kind = this.presetKind() ?? '';
          this.form.reset({ name: this.presetName().trim(), behaviorKind: kind, parentId: this.presetParentId() ?? '' });
          this.chosenKind.set(kind);
          this.error.set(null);
          this.store.ensureLoaded();
          if (this.behaviorKinds().length === 0) {
            this.loadBehaviorKinds();
          }
        });
      }
    });
  }

  onKindChange(): void {
    this.chosenKind.set(this.form.controls.behaviorKind.value);
    // A parent of the other behavior (or none at all for an adjustment) is not valid any more.
    const parentId = this.form.controls.parentId.value;
    const parent = this.store.byId(parentId);
    const behavior = this.parentBehavior();
    if (parentId && this.store.loaded() && !(parent && parent.isActive && parent.behaviorKind === behavior)) {
      this.form.controls.parentId.setValue('');
    }
  }

  loadBehaviorKinds(): void {
    this.kindsLoadError.set(null);
    this.referenceDataService.listOperationBehaviorKinds().subscribe({
      next: (kinds) => this.behaviorKinds.set(kinds),
      error: (error: unknown) =>
        this.kindsLoadError.set(extractErrorMessage(error, 'Не удалось загрузить виды поведения.')),
    });
  }

  nameError(): string | null {
    return fieldError(this.form.controls.name, 'Укажите название');
  }

  behaviorKindError(): string | null {
    return (
      this.kindsLoadError() ??
      fieldError(this.form.controls.behaviorKind, 'Выберите вид поведения')
    );
  }

  submit(): void {
    if (this.isSubmitting()) {
      return;
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const { name, behaviorKind, parentId } = this.form.getRawValue();
    if (!behaviorKind) {
      return;
    }
    const parent = this.canHaveParent() && parentId ? parentId : null;
    this.isSubmitting.set(true);
    this.error.set(null);
    this.referenceDataService
      .createOperationType({ name: name.trim(), behaviorKind, ...(parent ? { parentId: parent } : {}) })
      .pipe(finalize(() => this.isSubmitting.set(false)))
      .subscribe({
        next: (operationType) => {
          this.store.upsert([operationType]);
          this.store.refresh().subscribe({ error: () => undefined });
          this.created.emit({ operationType, behaviorKindCode: operationType.behaviorKind });
        },
        error: (error: unknown) =>
          this.error.set(extractErrorMessage(error, 'Не удалось добавить тип операции.')),
      });
  }

  onDismissRequested(event: Event): void {
    if (this.isSubmitting()) {
      event.preventDefault();
    }
  }

  cancel(): void {
    if (!this.isSubmitting()) {
      this.dismissed.emit();
    }
  }
}
