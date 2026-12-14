import { OperationTypePickerComponent, OperationTypePickerDirection } from '@shared/operation-types/operation-type-picker/operation-type-picker.component';
import { OperationTypesEditorReturn } from '@shared/operation-types/operation-types-editor-return';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, effect, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, ValidationErrors, ValidatorFn, Validators } from '@angular/forms';
import { amountValidator, compareAmounts, formatAmount, isValidAmount, positiveAmountValidator } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { PaymentCreateRequest } from '../../../../data-access/debts/debts-api.models';
import { OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { PaymentWalletOption, paymentAccountHint, paymentAccountingStart, todayIso } from '../../debts.models';
import { Currency } from '../../../../data-access/reference-data/reference-data-api.models';
import { OperationPartRequest } from '../../../../data-access/operations/operations-api.models';
import { ExpenseSplitPreviewComponent } from '@shared/transfers/expense-split-preview/expense-split-preview.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';

/**
 * Payment of a loan (ADR-0010, В4): the server creates a regular expense operation from the chosen wallet (in the
 * loan currency) with the chosen expense operation type and links it with the loan.
 * Client-side checks mirror the contract (amount > 0 and ≤ remaining, date ≤ today and not before the wallet's
 * accounting start); the server stays the source of truth and its error is shown under the form.
 *
 * Stage 2 (ADR-0012, К9): any wallet — the expense is in the loan currency on the wallet's account of it (a missing one
 * is created); the rest is taken from the other accounts, previewed below the amount, a corrected part rate is sent as `parts`.
 */
/** Key of the loan payment draft saved before «Открыть справочник» (issue #65 §6). */
export const PAYMENT_FORM_DRAFT_KEY = 'loan-payment';

@Component({
  selector: 'app-payment-form',
  standalone: true,
  imports: [
    OperationTypePickerComponent,
    ReactiveFormsModule,
    ButtonComponent,
    DateInputComponent,
    ExpenseSplitPreviewComponent,
    FieldComponent,
    FieldControlDirective, AmountInputDirective,
    SelectComponent,
    SelectOptionDirective,
  ],
  templateUrl: './payment-form.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PaymentFormComponent implements OnInit {
  /** Fund spendings and loan payments are expenses: the tree selector of expense types (ADR-0018 §3). */
  protected readonly expenseDirection = ['Expense'] as const;

  private readonly formBuilder = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly editorReturn = inject(OperationTypesEditorReturn);

  /** The paid loan: «Открыть справочник» reopens its payment form (`?loanId=&action=pay`) on return. */
  readonly loanId = input<string | null>(null);
  /** Restore the draft saved before «Открыть справочник» (the page reopened this form from `?draft=loan-payment`). */
  readonly restoreDraft = input(false);

  /** Not archived wallets of any currency. */
  readonly wallets = input.required<PaymentWalletOption[]>();
  /** The loan currency; empty — the wallet's own date bounds the payment date. */
  readonly currencyId = input('');
  /** For the split preview labels. */
  readonly currencies = input<Currency[]>([]);
  /** Active expense operation types. */
  readonly operationTypes = input.required<OperationType[]>();
  readonly remainingAmount = input.required<string>();
  readonly currencyCode = input('');
  /** Prefilled amount (e.g. the next loan payment); empty — the user types it. */
  readonly defaultAmount = input<string | null>(null);
  readonly submitLabel = input('Погасить');
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);

  readonly save = output<PaymentCreateRequest>();
  readonly cancel = output<void>();

  private readonly walletId = signal('');
  readonly amount = signal('');
  /** The payment date, for the split preview (accounts whose accounting starts later are not proposed). */
  readonly paymentDate = signal(todayIso());
  private readonly parts = signal<OperationPartRequest[] | null>(null);
  /** False while a rate in the split preview is invalid or a required rate is missing (UC-12, М7). */
  readonly splitValid = signal(true);
  /** The form tried to save: the preview shows a missing required rate as an error. */
  readonly submitAttempted = signal(false);
  readonly selectedWallet = computed(() => this.wallets().find((wallet) => wallet.id === this.walletId()));
  readonly maxDate = todayIso();
  /** The account of the loan currency, else the wallet's date (a new account gets it, К4). */
  readonly minDate = computed(() => {
    const wallet = this.selectedWallet();
    if (!wallet) {
      return null;
    }
    return this.currencyId() ? paymentAccountingStart(wallet, this.currencyId()) : wallet.accountingStartDate;
  });

  private readonly notMoreThanRemaining: ValidatorFn = (control): ValidationErrors | null => {
    const value = String(control.value ?? '').trim();
    if (!value || !isValidAmount(value)) {
      return null;
    }
    return compareAmounts(value, this.remainingAmount()) > 0 ? { moreThanRemaining: true } : null;
  };

  /** The wallet has an account of the loan currency (else the date bound is the wallet's: a new account gets it). */
  readonly hasCurrencyAccount = computed(() => !!this.selectedWallet()?.accounts?.some((account) => account.currencyId === this.currencyId()));

  private readonly dateRange: ValidatorFn = (control): ValidationErrors | null => {
    const value = control.value as string;
    if (!value) {
      return null;
    }
    const min = this.minDate();
    if (min && value < min) {
      return { tooEarly: true };
    }
    return value > this.maxDate ? { tooLate: true } : null;
  };

  readonly form = this.formBuilder.nonNullable.group({
    walletId: ['', Validators.required],
    operationTypeId: ['', Validators.required],
    amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
    paymentDate: [todayIso(), Validators.required],
  });

  constructor() {
    // Attached after construction: the validators read required inputs, which are not set during field init (NG0950).
    this.form.controls.amount.addValidators(this.notMoreThanRemaining);
    this.form.controls.paymentDate.addValidators(this.dateRange);
    this.form.controls.walletId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => this.walletId.set(id));
    this.form.controls.amount.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => this.amount.set(value));
    this.form.controls.paymentDate.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => this.paymentDate.set(value));

    effect(() => {
      this.minDate();
      this.remainingAmount();
      this.form.controls.paymentDate.updateValueAndValidity({ emitEvent: false });
      this.form.controls.amount.updateValueAndValidity({ emitEvent: false });
    });

    effect(() => {
      if (this.isSubmitting()) {
        this.form.disable({ emitEvent: false });
      } else {
        this.form.enable({ emitEvent: false });
      }
    });
  }

  ngOnInit(): void {
    const wallets = this.wallets();
    if (wallets.length === 1) {
      this.form.controls.walletId.setValue(wallets[0].id);
    }
    const types = this.operationTypes();
    if (types.length === 1) {
      this.form.controls.operationTypeId.setValue(types[0].id);
    }
    const amount = this.defaultAmount();
    if (amount) {
      this.form.controls.amount.setValue(amount);
    }
    if (this.restoreDraft()) {
      const draft = this.editorReturn.take<ReturnType<typeof this.form.getRawValue>>(PAYMENT_FORM_DRAFT_KEY);
      if (draft) {
        this.form.patchValue(draft);
      }
    }
  }

  /** «Открыть справочник» in the type selector (issue #65 §6): the values are kept and this form reopens on return. */
  openTypesEditor(direction: OperationTypePickerDirection): void {
    const loanId = this.loanId();
    if (!loanId) {
      return;
    }
    const value = this.form.getRawValue();
    this.editorReturn.open(PAYMENT_FORM_DRAFT_KEY, value, {
      kind: direction,
      typeId: value.operationTypeId || null,
      reopen: { loanId, action: 'pay' },
    });
  }

  submit(): void {
    if (this.isSubmitting()) {
      return;
    }
    this.submitAttempted.set(true);
    if (this.form.invalid || !this.splitValid()) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    const parts = this.parts();
    this.save.emit({ ...value, amount: value.amount.trim(), ...(parts ? { parts } : {}) });
  }

  onSplitValidChange(valid: boolean): void {
    this.splitValid.set(valid);
  }

  onPartsChange(parts: OperationPartRequest[] | null): void {
    this.parts.set(parts);
  }

  walletAccounts(): { id: string; currencyId: string }[] {
    return this.selectedWallet()?.accounts ?? [];
  }

  remainingLabel(): string {
    return `Остаток: ${formatAmount(this.remainingAmount(), this.currencyCode())} ${this.currencyCode()}`.trim();
  }

  walletError(): string | null {
    return fieldError(this.form.controls.walletId, 'Выберите кошелёк');
  }

  walletHint(): string | null {
    if (this.wallets().length === 0) {
      return 'Нет кошельков — создайте кошелёк';
    }
    return this.currencyId() ? paymentAccountHint(this.selectedWallet(), this.currencyId(), this.currencyCode()) : null;
  }

  typeError(): string | null {
    return fieldError(this.form.controls.operationTypeId, 'Выберите тип расхода');
  }

  typeHint(): string | null {
    return 'Погашение будет учтено как обычный расход этого типа';
  }

  amountError(): string | null {
    return fieldError(this.form.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
      positiveAmount: 'Сумма должна быть больше нуля',
      moreThanRemaining: `Сумма не может превышать остаток (${formatAmount(this.remainingAmount(), this.currencyCode())} ${this.currencyCode()})`,
    });
  }

  dateError(): string | null {
    return fieldError(this.form.controls.paymentDate, {
      required: 'Укажите дату',
      tooEarly: `Дата не может быть раньше ${formatDateText(this.minDate())} — ${this.hasCurrencyAccount() ? 'начала учёта счёта' : 'начала учёта кошелька'}`,
      tooLate: `Дата не может быть позже ${formatDateText(this.maxDate)}`,
    });
  }
}
