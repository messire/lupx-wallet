import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, effect, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AbstractControl, FormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { amountValidator, positiveAmountValidator } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { FundReservePlan, FundReservePlanFrequency, FundReservePlanRequest } from '../../../../data-access/funds/funds-api.models';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { RadioGroupComponent } from '@shared/ui/radio/radio-group.component';
import { RadioOptionComponent } from '@shared/ui/radio/radio-option.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';

/** An account a plan can top the fund up from (any currency, ADR-0012 М3); the amount is in its currency. */
export interface ReservePlanAccountOption {
  /** The account id. */
  id: string;
  /** «Наличные · USD». */
  label: string;
  currencyCode: string;
}

/** `endDate` of a monthly plan is not before `startDate` (ISO dates compare as strings). */
function endNotBeforeStart(group: AbstractControl): ValidationErrors | null {
  const { frequency, startDate, endDate } = group.value as { frequency: string; startDate: string; endDate: string };
  return frequency === 'Monthly' && startDate && endDate && endDate < startDate ? { endBeforeStart: true } : null;
}

/**
 * Create or change a reserve plan of a fund (ADR-0017 §14): account, amount in the account currency, start date,
 * once or monthly, an optional end date of a monthly plan. The server re-checks everything (400/409).
 */
@Component({
  selector: 'app-reserve-plan-form',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    ButtonComponent,
    DateInputComponent,
    FieldComponent,
    FieldControlDirective, AmountInputDirective,
    RadioGroupComponent,
    RadioOptionComponent,
    SelectComponent,
    SelectOptionDirective,
  ],
  templateUrl: './reserve-plan-form.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReservePlanFormComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);

  readonly accounts = input.required<ReservePlanAccountOption[]>();
  /** The edited plan; null — a new one. */
  readonly plan = input<FundReservePlan | null>(null);
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);

  readonly save = output<FundReservePlanRequest>();
  readonly cancel = output<void>();

  readonly form = this.formBuilder.nonNullable.group(
    {
      accountId: ['', Validators.required],
      amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
      frequency: ['Once' as FundReservePlanFrequency],
      startDate: [todayIsoDate(), Validators.required],
      endDate: [''],
    },
    { validators: endNotBeforeStart },
  );

  private readonly accountId = signal('');
  private readonly frequency = signal<FundReservePlanFrequency>('Once');
  readonly isMonthly = computed(() => this.frequency() === 'Monthly');
  readonly amountCurrencyCode = computed(() => this.accounts().find((account) => account.id === this.accountId())?.currencyCode ?? '');

  constructor() {
    this.form.controls.accountId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => this.accountId.set(id));
    this.form.controls.frequency.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => this.frequency.set(value));
    effect(() => {
      if (this.isSubmitting()) {
        this.form.disable({ emitEvent: false });
      } else {
        this.form.enable({ emitEvent: false });
      }
    });
  }

  ngOnInit(): void {
    const plan = this.plan();
    if (plan) {
      this.form.setValue({
        accountId: plan.accountId,
        amount: plan.amount.amount,
        frequency: plan.frequency,
        startDate: plan.startDate,
        endDate: plan.endDate ?? '',
      });
    } else if (this.accounts().length === 1) {
      this.form.controls.accountId.setValue(this.accounts()[0].id);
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
    const monthly = value.frequency === 'Monthly';
    this.save.emit({
      accountId: value.accountId,
      amount: value.amount.trim(),
      frequency: value.frequency,
      startDate: value.startDate,
      endDate: monthly && value.endDate ? value.endDate : null,
    });
  }

  accountError(): string | null {
    return fieldError(this.form.controls.accountId, 'Выберите счёт');
  }

  amountError(): string | null {
    return fieldError(this.form.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
      positiveAmount: 'Сумма должна быть больше нуля',
    });
  }

  startDateError(): string | null {
    return fieldError(this.form.controls.startDate, 'Укажите дату');
  }

  endDateError(): string | null {
    const control = this.form.controls.endDate;
    return this.form.hasError('endBeforeStart') && (control.touched || control.dirty) ? 'Не раньше даты начала' : null;
  }
}
