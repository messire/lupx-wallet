import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, effect, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, ValidationErrors, ValidatorFn, Validators } from '@angular/forms';
import { amountValidator, compareAmounts, formatAmount, isValidAmount, positiveAmountValidator } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { PlannedOccurrence, PlannedOccurrenceExecuteRequest } from '../../../../data-access/planning/planning-api.models';
import { formatDateText, todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { PlanWalletOption, accountingStartIn, planAccountHint } from '../../planning.models';
import { Currency } from '../../../../data-access/reference-data/reference-data-api.models';
import { OperationPartRequest } from '../../../../data-access/operations/operations-api.models';
import { ExpenseSplitPreviewComponent } from '@shared/transfers/expense-split-preview/expense-split-preview.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';

/**
 * Executes a planned occurrence (#9, ADR-0010 §6): a regular income/expense operation is created in the same server
 * transaction and linked with the occurrence. The form is prefilled from the plan — its wallet, the remaining expected
 * amount and the occurrence's effective date (today if that is still in the future: an operation cannot be dated after
 * today). A smaller amount is a partial execution — the rest stays expected; a larger one is allowed.
 *
 * Stage 2 (ADR-0012): any wallet — the operation is in the plan currency on the wallet's account of it (a missing one is
 * created, К1); an expense takes the rest from the other accounts, previewed below the amount, and a corrected part
 * rate (М7) is sent as `parts`.
 *
 * Release blocker #96: an occurrence of a plan linked to a fund is a spending of that fund — the server releases its
 * reserve and counts it as spent. The form names the fund and, when the plan currency differs from the fund's, takes an
 * optional rate to the fund currency (empty — the current rate).
 */
@Component({
  selector: 'app-occurrence-execute-form',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    ButtonComponent,
    DateInputComponent,
    ExpenseSplitPreviewComponent,
    FieldComponent,
    FieldControlDirective, AmountInputDirective,
    SelectComponent,
    SelectOptionDirective,
  ],
  templateUrl: './occurrence-execute-form.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OccurrenceExecuteFormComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);

  readonly occurrence = input.required<PlannedOccurrence>();
  /** Not archived wallets of any currency. */
  readonly wallets = input.required<PlanWalletOption[]>();
  readonly currencyCode = input('');
  /** For the split preview labels. */
  readonly currencies = input<Currency[]>([]);
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);
  /** The linked fund (release blocker #96); null while the funds are loading or without a link. */
  readonly fund = input<{ name: string; currencyId: string } | null>(null);
  readonly fundCurrencyCode = input('');

  readonly save = output<PlannedOccurrenceExecuteRequest>();
  readonly cancel = output<void>();

  readonly maxDate = todayIsoDate();
  private readonly walletId = signal('');
  readonly amount = signal('');
  /** The operation date, for the split preview (accounts whose accounting starts later are not proposed). */
  readonly operationDate = signal('');
  private readonly parts = signal<OperationPartRequest[] | null>(null);
  /** False while a rate in the split preview is invalid or a required rate is missing (UC-12, М7). */
  readonly splitValid = signal(true);
  /** The form tried to save: the preview shows a missing required rate as an error. */
  readonly submitAttempted = signal(false);
  readonly selectedWallet = computed(() => this.wallets().find((wallet) => wallet.id === this.walletId()));
  readonly planCurrencyId = computed(() => this.occurrence().plannedAmount.currencyId);
  readonly isExpense = computed(() => this.occurrence().direction === 'Expense');
  /** The plan pays a fund goal: the execution is a spending of the fund. */
  readonly isFundPayment = computed(() => !!this.occurrence().fundId);
  /** A rate to the fund currency can be given only when the plan currency differs from it. */
  readonly needsFundRate = computed(() => {
    const fund = this.fund();
    return this.isFundPayment() && !!fund && fund.currencyId !== this.planCurrencyId();
  });
  /** The account of the plan currency, else the wallet's date (a new account gets it, К4). */
  readonly minDate = computed(() => {
    const wallet = this.selectedWallet();
    return wallet ? accountingStartIn(wallet, this.planCurrencyId()) : null;
  });

  /** The wallet has an account of the plan currency (else the date bound is the wallet's: a new account gets it). */
  readonly hasCurrencyAccount = computed(() => !!this.selectedWallet()?.accounts?.some((account) => account.currencyId === this.planCurrencyId()));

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
    amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
    operationDate: ['', Validators.required],
    manualRate: ['', [amountValidator, positiveAmountValidator]],
  });

  constructor() {
    this.form.controls.operationDate.addValidators(this.dateRange);
    this.form.controls.walletId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => this.walletId.set(id));
    this.form.controls.amount.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => this.amount.set(value));
    this.form.controls.operationDate.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => this.operationDate.set(value));
    effect(() => {
      this.minDate();
      this.form.controls.operationDate.updateValueAndValidity({ emitEvent: false });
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
    const occurrence = this.occurrence();
    const wallets = this.wallets();
    const planWallet = wallets.find((wallet) => wallet.id === occurrence.walletId);
    this.form.setValue({
      walletId: planWallet?.id ?? (wallets.length === 1 ? wallets[0].id : ''),
      amount: occurrence.expectedAmount.amount,
      operationDate: occurrence.effectiveDate > this.maxDate ? this.maxDate : occurrence.effectiveDate,
      manualRate: '',
    });
  }

  /** Live note: partial execution leaves the rest expected; more than expected is allowed. */
  amountNote(): string | null {
    const value = this.form.controls.amount.value.trim();
    const expected = this.occurrence().expectedAmount.amount;
    if (!value || !isValidAmount(value)) {
      return null;
    }
    const comparison = compareAmounts(value, expected);
    if (comparison < 0) {
      return `Частичное исполнение: остаток ${formatAmount(expected, this.currencyCode())} ${this.currencyCode()} уменьшится, наступление останется ожидаемым`;
    }
    return comparison > 0 ? 'Сумма больше ожидаемой — это допустимо' : null;
  }

  submit(): void {
    if (this.isSubmitting()) {
      return;
    }
    this.submitAttempted.set(true);
    if (this.form.invalid || (this.isExpense() && !this.splitValid())) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    const parts = this.isExpense() ? this.parts() : null;
    const manualRate = this.needsFundRate() ? value.manualRate.trim() : '';
    this.save.emit({
      walletId: value.walletId,
      amount: value.amount.trim(),
      operationDate: value.operationDate,
      ...(parts ? { parts } : {}),
      ...(manualRate ? { manualRate } : {}),
    });
  }

  onSplitValidChange(valid: boolean): void {
    this.splitValid.set(valid);
  }

  onPartsChange(parts: OperationPartRequest[] | null): void {
    this.parts.set(parts);
  }

  walletHint(): string | null {
    if (this.wallets().length === 0) {
      return 'Нет кошельков — создайте кошелёк';
    }
    return planAccountHint(this.selectedWallet(), this.planCurrencyId(), this.currencyCode());
  }

  walletAccounts(): { id: string; currencyId: string }[] {
    return this.selectedWallet()?.accounts ?? [];
  }

  walletError(): string | null {
    return fieldError(this.form.controls.walletId, 'Выберите кошелёк');
  }

  amountError(): string | null {
    return fieldError(this.form.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
      positiveAmount: 'Сумма должна быть больше нуля',
    });
  }

  manualRateError(): string | null {
    return fieldError(this.form.controls.manualRate, {
      amount: 'Курс — число, например 0.92',
      positiveAmount: 'Курс должен быть больше нуля',
    });
  }

  dateError(): string | null {
    return fieldError(this.form.controls.operationDate, {
      required: 'Укажите дату',
      tooEarly: `Дата не может быть раньше ${formatDateText(this.minDate())} — ${this.hasCurrencyAccount() ? 'начала учёта счёта' : 'начала учёта кошелька'}`,
      tooLate: `Дата не может быть позже ${formatDateText(this.maxDate)}`,
    });
  }
}
