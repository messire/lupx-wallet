import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { amountValidator } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { CreateOperationRequest, Operation, UpdateOperationRequest } from '../../../../data-access/operations/operations-api.models';
import { OPERATION_KINDS, OperationKind, OperationTypeOption } from '../../operations.models';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { CreatedOperationType, OperationTypeCreateDialogComponent } from '../operation-type-create-dialog/operation-type-create-dialog.component';

export interface WalletOption {
  id: string;
  name: string;
  currencyCode: string;
  /** Start of the wallet accounting (yyyy-MM-dd); the lower bound of a stated-balance date. */
  accountingStartDate?: string;
}

/**
 * Operation create/edit form (UC-11 income, UC-12 expense, UC-13 edit, UC-24
 * adjustment). An adjustment (selected operation type has behaviorKind = Adjustment)
 * is always a signed change of the balance (ADR-0003 §6): the amount is entered with
 * a sign and `adjustmentMode = Delta` is sent. A new balance value is stated with a
 * separate form (`StatedBalanceFormComponent`).
 *
 * The operation-type dropdown ends with "+ добавить новый" (ADR-0009 §7): a dialog creates
 * a type and the form selects it at once.
 *
 * UI v2 quick form (docs/design/v2/03 §3.2): in create mode the segments Расход / Доход /
 * Корректировка filter the operation-type dropdown by the type's real behaviorKind (the
 * transfer and the stated balance have their own forms). `presetWalletId`/`presetKind` prefill
 * the form when it is opened from a wallet (`/operations?create=operation&walletId=…&kind=…`).
 *
 * The wallet field is also available in edit mode (UC-13) — changing the
 * operation's wallet moves it to another wallet with both balances
 * recalculated (OperationUpdateRequest.walletId, openapi.yaml).
 */
