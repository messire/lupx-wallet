import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { fieldError } from '@shared/forms/field-error';
import { amountValidator, compareAmounts, positiveAmountValidator } from '@shared/money/money';
import { spendingMoney } from '@shared/spending-plans/spending-plan-text';
import { OperationTypePickerComponent } from '@shared/operation-types/operation-type-picker/operation-type-picker.component';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import { Currency } from '../../../../data-access/reference-data/reference-data-api.models';
import { SpendingPlan, SpendingPlanScopeWallet } from '../../../../data-access/spending-plans/spending-plans-api.models';
import { SpendingPlanFormValue, spendingPeriodError, spendingPeriodValidator } from '../../spending/spending-plan-form.logic';

/** A wallet offered by the form (archived ones only when already in the plan). */
export interface SpendingWalletOption {
  readonly id: string;
  readonly name: string;
  readonly isArchived: boolean;
}

/** State of «Взять доступный остаток» (the page runs the request). */
export type SpendingAvailableState =
  | { readonly status: 'loading' }
  | { readonly status: 'error'; readonly message: string }
  | { readonly status: 'ready'; readonly amount: string; readonly partial: boolean; readonly request: SpendingAvailableRequest };

/** What «Взять доступный остаток» asks for: the plan currency and the selected wallets (none — all). */
export interface SpendingAvailableRequest {
  readonly currencyId: string;
  readonly walletIds: readonly string[];
}

/**
 * Create/edit form of a spending plan (issue #67, ADR-0019 §2, §3, §7, §8): name, currency, amount (or the free funds
 * of the selected wallets, filled in for the user to see and save), an optional period (both dates or none — none means
 * today … the end of the month), wallets (none — all) and expense types from the shared tree selector (none — all
 * expenses; a type counts with its subtypes). A plan finished early changes only its name.
 */
