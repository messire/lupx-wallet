import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, effect, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, ValidationErrors, ValidatorFn, Validators } from '@angular/forms';
import { amountValidator, compareAmounts, formatAmount, isPositiveAmount, isValidAmount, positiveAmountValidator } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { FundSpendingRequest } from '../../../../data-access/funds/funds-api.models';
import { OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { SpendingWalletOption } from '../../funds.models';
import { formatDateText, todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';

/**
 * «Расход в счёт фонда» (ADR-0010 В13–В15, POST /funds/{id}/spendings), modelled on the former debt repayment form:
 * the server creates a regular expense operation from the chosen wallet (in the fund currency) with the chosen expense
 * operation type, links it with the fund and releases the fund's reserve on that wallet (not more than its allocation).
 * A wallet without a reserve is allowed — the expense just lowers what is left. Client-side checks mirror the contract
 * (amount > 0 and ≤ remaining, date ≤ today and not before the wallet's accounting start); the server stays the source
 * of truth and its error is shown under the form.
 */
@Component({
  selector: 'app-spending-form',
  standalone: true,
  imports: [ReactiveFormsModule, ButtonComponent, DateInputComponent, FieldComponent, FieldControlDirective, SelectComponent, SelectOptionDirective],
  templateUrl: './spending-form.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpendingFormComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);

  /** Wallets in the fund currency, already filtered by the page. */
  readonly wallets = input.required<SpendingWalletOption[]>();
  /** Active expense operation types. */
  readonly operationTypes = input.required<OperationType[]>();
  /** The fund's `remaining` (target − spent). */
  readonly remainingAmount = input.required<string>();
  readonly currencyCode = input('');
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);

  readonly save = output<FundSpendingRequest>();
  readonly cancel = output<void>();

  private readonly walletId = signal('');
  readonly maxDate = todayIsoDate();
  readonly minDate = computed(() => this.wallets().find((wallet) => wallet.id === this.walletId())?.accountingStartDate ?? null);

  private readonly notMoreThanRemaining: ValidatorFn = (control): ValidationErrors | null => {
    const value = String(control.value ?? '').trim();
    if (!value || !isValidAmount(value)) {
      return null;
    }
    return compareAmounts(value, this.remainingAmount()) > 0 ? { moreThanRemaining: true } : null;
  };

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
    spendingDate: [todayIsoDate(), Validators.required],
  });

  constructor() {
    // Attached after construction: the validators read required inputs, which are not set during field init (NG0950).
    this.form.controls.amount.addValidators(this.notMoreThanRemaining);
    this.form.controls.spendingDate.addValidators(this.dateRange);
    this.form.controls.walletId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => this.walletId.set(id));

    effect(() => {
      this.minDate();
      this.remainingAmount();
      this.form.controls.spendingDate.updateValueAndValidity({ emitEvent: false });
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
    // The only wallet, or the wallet holding the fund's reserve (the largest one if the reserve is on several).
    const withReserve = wallets
      .filter((wallet) => wallet.reserved && isPositiveAmount(wallet.reserved))
      .sort((a, b) => compareAmounts(b.reserved!, a.reserved!));
    const preselected = wallets.length === 1 ? wallets[0] : withReserve[0];
    if (preselected) {
      this.form.controls.walletId.setValue(preselected.id);
    }
    const types = this.operationTypes();
    if (types.length === 1) {
      this.form.controls.operationTypeId.setValue(types[0].id);
    }
  }

  submit(): void {
    if (this.isSubmitting()) {
      return;
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    this.save.emit({ ...value, amount: value.amount.trim() });
  }

  remainingLabel(): string {
    return `Осталось до цели: ${formatAmount(this.remainingAmount())} ${this.currencyCode()}`.trim();
  }

  /** «Основная карта — резерв 200.00 USD» for a wallet holding the fund's reserve. */
  walletLabel(wallet: SpendingWalletOption): string {
    return wallet.reserved && isPositiveAmount(wallet.reserved)
      ? `${wallet.name} — резерв ${formatAmount(wallet.reserved)} ${this.currencyCode()}`.trim()
      : wallet.name;
  }

  walletError(): string | null {
    return fieldError(this.form.controls.walletId, 'Выберите кошелёк');
  }

  walletHint(): string | null {
    return this.wallets().length === 0
      ? `Нет кошельков в валюте ${this.currencyCode()} — создайте кошелёк в этой валюте`
      : 'Резерв фонда на этом кошельке уменьшится на сумму расхода. Без резерва расход просто уменьшит остаток до цели';
  }

  typeError(): string | null {
    return fieldError(this.form.controls.operationTypeId, 'Выберите тип расхода');
  }

  typeHint(): string | null {
    return this.operationTypes().length === 0
      ? 'Нет активных типов расхода — добавьте тип в «Справочниках»'
      : 'Расход будет учтён как обычная операция этого типа';
  }

  amountError(): string | null {
    return fieldError(this.form.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число с точкой в качестве разделителя (например, 1234.56)',
      positiveAmount: 'Сумма должна быть больше нуля',
      moreThanRemaining: `Сумма не может превышать остаток до цели (${formatAmount(this.remainingAmount())} ${this.currencyCode()})`,
    });
  }

  dateError(): string | null {
    return fieldError(this.form.controls.spendingDate, {
      required: 'Укажите дату',
      tooEarly: `Дата не может быть раньше ${formatDateText(this.minDate() ?? '')} — начала учёта кошелька`,
      tooLate: `Дата не может быть позже ${formatDateText(this.maxDate)}`,
    });
  }
}