@Component({
  selector: 'app-operation-form',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    ButtonComponent,
    FieldComponent,
    FieldControlDirective,
    SelectComponent,
    SelectOptionDirective,
    DateInputComponent,
    OperationTypeCreateDialogComponent,
  ],
  templateUrl: './operation-form.component.html',
  styleUrl: './operation-form.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OperationFormComponent {
  private readonly formBuilder = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);

  readonly wallets = input.required<WalletOption[]>();
  /** Only active types allowed for direct creation via /operations (excludes behaviorKind = Transfer). */
  readonly operationTypes = input.required<OperationTypeOption[]>();
  readonly editingOperation = input<Operation | null>(null);
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);
  /** Create mode: wallet selected on open (e.g. the wallet the form was opened from); ignored when not in `wallets`. */
  readonly presetWalletId = input<string | null>(null);
  /** Create mode: segment selected on open; `Expense` by default. */
  readonly presetKind = input<OperationKind | null>(null);

  readonly save = output<CreateOperationRequest | UpdateOperationRequest>();
  readonly cancel = output<void>();
  /** A new operation type was created from the "+ добавить новый" row — the caller adds it to `operationTypes`. */
  readonly operationTypeCreated = output<CreatedOperationType>();

  /** The "+ добавить новый" dialog of the operation-type dropdown is open (ADR-0009 §7). */
  readonly isCreatingOperationType = signal(false);

  readonly isEditMode = computed(() => this.editingOperation() !== null);

  protected readonly kindOptions = OPERATION_KINDS;
  /** Selected segment of the create form. */
  readonly kind = signal<OperationKind>('Expense');
  /**
   * Types offered in the dropdown: all of them while editing (the type of an existing operation stays
   * selectable as before); in create mode only the selected segment's types. Until the behavior kinds
   * are known (every code empty) nothing is filtered, so the dropdown is never empty by mistake.
   */
  readonly visibleOperationTypes = computed<OperationTypeOption[]>(() => {
    const types = this.operationTypes();
    if (this.isEditMode() || !types.some((type) => type.behaviorKindCode)) {
      return types;
    }
    const kind = this.kind();
    return types.filter((type) => type.behaviorKindCode === kind);
  });
  private presetWalletApplied = false;
  readonly selectedBehaviorKindCode = signal<string | null>(null);
  readonly isAdjustment = computed(() => this.selectedBehaviorKindCode() === 'Adjustment');

  /** ui-kit §5 "Поля, select, checkbox, radio": сумма и валюта показаны рядом. */
  readonly selectedWalletId = signal<string | null>(null);
  readonly selectedWalletCurrencyCode = computed(
    () => this.wallets().find((wallet) => wallet.id === this.selectedWalletId())?.currencyCode ?? '',
  );

  readonly form = this.formBuilder.nonNullable.group({
    walletId: ['', Validators.required],
    operationTypeId: ['', Validators.required],
    amount: ['', [Validators.required, amountValidator]],
    operationDate: [this.today(), Validators.required],
  });

  constructor() {
    this.form.controls.operationTypeId.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((typeId) => this.updateSelectedBehaviorKind(typeId));

    this.form.controls.walletId.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((walletId) => this.selectedWalletId.set(walletId || null));

    effect(() => {
      const kind = this.presetKind();
      if (kind) {
        untracked(() => this.kind.set(kind));
      }
    });

    // The wallet list may arrive after the form is opened — apply the preset once it contains the wallet.
    effect(() => {
      const walletId = this.presetWalletId();
      const wallets = this.wallets();
      if (this.presetWalletApplied || !walletId || this.isEditMode() || !wallets.some((wallet) => wallet.id === walletId)) {
        return;
      }
      this.presetWalletApplied = true;
      untracked(() => {
        if (!this.form.controls.walletId.value) {
          this.form.controls.walletId.setValue(walletId);
        }
      });
    });

    effect(() => {
      const operation = this.editingOperation();
      if (operation) {
        this.form.patchValue({
          walletId: operation.walletId,
          operationTypeId: operation.operationTypeId ?? '',
          amount: operation.amount.amount,
          operationDate: operation.operationDate,
        });
        this.updateSelectedBehaviorKind(operation.operationTypeId);
        this.selectedWalletId.set(operation.walletId);
      }
    });

    // screen-spec.md "Операции": ожидание блокирует поля, не только повторную
    // отправку (submit() guard above already blocks that part).
    effect(() => {
      if (this.isSubmitting()) {
        this.form.disable({ emitEvent: false });
      } else {
        this.form.enable({ emitEvent: false });
      }
    });
  }

  submit(): void {
    if (this.form.invalid || this.isSubmitting()) {
      return;
    }

    const value = this.form.getRawValue();
    const adjustment = this.isAdjustment() ? { adjustmentMode: 'Delta' as const } : {};

    if (this.isEditMode()) {
      const request: UpdateOperationRequest = {
        walletId: value.walletId,
        operationTypeId: value.operationTypeId,
        amount: value.amount,
        operationDate: value.operationDate,
        ...adjustment,
      };
      this.save.emit(request);
      return;
    }

    const request: CreateOperationRequest = {
      walletId: value.walletId,
      operationTypeId: value.operationTypeId,
      amount: value.amount,
      operationDate: value.operationDate,
      ...adjustment,
    };
    this.save.emit(request);
  }

  /** Switches the create-form segment; a selected type of another kind is cleared (it is no longer offered). */
  selectKind(kind: OperationKind): void {
    if (this.kind() === kind || this.isSubmitting()) {
      return;
    }
    this.kind.set(kind);
    const typeId = this.form.controls.operationTypeId.value;
    if (typeId && !this.visibleOperationTypes().some((type) => type.id === typeId)) {
      this.form.controls.operationTypeId.setValue('');
      this.form.controls.operationTypeId.markAsUntouched();
    }
  }

  /** The new type is selected right away; its behavior kind is taken from the dialog, as the `operationTypes` input updates later. */
  onOperationTypeCreated(created: CreatedOperationType): void {
    this.isCreatingOperationType.set(false);
    // A type of another behavior kind moves the segment with it, so the selection stays visible.
    const createdKind = OPERATION_KINDS.find((option) => option.value === created.behaviorKindCode)?.value;
    if (createdKind && !this.isEditMode()) {
      this.kind.set(createdKind);
    }
    this.operationTypeCreated.emit(created);
    this.form.controls.operationTypeId.setValue(created.operationType.id);
    this.form.controls.operationTypeId.markAsTouched();
    this.selectedBehaviorKindCode.set(created.behaviorKindCode || null);
  }

  onCancel(): void {
    this.cancel.emit();
  }

  walletError(): string | null {
    return fieldError(this.form.controls.walletId, 'Выберите кошелек');
  }

  operationTypeError(): string | null {
    return fieldError(this.form.controls.operationTypeId, 'Выберите тип операции');
  }

  operationDateError(): string | null {
    return fieldError(this.form.controls.operationDate, 'Укажите дату');
  }

  amountError(): string | null {
    return fieldError(this.form.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число с точкой в качестве разделителя (например, 1234.56)',
    });
  }

  /**
   * Hint under the amount of an adjustment (the label is "Изменение на сумму (+/−)"): the sign carries the direction
   * of the change, and the way to state the actual balance for a date is the separate "Указать баланс" action
   * (ADR-0003 §6, p.9; the hint is plain text, as a link would have to close this dialog and open the other one).
   */
  readonly amountHint = computed(() =>
    this.isAdjustment()
      ? 'Изменение на сумму: плюс увеличивает баланс, минус уменьшает. ' +
        'Чтобы задать фактический баланс на дату, используйте «Указать баланс»'
      : null,
  );

  private updateSelectedBehaviorKind(typeId: string | null): void {
    const type = this.operationTypes().find((candidate) => candidate.id === typeId);
    this.selectedBehaviorKindCode.set(type?.behaviorKindCode ?? null);
  }

  private today(): string {
    return new Date().toISOString().slice(0, 10);
  }
}
