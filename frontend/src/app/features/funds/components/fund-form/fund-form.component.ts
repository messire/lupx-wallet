import { ChangeDetectionStrategy, Component, OnInit, computed, effect, inject, input, output } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { amountValidator, positiveAmountValidator } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { Fund, FundWriteRequest } from '../../../../data-access/funds/funds-api.models';
import { Currency } from '../../../../data-access/reference-data/reference-data-api.models';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';

/** One selectable loan to link a fund with («фонд на погашение кредита», ADR-0010 §4, В9). */
export interface FundLinkOption {
  /** The loan id. */
  value: string;
  label: string;
}

/**
 * Fund create/edit form (#7, ADR-0010 §4, В13–В16): name, target amount, one currency (В6), an optional free-text
 * creditor and start date (a fund is also a debt — money set aside for whom it is owed to) and an optional link to a
 * loan — a reserve in such a fund is the way to set money aside for its payments (В9). PATCH replaces every field;
 * the currency cannot change once the fund has had reserves or expenses against the goal.
 */
@Component({
  selector: 'app-fund-form',
  standalone: true,
  imports: [ReactiveFormsModule, ButtonComponent, DateInputComponent, FieldComponent, FieldControlDirective, SelectComponent, SelectOptionDirective],
  templateUrl: './fund-form.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FundFormComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);

  readonly currencies = input.required<Currency[]>();
  readonly linkOptions = input<FundLinkOption[]>([]);
  readonly fund = input<Fund | null>(null);
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);

  readonly save = output<FundWriteRequest>();
  readonly cancel = output<void>();

  readonly isEdit = computed(() => this.fund() !== null);
  readonly currencyLocked = computed(() => {
    const fund = this.fund();
    return !!fund && (fund.hasAllocationHistory || fund.hasSpendings);
  });

  readonly form = this.formBuilder.nonNullable.group({
    name: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(200)]],
    targetAmount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
    currencyId: ['', Validators.required],
    creditorName: ['', Validators.maxLength(200)],
    startDate: [''],
    linkedLoanId: [''],
  });

  constructor() {
    effect(() => {
      if (this.isSubmitting()) {
        this.form.disable({ emitEvent: false });
      } else {
        this.form.enable({ emitEvent: false });
        if (this.currencyLocked()) {
          this.form.controls.currencyId.disable({ emitEvent: false });
        }
      }
    });
  }

  ngOnInit(): void {
    const fund = this.fund();
    if (fund) {
      this.form.setValue({
        name: fund.name,
        targetAmount: fund.targetAmount.amount,
        currencyId: fund.currencyId,
        creditorName: fund.creditorName ?? '',
        startDate: fund.startDate ?? '',
        linkedLoanId: fund.linkedLoanId ?? '',
      });
    }
  }

  currencyCode(): string {
    const id = this.form.controls.currencyId.value;
    return this.currencies().find((currency) => currency.id === id)?.code ?? '';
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
    this.save.emit({
      name: value.name.trim(),
      targetAmount: value.targetAmount.trim(),
      currencyId: value.currencyId,
      creditorName: value.creditorName.trim() || null,
      startDate: value.startDate || null,
      linkedLoanId: value.linkedLoanId || null,
    });
  }

  nameError(): string | null {
    return fieldError(this.form.controls.name, 'Укажите название');
  }

  targetError(): string | null {
    return fieldError(this.form.controls.targetAmount, {
      required: 'Укажите целевую сумму',
      amount: 'Сумма — число с точкой в качестве разделителя (например, 1234.56)',
      positiveAmount: 'Сумма должна быть больше нуля',
    });
  }

  currencyError(): string | null {
    return fieldError(this.form.controls.currencyId, 'Выберите валюту');
  }

  creditorError(): string | null {
    return fieldError(this.form.controls.creditorName, { maxlength: 'Не длиннее 200 символов' });
  }

  startDateError(): string | null {
    return fieldError(this.form.controls.startDate, { dateFormat: 'Дата — в формате дд.мм.гггг' });
  }
}
