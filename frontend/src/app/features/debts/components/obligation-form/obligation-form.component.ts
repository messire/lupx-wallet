import { ChangeDetectionStrategy, Component, OnInit, computed, effect, inject, input, output } from '@angular/core';
import { AbstractControl, FormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { fieldError } from '@shared/forms/field-error';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { ObligationFormValue, loanScheduleTerms } from '../../debts.models';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { LoanScheduleTermsComponent, createLoanTermsGroup } from '../loan-schedule-terms/loan-schedule-terms.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { SuggestInputComponent } from '@shared/ui/suggest-input/suggest-input.component';

/** Issue #140: the creditor name is stored trimmed, 1–200 characters (the server rule). */
export const CREDITOR_NAME_MAX_LENGTH = 200;

function trimmedMaxLength(control: AbstractControl<string>): ValidationErrors | null {
  return (control.value ?? '').trim().length > CREDITOR_NAME_MAX_LENGTH ? { maxlength: true } : null;
}

/**
 * Loan create/edit form (#8, #121, ADR-0026; #140): the creditor is a required text field — any new name is accepted as typed,
 * names of saved loans are suggested (keyboard: ArrowUp/ArrowDown, Enter, Escape). Creating takes the creditor, name, currency and the schedule terms (the
 * monthly payment and the term) — the loan is created with its schedule in one request, the total is the schedule sum.
 * Editing changes the details only (creditor, name, start date, payment wallet, expense type): never the schedule or
 * the total. Creating a loan creates no operation (В3). The currency is fixed after creation (PATCH has no currency).
 */
@Component({
  selector: 'app-obligation-form',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    ButtonComponent,
    DateInputComponent,
    FieldComponent,
    FieldControlDirective,
    LoanScheduleTermsComponent,
    SelectComponent,
    SelectOptionDirective,
    SuggestInputComponent,
  ],
  templateUrl: './obligation-form.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ObligationFormComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);

  /** Unique creditor names of saved loans (cancelled included), from GET /loans/creditor-names. */
  readonly creditorNames = input<readonly string[]>([]);
  readonly currencies = input.required<Currency[]>();
  /** R1b: wallets for the default payment wallet (not archived, plus the current one). */
  readonly wallets = input<Wallet[]>([]);
  /** R1b: active expense types for the budget mapping (plus the current one). */
  readonly expenseTypes = input<OperationType[]>([]);
  /** Values of the edited record; `null` — create. */
  readonly initial = input<ObligationFormValue | null>(null);
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);

  readonly save = output<ObligationFormValue>();
  readonly cancel = output<void>();

  readonly isEdit = computed(() => this.initial() !== null);

  readonly walletOptions = computed(() => {
    const currentId = this.initial()?.defaultWalletId;
    return this.wallets().filter((wallet) => !wallet.isArchived || wallet.id === currentId);
  });

  readonly expenseTypeOptions = computed(() => {
    const currentId = this.initial()?.expenseOperationTypeId;
    return this.expenseTypes().filter((type) => (type.isActive && type.behaviorKind === 'Expense') || type.id === currentId);
  });

  readonly form = this.formBuilder.nonNullable.group({
    creditorName: ['', [Validators.required, Validators.pattern(/\S/), trimmedMaxLength]],
    name: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(200)]],
    currencyId: ['', Validators.required],
    startDate: [''],
    defaultWalletId: [''],
    expenseOperationTypeId: [''],
  });

  /** Create only: the schedule terms. */
  readonly termsForm = createLoanTermsGroup(this.formBuilder.nonNullable);

  constructor() {
    effect(() => {
      if (this.isSubmitting()) {
        this.form.disable({ emitEvent: false });
        this.termsForm.disable({ emitEvent: false });
      } else {
        this.form.enable({ emitEvent: false });
        this.termsForm.enable({ emitEvent: false });
        if (this.isEdit()) {
          this.form.controls.currencyId.disable({ emitEvent: false });
        }
      }
    });
  }

  ngOnInit(): void {
    const initial = this.initial();
    if (initial) {
      this.form.setValue({
        creditorName: initial.creditorName,
        name: initial.name,
        currencyId: initial.currencyId,
        startDate: initial.startDate,
        defaultWalletId: initial.defaultWalletId,
        expenseOperationTypeId: initial.expenseOperationTypeId,
      });
      this.form.controls.startDate.setValidators(Validators.required);
      this.form.controls.startDate.updateValueAndValidity({ emitEvent: false });
    }
  }

  currencyLabel(currency: Currency): string {
    return `${currency.code} — ${currency.name}`;
  }

  currencyCode(): string {
    const id = this.form.controls.currencyId.value;
    return this.currencies().find((currency) => currency.id === id)?.code ?? '';
  }

  submit(): void {
    if (this.isSubmitting()) {
      return;
    }
    const edit = this.isEdit();
    if (this.form.invalid || (!edit && this.termsForm.invalid)) {
      this.form.markAllAsTouched();
      this.termsForm.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    this.save.emit({
      ...value,
      creditorName: value.creditorName.trim(),
      name: value.name.trim(),
      startDate: edit ? value.startDate : '',
      terms: edit ? null : loanScheduleTerms(this.termsForm.getRawValue()),
    });
  }

  creditorError(): string | null {
    return fieldError(this.form.controls.creditorName, {
      required: 'Укажите кредитора',
      pattern: 'Укажите кредитора',
      maxlength: `Не длиннее ${CREDITOR_NAME_MAX_LENGTH} символов`,
    });
  }

  nameError(): string | null {
    return fieldError(this.form.controls.name, { required: 'Укажите название', pattern: 'Укажите название', maxlength: 'Не длиннее 200 символов' });
  }

  currencyError(): string | null {
    return fieldError(this.form.controls.currencyId, 'Выберите валюту');
  }

  startDateError(): string | null {
    return fieldError(this.form.controls.startDate, 'Укажите дату');
  }
}
