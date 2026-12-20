import { ChangeDetectionStrategy, Component, OnInit, computed, effect, inject, input, output } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { toSignal } from '@angular/core/rxjs-interop';
import { amountValidator, positiveAmountValidator } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { Fund, FundKind, FundWriteRequest } from '../../../../data-access/funds/funds-api.models';
import { Currency } from '../../../../data-access/reference-data/reference-data-api.models';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { RadioGroupComponent } from '@shared/ui/radio/radio-group.component';
import { RadioOptionComponent } from '@shared/ui/radio/radio-option.component';

/** #125 fund types in the UI (ADR-0027). */
export const FUND_KIND_LABELS: Readonly<Record<FundKind, string>> = {
  Goal: 'Накопление',
  Debt: 'Долг',
  Unclassified: 'Тип не выбран',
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
 * Fund create/edit form (#7, ADR-0010 §4; #125, ADR-0027): the type — «Накопление» (Goal) or «Долг» (Debt, an interest-free
 * private debt), name, currency (В6), target amount (the debt amount of a Debt), an optional free-text creditor of a Debt only,
 * an optional date (a goal's target date / a debt's return date) and the priority (#139: no contribution strategy — planned
 * contributions are items of a financial plan). No start date
 * (the business date of the creation, read-only) and no loan link (#125: a legacy link stays untouched — PATCH never sends
 * it). A fund created before #125 is «Тип не выбран» until the user picks a type; it never goes back. The currency cannot
 * change once the fund has had reserves or expenses against the goal.
 */
@Component({
  selector: 'app-fund-form',
  standalone: true,
  imports: [ReactiveFormsModule, ButtonComponent, DateInputComponent, FieldComponent, FieldControlDirective, AmountInputDirective, SelectComponent, SelectOptionDirective, RadioGroupComponent, RadioOptionComponent],
  templateUrl: './fund-form.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FundFormComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);

  readonly currencies = input.required<Currency[]>();
  readonly fund = input<Fund | null>(null);
  /** #127: the type preselected on create (the plan editor's «Создать цель»); the user can still change it. */
  readonly initialKind = input<Exclude<FundKind, 'Unclassified'> | null>(null);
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
    kind: ['' as Exclude<FundKind, 'Unclassified'> | ''],
    name: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(200)]],
    targetAmount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
    currencyId: ['', Validators.required],
    creditorName: ['', Validators.maxLength(200)],
    targetDate: [''],
    priority: ['0', priorityValidator],
  });

  /** Create: both types; edit: a loan-linked legacy fund can only be a goal (a private debt has no bank loan). */
  readonly kinds = computed(() => {
    const kinds: FundKind[] = this.fund()?.linkedLoanId ? ['Goal'] : ['Goal', 'Debt'];
    return kinds.map((value) => ({ value, label: FUND_KIND_LABELS[value] }));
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
    const initialKind = this.initialKind();
    if (!fund && initialKind) {
      this.form.controls.kind.setValue(initialKind);
    }
    if (fund) {
      this.form.setValue({
        kind: fund.kind === 'Goal' || fund.kind === 'Debt' ? fund.kind : '',
        name: fund.name,
        targetAmount: fund.targetAmount.amount,
        currencyId: fund.currencyId,
        creditorName: fund.creditorName ?? '',
        targetDate: fund.targetDate ?? '',
        priority: String(fund.priority ?? 0),
      });
    }
  }

  /** The chosen type as a signal: the labels and the creditor field follow it under OnPush. */
  private readonly kindValue = toSignal(this.form.controls.kind.valueChanges, { initialValue: this.form.controls.kind.value });

  kind(): Exclude<FundKind, 'Unclassified'> | '' {
    return this.kindValue();
  }

  /** The creditor belongs to a debt; an old unclassified fund keeps showing its creditor until a type is chosen. */
  showCreditor(): boolean {
    return this.kind() === 'Debt' || (this.kind() === '' && !!this.fund()?.creditorName);
  }

  isLegacyLoanFund(): boolean {
    return !!this.fund()?.linkedLoanId;
  }

  kindError(): string | null {
    const required = !this.isEdit() || this.fund()?.kind !== 'Unclassified';
    return required && !this.kind() && (this.form.controls.kind.touched || this.form.touched) ? 'Выберите тип' : null;
  }

  currencyCode(): string {
    const id = this.form.controls.currencyId.value;
    return this.currencies().find((currency) => currency.id === id)?.code ?? '';
  }

  submit(): void {
    if (this.isSubmitting()) {
      return;
    }
    this.form.markAllAsTouched();
    if (this.form.invalid || this.kindError() !== null) {
      return;
    }
    const value = this.form.getRawValue();
    const kind = value.kind || undefined;
    this.save.emit({
      // #125: an unclassified fund saved without a choice keeps its type (kind omitted).
      ...(kind ? { kind } : {}),
      name: value.name.trim(),
      targetAmount: value.targetAmount.trim(),
      currencyId: value.currencyId,
      creditorName: this.showCreditor() ? value.creditorName.trim() || null : null,
      targetDate: value.targetDate || null,
      priority: value.priority.trim() ? Number(value.priority) : 0,
    });
  }

  targetDateError(): string | null {
    return fieldError(this.form.controls.targetDate, { dateFormat: 'Дата — в формате дд.мм.гггг' });
  }

  priorityError(): string | null {
    return fieldError(this.form.controls.priority, { priority: 'Целое число от 0 до 100' });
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
}
