import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, effect, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, ValidationErrors, ValidatorFn, Validators } from '@angular/forms';
import { amountValidator, positiveAmountValidator } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { PlannedTransaction, PlannedTransactionWriteRequest, RecurrenceFrequency } from '../../../../data-access/planning/planning-api.models';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { splitIsoDate, todayIsoDate } from '@shared/ui/date-input/calendar-date';
import {
  DAY_OF_MONTH_OPTIONS,
  FREQUENCY_OPTIONS,
  PlanWalletOption,
  isLastDayOfMonth,
  nextDateOnDayOfMonth,
} from '../../planning.models';
import { OperationTypePickerComponent, OperationTypePickerDirection } from '@shared/operation-types/operation-type-picker/operation-type-picker.component';
import { OperationTypesEditorReturn } from '@shared/operation-types/operation-types-editor-return';
import {
  CreatedOperationType,
} from '@shared/operation-types/operation-type-create-dialog/operation-type-create-dialog.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { CheckboxComponent } from '@shared/ui/checkbox/checkbox.component';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { RadioGroupComponent } from '@shared/ui/radio/radio-group.component';
import { RadioOptionComponent } from '@shared/ui/radio/radio-option.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';

/** An operation type with its direction, resolved by the page from the behavior kinds. */
export interface PlanTypeOption {
  type: OperationType;
  direction: 'Income' | 'Expense';
}

type EndMode = 'never' | 'until' | 'count';

/** Key of the plan form draft saved before «Открыть справочник» (issue #65 §6). */
export const PLAN_FORM_DRAFT_KEY = 'plan-form';
/** Query parameter of the return URL: the plan whose edit form reopens, or `new`. */
export const PLAN_FORM_DRAFT_PARAM = 'planForm';

/**
 * Planned transaction create/edit form (#9, ADR-0010 §6): an income or expense operation type (the direction comes
 * from it), amount, currency, optional wallet (any currency, ADR-0012), description, the first occurrence date and an optional
 * recurrence rule — frequency, interval and an end (never / until a date / after N occurrences). PATCH replaces every
 * field; once the plan has executions its currency and direction cannot change (the server answers 409).
 *
 * Monthly plans carry an explicit day of month (ADR-0010 §6): choosing a day moves the first occurrence date to the
 * nearest date on that day (on or after the chosen one); choosing another first date takes its day. 31 is «the last
 * day of every month», so a first date on the last day of a short month keeps 31.
 */
