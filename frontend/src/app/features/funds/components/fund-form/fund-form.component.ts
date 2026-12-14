import { ChangeDetectionStrategy, Component, OnInit, computed, effect, inject, input, output } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { amountValidator, positiveAmountValidator } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { Fund, FundStrategy, FundWriteRequest } from '../../../../data-access/funds/funds-api.models';
import { Currency } from '../../../../data-access/reference-data/reference-data-api.models';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';

/** One selectable loan to link a fund with («фонд на погашение кредита», ADR-0010 §4, В9). */
export interface FundLinkOption {
  /** The loan id. */
  value: string;
  label: string;
}

/** An account for automatic contributions (R3): a wallet + currency pair. */
export interface FundContributionAccountOption {
  walletId: string;
  currencyId: string;
  label: string;
}

/** R3 strategy names in the UI (ADR-0020 §4). */
export const FUND_STRATEGY_LABELS: Readonly<Record<FundStrategy, string>> = {
  Manual: 'Вручную',
  Fixed: 'Фиксированный взнос',
  Deadline: 'К сроку',
  Surplus: 'Из свободного остатка',
};

const accountKey = (walletId: string, currencyId: string): string => `${walletId}|${currencyId}`;

const dayValidator = (control: { value: string }) => {
  const value = control.value.trim();
  if (!value) {
    return null;
  }
  const day = Number(value);
  return Number.isInteger(day) && day >= 1 && day <= 31 ? null : { day: true };
};

const priorityValidator = (control: { value: string }) => {
  const value = control.value.trim();
  if (!value) {
    return null;
  }
  const priority = Number(value);
  return Number.isInteger(priority) && priority >= 0 && priority <= 100 ? null : { priority: true };
};

/**
 * Fund create/edit form (#7, ADR-0010 §4, В13–В16): name, target amount, one currency (В6), an optional free-text
 * creditor and start date (a fund is also a debt — money set aside for whom it is owed to) and an optional link to a
 * loan — a reserve in such a fund is the way to set money aside for its payments (В9). PATCH replaces every field;
 * the currency cannot change once the fund has had reserves or expenses against the goal.
 */
@Component({
  selector: 'app-fund-form',
  standalone: true,
  imports: [ReactiveFormsModule, ButtonComponent, DateInputComponent, FieldComponent, FieldControlDirective, AmountInputDirective, SelectComponent, SelectOptionDirective],
  templateUrl: './fund-form.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FundFormComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);

  readonly currencies = input.required<Currency[]>();
  readonly linkOptions = input<FundLinkOption[]>([]);
  /** R3: accounts for automatic contributions (not archived wallets and accounts, plus the edited fund's own). */
  readonly accountOptions = input<FundContributionAccountOption[]>([]);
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
    targetDate: [''],
    priority: ['0', priorityValidator],
    strategy: ['Manual' as FundStrategy],
    account: [''],
    day: ['', dayValidator],
    amount: ['', amountValidator],
    contributionStartDate: [''],
  });

  readonly strategies = Object.entries(FUND_STRATEGY_LABELS).map(([value, label]) => ({ value: value as FundStrategy, label }));
  readonly accountKey = accountKey;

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
        targetDate: fund.targetDate ?? '',
        priority: String(fund.priority ?? 0),
        strategy: fund.strategy ?? 'Manual',
        account: fund.contribution ? accountKey(fund.contribution.walletId, fund.contribution.currencyId) : '',
        day: fund.contribution ? String(fund.contribution.day) : '',
        amount: fund.contribution?.amount?.amount ?? '',
        contributionStartDate: fund.contribution?.startDate ?? '',
      });
    }
  }

  strategy(): FundStrategy {
    return this.form.controls.strategy.value;
  }

  isAutomatic(): boolean {
    return this.strategy() !== 'Manual';
  }

  contributionCurrencyCode(): string {
    const id = this.form.controls.account.value.split('|')[1];
    return this.currencies().find((currency) => currency.id === id)?.code ?? '';
  }

  currencyCode(): string {
    const id = this.form.controls.currencyId.value;
    return this.currencies().find((currency) => currency.id === id)?.code ?? '';
  }

  submit(): void {
    if (this.isSubmitting()) {
      return;
    }
    // Strategy-dependent requirements are shown once the form is touched — mark it before checking them.
    this.form.markAllAsTouched();
    if (this.form.invalid || this.planningInvalid()) {
      return;
    }
    const value = this.form.getRawValue();
    const [walletId, currencyId] = value.account.split('|');
    this.save.emit({
      name: value.name.trim(),
      targetAmount: value.targetAmount.trim(),
      currencyId: value.currencyId,
      creditorName: value.creditorName.trim() || null,
      startDate: value.startDate || null,
      linkedLoanId: value.linkedLoanId || null,
      targetDate: value.targetDate || null,
      priority: value.priority.trim() ? Number(value.priority) : 0,
      strategy: value.strategy,
      contribution: this.isAutomatic()
        ? {
            walletId,
            currencyId,
            day: Number(value.day),
            amount: value.strategy === 'Fixed' ? value.amount.trim() : null,
            startDate: value.contributionStartDate || null,
          }
        : null,
    });
  }

  /** Requirements that depend on the strategy: Deadline — a target date; automatic — account and day; Fixed — amount. */
  private planningInvalid(): boolean {
    return [this.targetDateError(), this.accountError(), this.dayError(), this.amountError()].some((error) => error !== null);
  }

  targetDateError(): string | null {
    const control = this.form.controls.targetDate;
    if (this.strategy() === 'Deadline' && !control.value && (control.touched || this.form.touched)) {
      return 'Для стратегии «К сроку» укажите срок';
    }
    return fieldError(control, { dateFormat: 'Дата — в формате дд.мм.гггг' });
  }

  priorityError(): string | null {
    return fieldError(this.form.controls.priority, { priority: 'Целое число от 0 до 100' });
  }

  accountError(): string | null {
    const control = this.form.controls.account;
    return this.isAutomatic() && !control.value && (control.touched || this.form.touched) ? 'Выберите счёт взносов' : null;
  }

  dayError(): string | null {
    const control = this.form.controls.day;
    if (!this.isAutomatic()) {
      return null;
    }
    if (!control.value.trim() && (control.touched || this.form.touched)) {
      return 'Укажите день месяца';
    }
    return fieldError(control, { day: 'Число от 1 до 31' });
  }

  amountError(): string | null {
    const control = this.form.controls.amount;
    if (this.strategy() !== 'Fixed') {
      return null;
    }
    if (!control.value.trim() && (control.touched || this.form.touched)) {
      return 'Укажите сумму взноса';
    }
    if (control.value.trim() && Number(control.value) <= 0) {
      return 'Сумма должна быть больше нуля';
    }
    return fieldError(control, { amount: 'Сумма — число или выражение, например 1234.56 или 100+50' });
  }

  nameError(): string | null {
    return fieldError(this.form.controls.name, 'Укажите название');
  }

  targetError(): string | null {
    return fieldError(this.form.controls.targetAmount, {
      required: 'Укажите целевую сумму',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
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