@Component({
  selector: 'app-spending-plan-form',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    BadgeComponent,
    ButtonComponent,
    DateInputComponent,
    FieldComponent,
    FieldControlDirective, AmountInputDirective,
    IconComponent,
    OperationTypePickerComponent,
    SelectComponent,
    SelectOptionDirective,
  ],
  templateUrl: './spending-plan-form.component.html',
  styleUrl: './spending-plan-form.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpendingPlanFormComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly types = inject(OperationTypesStore);

  readonly plan = input<SpendingPlan | null>(null);
  readonly currencies = input.required<readonly Currency[]>();
  readonly wallets = input.required<readonly SpendingWalletOption[]>();
  /** Scope wallets of the edited plan from the read model (names of deleted wallets). */
  readonly scopeWallets = input<readonly SpendingPlanScopeWallet[]>([]);
  readonly available = input<SpendingAvailableState | null>(null);
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);

  readonly save = output<SpendingPlanFormValue>();
  readonly cancel = output<void>();
  readonly availableRequested = output<SpendingAvailableRequest>();

  readonly form = this.formBuilder.nonNullable.group(
    {
      name: ['', Validators.required],
      currencyId: ['', Validators.required],
      amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
      startDate: [''],
      endDate: [''],
    },
    { validators: spendingPeriodValidator(() => this.plan() !== null) },
  );
  /** The tree selector adds a type to the list and is cleared again. */
  readonly typePicker = new FormControl('', { nonNullable: true });

  readonly walletIds = signal<readonly string[]>([]);
  readonly operationTypeIds = signal<readonly string[]>([]);
  private readonly currencyId = signal('');
  private readonly dates = signal({ start: '', end: '' });
  /** Error of the period group, re-read on every form change. */
  readonly periodError = signal<string | null>(null);
  readonly submitted = signal(false);

  /** A plan finished early: only the name changes (ADR-0019 §8). */
  readonly nameOnly = computed(() => !!this.plan()?.finishedOn);
  readonly currencyCode = computed(() => this.currencies().find((currency) => currency.id === this.currencyId())?.code ?? '');
  readonly noDates = computed(() => !this.dates().start && !this.dates().end);

  /** Active wallets, plus archived / deleted ones that are already in the plan (they can only be removed). */
  readonly walletOptions = computed(() => {
    const selected = new Set(this.walletIds());
    const known = new Map(this.wallets().map((wallet) => [wallet.id, wallet]));
    const options = this.wallets()
      .filter((wallet) => !wallet.isArchived || selected.has(wallet.id))
      .map((wallet) => ({ id: wallet.id, label: wallet.isArchived ? `${wallet.name} · в архиве` : wallet.name }));
    const deleted = this.scopeWallets()
      .filter((wallet) => !known.has(wallet.id) && selected.has(wallet.id))
      .map((wallet) => ({ id: wallet.id, label: `${wallet.name ? wallet.name + ' · ' : ''}удалённый кошелёк` }));
    const unknown = [...selected]
      .filter((id) => !known.has(id) && !deleted.some((wallet) => wallet.id === id))
      .map((id) => ({ id, label: 'удалённый кошелёк' }));
    return [...options, ...deleted, ...unknown];
  });

  readonly typeChips = computed(() => {
    this.types.all();
    return this.operationTypeIds().map((id) => {
      const type = this.types.byId(id);
      const path = this.types.path(id, 'Тип');
      return { id, label: type && !type.isActive ? `${path} · в архиве` : path };
    });
  });

  /** The answer of «Взять доступный остаток» for the currency and wallets now in the form; an answer to older ones is ignored. */
  private readonly currentAvailable = computed(() => {
    const state = this.available();
    return state?.status === 'ready' && this.isCurrentRequest(state.request) ? state : null;
  });

  readonly availableHint = computed(() => (this.currentAvailable()?.partial ? 'неполные данные' : null));

  /** No free funds (zero or negative): the value is shown next to the button, the amount field is left as it is. */
  readonly noFreeFundsText = computed(() => {
    const state = this.currentAvailable();
    return state && !hasFreeFunds(state.amount) ? `нет свободных средств: ${spendingMoney(state.amount, this.currencyCode())}` : null;
  });

  constructor() {
    const controls = this.form.controls;
    controls.currencyId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => this.currencyId.set(id));
    this.form.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      this.dates.set({ start: controls.startDate.value, end: controls.endDate.value });
      this.updatePeriodError();
    });
    this.typePicker.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => {
      if (id) {
        this.operationTypeIds.update((ids) => (ids.includes(id) ? ids : [...ids, id]));
        this.typePicker.setValue('', { emitEvent: false });
      }
    });

    // The free funds came back: fill them in (the user sees and saves them, ADR-0019 §7).
    effect(() => {
      const state = this.available();
      // Inputs read untracked: changing the currency or wallets later neither applies nor re-applies an old answer.
      if (state?.status === 'ready' && hasFreeFunds(state.amount) && untracked(() => this.isCurrentRequest(state.request))) {
        untracked(() => {
          controls.amount.setValue(state.amount);
          controls.amount.markAsTouched();
        });
      }
    });

    effect(() => {
      const busy = this.isSubmitting();
      const nameOnly = this.nameOnly();
      untracked(() => {
        if (busy) {
          this.form.disable({ emitEvent: false });
          this.typePicker.disable({ emitEvent: false });
          return;
        }
        this.form.enable({ emitEvent: false });
        this.typePicker.enable({ emitEvent: false });
        if (nameOnly) {
          for (const name of ['currencyId', 'amount', 'startDate', 'endDate'] as const) {
            controls[name].disable({ emitEvent: false });
          }
          this.typePicker.disable({ emitEvent: false });
        }
      });
    });
  }

  ngOnInit(): void {
    this.types.ensureLoaded();
    const plan = this.plan();
    if (plan) {
      this.form.setValue({ name: plan.name, currencyId: plan.currencyId, amount: plan.amount, startDate: plan.startDate, endDate: plan.endDate });
      this.walletIds.set([...plan.walletIds]);
      this.operationTypeIds.set([...plan.operationTypeIds]);
    } else if (this.currencies().length === 1) {
      this.form.controls.currencyId.setValue(this.currencies()[0].id);
    }
    this.currencyId.set(this.form.controls.currencyId.value);
  }

  toggleWallet(id: string, checked: boolean): void {
    this.walletIds.update((ids) => (checked ? (ids.includes(id) ? ids : [...ids, id]) : ids.filter((item) => item !== id)));
  }

  isWalletSelected(id: string): boolean {
    return this.walletIds().includes(id);
  }

  removeType(id: string): void {
    this.operationTypeIds.update((ids) => ids.filter((item) => item !== id));
  }

  private isCurrentRequest(request: SpendingAvailableRequest): boolean {
    const walletIds = this.walletIds();
    return (
      request.currencyId === this.currencyId() &&
      request.walletIds.length === walletIds.length &&
      request.walletIds.every((id) => walletIds.includes(id))
    );
  }

  requestAvailable(): void {
    const currencyId = this.form.controls.currencyId.value;
    if (!currencyId) {
      this.form.controls.currencyId.markAsTouched();
      return;
    }
    this.availableRequested.emit({ currencyId, walletIds: [...this.walletIds()] });
  }

  submit(): void {
    if (this.isSubmitting()) {
      return;
    }
    this.submitted.set(true);
    this.updatePeriodError();
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    this.save.emit({ ...value, walletIds: [...this.walletIds()], operationTypeIds: [...this.operationTypeIds()] });
  }

  nameError(): string | null {
    return fieldError(this.form.controls.name, 'Укажите название');
  }

  currencyError(): string | null {
    return fieldError(this.form.controls.currencyId, 'Выберите валюту');
  }

  amountError(): string | null {
    return fieldError(this.form.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
      positiveAmount: 'Сумма больше нуля',
    });
  }

  private updatePeriodError(): void {
    const controls = this.form.controls;
    // Shown after leaving a date field or on submit, not while the first date is being typed.
    const show = this.submitted() || controls.startDate.touched || controls.endDate.touched;
    this.periodError.set(show ? spendingPeriodError(this.form.errors) : null);
  }

  onDateBlur(): void {
    this.updatePeriodError();
  }
}

/** A positive amount of free funds can be the plan amount (`amount > 0`); zero or a negative one cannot. */
function hasFreeFunds(amount: string): boolean {
  return compareAmounts(amount.trim(), '0') > 0;
}