@Component({
  selector: 'app-plan-form',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    ButtonComponent,
    CheckboxComponent,
    DateInputComponent,
    FieldComponent,
    FieldControlDirective, AmountInputDirective,
    OperationTypePickerComponent,
    RadioGroupComponent,
    RadioOptionComponent,
    SelectComponent,
    SelectOptionDirective,
  ],
  templateUrl: './plan-form.component.html',
  styleUrl: './plan-form.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanFormComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly editorReturn = inject(OperationTypesEditorReturn);

  protected readonly frequencies = FREQUENCY_OPTIONS;
  protected readonly dayOfMonthOptions = DAY_OF_MONTH_OPTIONS;

  /** Income and expense types (inactive ones only for the edited plan's current type). */
  readonly types = input.required<PlanTypeOption[]>();
  readonly currencies = input.required<Currency[]>();
  readonly wallets = input.required<PlanWalletOption[]>();
  readonly plan = input<PlannedTransaction | null>(null);
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);
  /** Restore the draft saved before «Открыть справочник» (the page reopened this form from `?draft=plan-form`). */
  readonly restoreDraft = input(false);
  /** Only this direction is offered (a group of the saved plan editor, #116); null — both. */
  readonly direction = input<'Income' | 'Expense' | null>(null);
  /** The currency a new plan starts with (the currency of the saved plan, #116); null — the only one, if any. */
  readonly defaultCurrencyId = input<string | null>(null);

  readonly save = output<PlannedTransactionWriteRequest>();
  readonly cancel = output<void>();
  /** A type added with «+ добавить новый» (ADR-0009 §7): the page adds it to its list. */
  readonly typeCreated = output<PlanTypeOption>();

  /** A plan is income or expense only, so the new-type dialog offers just these two behaviors. */
  protected readonly planDirections = computed(() => {
    const direction = this.direction();
    return direction ? ([direction] as const) : (['Expense', 'Income'] as const);
  });
  /** A created type until the `types` input brings it, so the selected value has its label right away. */
  private readonly createdTypes = signal<PlanTypeOption[]>([]);

  private readonly currencyId = signal('');
  private readonly endMode = signal<EndMode>('never');
  private readonly frequency = signal<RecurrenceFrequency>('Monthly');
  readonly repeats = signal(false);
  readonly showDayOfMonth = computed(() => this.repeats() && this.frequency() === 'Monthly');
  readonly intervalHint = computed(() =>
    this.frequency() === 'Monthly'
      ? '1 — каждый месяц, 2 — через месяц и т. д.'
      : this.frequency() === 'Weekly'
        ? '1 — каждую неделю, 2 — через неделю и т. д.'
        : this.frequency() === 'Yearly'
          ? '1 — каждый год, 2 — через год и т. д.'
          : '1 — каждый день, 2 — через день и т. д.',
  );

  readonly typeOptions = computed(() => {
    const currentTypeId = this.plan()?.operationTypeId;
    const types = this.types();
    const pending = this.createdTypes().filter((created) => !types.some((option) => option.type.id === created.type.id));
    return [...types, ...pending].filter((option) => option.type.isActive || option.type.id === currentTypeId);
  });

  /** Any wallet (ADR-0012): the plan's operation is created in the plan currency on the wallet's account of it. */
  readonly walletOptions = computed(() => this.wallets());
  readonly currencyCode = computed(() => this.currencies().find((currency) => currency.id === this.currencyId())?.code ?? '');
  readonly showUntil = computed(() => this.repeats() && this.endMode() === 'until');
  readonly showCount = computed(() => this.repeats() && this.endMode() === 'count');

  private readonly untilAfterStart: ValidatorFn = (control): ValidationErrors | null => {
    const value = control.value as string;
    const start = this.form?.controls.startDate.value;
    return value && start && value < start ? { beforeStart: true } : null;
  };

  readonly form = this.formBuilder.nonNullable.group({
    operationTypeId: ['', Validators.required],
    amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
    currencyId: ['', Validators.required],
    walletId: [''],
    description: ['', Validators.maxLength(500)],
    startDate: [todayIsoDate(), Validators.required],
    repeats: [false],
    frequency: ['Monthly' as RecurrenceFrequency],
    interval: [1, [Validators.required, Validators.min(1), Validators.max(1000), Validators.pattern(/^\d+$/)]],
    dayOfMonth: [String(splitIsoDate(todayIsoDate()).day)],
    endMode: ['never' as EndMode],
    until: [''],
    count: [12, [Validators.required, Validators.min(1), Validators.pattern(/^\d+$/)]],
  });

  constructor() {
    this.form.controls.until.addValidators([Validators.required, this.untilAfterStart]);
    const controls = this.form.controls;
    // The wallet stays when the currency changes: a wallet of any currency fits the plan (ADR-0012, api-design.md).
    controls.currencyId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => this.currencyId.set(id));
    controls.repeats.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => this.repeats.set(value));
    controls.endMode.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => this.endMode.set(value));
    controls.frequency.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => this.frequency.set(value));
    controls.startDate.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((start) => {
      controls.until.updateValueAndValidity({ emitEvent: false });
      // The first date sets the day; the last day of a short month keeps «last day» (and any larger day) as is.
      if (start) {
        const day = splitIsoDate(start).day;
        const current = Number(controls.dayOfMonth.value);
        const keep = isLastDayOfMonth(start) && current > day;
        if (!keep && current !== day) {
          controls.dayOfMonth.setValue(String(day), { emitEvent: false });
        }
      }
    });
    controls.dayOfMonth.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((day) => {
      const start = controls.startDate.value || todayIsoDate();
      const next = nextDateOnDayOfMonth(start, Number(day));
      if (next !== controls.startDate.value) {
        controls.startDate.setValue(next, { emitEvent: false });
        controls.until.updateValueAndValidity({ emitEvent: false });
      }
    });

    effect(() => {
      if (this.isSubmitting()) {
        this.form.disable({ emitEvent: false });
        return;
      }
      this.form.enable({ emitEvent: false });
      // Recurrence fields validate only when they are used.
      for (const [control, active] of [
        [controls.frequency, this.repeats()],
        [controls.interval, this.repeats()],
        [controls.dayOfMonth, this.showDayOfMonth()],
        [controls.endMode, this.repeats()],
        [controls.until, this.showUntil()],
        [controls.count, this.showCount()],
      ] as const) {
        if (!active) {
          control.disable({ emitEvent: false });
        }
      }
    });
  }

  ngOnInit(): void {
    this.fillFromPlan();
    if (this.restoreDraft()) {
      const draft = this.editorReturn.take<ReturnType<typeof this.form.getRawValue>>(PLAN_FORM_DRAFT_KEY);
      if (draft) {
        this.form.patchValue(draft);
      }
    }
  }

  /**
   * «Открыть справочник» in the type selector (issue #65 §6): the entered values are saved, the editor opens, and its
   * «Вернуться к операции» reopens this form (create or the same plan's edit) with them.
   */
  openTypesEditor(direction: OperationTypePickerDirection): void {
    const value = this.form.getRawValue();
    this.editorReturn.open(PLAN_FORM_DRAFT_KEY, value, {
      kind: direction,
      typeId: value.operationTypeId || null,
      reopen: { [PLAN_FORM_DRAFT_PARAM]: this.plan()?.id ?? 'new' },
    });
  }

  private fillFromPlan(): void {
    const plan = this.plan();
    if (!plan) {
      const preferred = this.defaultCurrencyId();
      if (preferred && this.currencies().some((currency) => currency.id === preferred)) {
        this.form.controls.currencyId.setValue(preferred);
      } else if (this.currencies().length === 1) {
        this.form.controls.currencyId.setValue(this.currencies()[0].id);
      }
      return;
    }
    const recurrence = plan.recurrence ?? null;
    this.form.setValue({
      operationTypeId: plan.operationTypeId,
      amount: plan.amount.amount,
      currencyId: plan.amount.currencyId,
      walletId: plan.walletId ?? '',
      description: plan.description ?? '',
      startDate: plan.startDate,
      repeats: recurrence !== null,
      frequency: recurrence?.frequency ?? 'Monthly',
      interval: recurrence?.interval ?? 1,
      dayOfMonth: String(recurrence?.dayOfMonth ?? splitIsoDate(plan.startDate).day),
      endMode: recurrence?.until ? 'until' : recurrence?.count ? 'count' : 'never',
      until: recurrence?.until ?? '',
      count: recurrence?.count ?? 12,
    });
  }

  /** The new type is selected right away; a type of another behavior than Income/Expense is not offered by the dialog. */
  onTypeCreated(created: CreatedOperationType): void {
    const direction = created.behaviorKindCode;
    if (direction !== 'Income' && direction !== 'Expense') {
      return;
    }
    const option: PlanTypeOption = { type: created.operationType, direction };
    this.createdTypes.update((list) => [...list, option]);
    this.typeCreated.emit(option);
    this.form.controls.operationTypeId.setValue(created.operationType.id);
    this.form.controls.operationTypeId.markAsTouched();
  }

  directionLabel(option: PlanTypeOption): string {
    const suffix = option.direction === 'Income' ? 'доход' : 'расход';
    return option.type.isActive ? `${option.type.name} (${suffix})` : `${option.type.name} (${suffix}, деактивирован)`;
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
      operationTypeId: value.operationTypeId,
      amount: value.amount.trim(),
      currencyId: value.currencyId,
      walletId: value.walletId || null,
      description: value.description.trim() || null,
      startDate: value.startDate,
      recurrence: value.repeats
        ? {
            frequency: value.frequency,
            interval: Number(value.interval),
            until: value.endMode === 'until' ? value.until : null,
            count: value.endMode === 'count' ? Number(value.count) : null,
            dayOfMonth: value.frequency === 'Monthly' ? Number(value.dayOfMonth) : null,
          }
        : null,
    });
  }

  typeError(): string | null {
    return fieldError(this.form.controls.operationTypeId, 'Выберите тип операции');
  }

  amountError(): string | null {
    return fieldError(this.form.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
      positiveAmount: 'Сумма должна быть больше нуля',
    });
  }

  currencyError(): string | null {
    return fieldError(this.form.controls.currencyId, 'Выберите валюту');
  }

  intervalError(): string | null {
    return fieldError(this.form.controls.interval, 'Целое число от 1 до 1000');
  }

  untilError(): string | null {
    return fieldError(this.form.controls.until, { required: 'Укажите дату окончания', beforeStart: 'Не раньше даты первого наступления' });
  }

  countError(): string | null {
    return fieldError(this.form.controls.count, 'Целое число от 1');
  }

  walletHint(): string {
    return 'Необязательно. Подставится при исполнении; операция будет в валюте плана на счёте этой валюты (нет счёта — он будет создан)';
  }

}
