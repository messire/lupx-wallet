import { OperationTypePickerComponent, OperationTypePickerDirection } from '@shared/operation-types/operation-type-picker/operation-type-picker.component';
import { OperationTypesEditorReturn } from '@shared/operation-types/operation-types-editor-return';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, effect, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, ValidationErrors, ValidatorFn, Validators } from '@angular/forms';
import { Subject, catchError, debounceTime, map, merge, of, startWith, switchMap } from 'rxjs';
import { amountValidator, compareAmounts, formatAmount, isPositiveAmount, isValidAmount, positiveAmountValidator } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { formatRate, multiplyByRate } from '@shared/money/rate-math';
import { ExpenseSplitPreviewComponent } from '@shared/transfers/expense-split-preview/expense-split-preview.component';
import { ExchangeRatesApiService } from '../../../../data-access/exchange-rates/exchange-rates-api.service';
import { FundSpendingRequest } from '../../../../data-access/funds/funds-api.models';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { ExchangeRatePair } from '../../../../data-access/exchange-rates/exchange-rates-api.models';
import { OperationPartRequest } from '../../../../data-access/operations/operations-api.models';
import { OperationsApiService } from '../../../../data-access/operations/operations-api.service';
import {
  OPERATION_DESCRIPTION_MAX_LENGTH,
  descriptionLengthValidator,
  normalizeDescription,
} from '../../../../data-access/operations/operation-description';
import { SuggestInputComponent } from '@shared/ui/suggest-input/suggest-input.component';
import { SpendingWalletOption, missingAccountHint } from '../../funds.models';
import { formatDateText, todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';

type RateState = { status: 'none' } | { status: 'loading' } | { status: 'ready'; pair: ExchangeRatePair } | { status: 'missing' };

/** A manual rate, when given, is a positive amount; empty means «the current rate». */
const optionalPositiveRateValidator: ValidatorFn = (control): ValidationErrors | null => {
  const value = String(control.value ?? '').trim();
  if (!value) {
    return null;
  }
  return isValidAmount(value) && isPositiveAmount(value) ? null : { rate: true };
};

/**
 * «Расход в счёт фонда» (ADR-0010 В13–В15, POST /funds/{id}/spendings): the server creates a regular expense operation
 * from the chosen wallet with the chosen expense operation type, links it with the fund and releases the fund's reserve
 * on every account the expense touches (not more than the allocation). Since stage 2 (ADR-0012 М8) the wallet may be of
 * any currency and the expense may be in any active currency (the fund currency by default; a missing account is
 * created, К1). In the fund currency the expense counts by the manual rate when given, else by the current rate (shown
 * with its date; question 11 — the remaining amount may then move with the rate). How the expense is taken from the
 * wallet's accounts is previewed below the amount (ADR-0012 §2), and a corrected part rate (М7) is sent as `parts`.
 * Client-side checks mirror the contract (amount > 0 and, converted, ≤ remaining; date ≤ today and not before the
 * account's accounting start); the server stays the source of truth and its error is shown under the form.
 */
/** Key of the fund spending draft saved before «Открыть справочник» (issue #65 §6). */
export const SPENDING_FORM_DRAFT_KEY = 'fund-spending';
/** Query parameter of the return URL: the fund whose spending form reopens. */
export const SPENDING_FORM_DRAFT_PARAM = 'spendFundId';

@Component({
  selector: 'app-spending-form',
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
    SuggestInputComponent,
  ],
  templateUrl: './spending-form.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpendingFormComponent implements OnInit {
  /** Fund spendings and loan payments are expenses: the tree selector of expense types (ADR-0018 §3). */
  protected readonly expenseDirection = ['Expense'] as const;

  private readonly formBuilder = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly exchangeRatesApi = inject(ExchangeRatesApiService);
  private readonly editorReturn = inject(OperationTypesEditorReturn);
  private readonly operationsApi = inject(OperationsApiService);

  /** The fund of the spending: «Открыть справочник» reopens this form for it on return. */
  readonly fundId = input<string | null>(null);
  /** Restore the draft saved before «Открыть справочник» (the page reopened this form from `?draft=fund-spending`). */
  readonly restoreDraft = input(false);

  /** Not archived wallets of any currency. */
  readonly wallets = input.required<SpendingWalletOption[]>();
  /** Active expense operation types. */
  readonly operationTypes = input.required<OperationType[]>();
  /** The fund's `remaining` (target − spent), in the fund currency. */
  readonly remainingAmount = input.required<string>();
  /** The fund currency — the default expense currency. */
  readonly fundCurrencyId = input('');
  /** Code of the fund currency. */
  readonly currencyCode = input('');
  /** Active currencies an expense can be in. */
  readonly currencies = input<Currency[]>([]);
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);

  readonly save = output<FundSpendingRequest>();
  readonly cancel = output<void>();

  private readonly walletId = signal('');
  private readonly currencyId = signal('');
  readonly amount = signal('');
  private readonly manualRate = signal('');
  /** The expense date, for the split preview (accounts whose accounting starts later are not proposed). */
  readonly spendingDate = signal(todayIsoDate());
  /** Explicit parts from the split preview; null — the server splits by itself. */
  private readonly parts = signal<OperationPartRequest[] | null>(null);
  /** False while a rate in the split preview is invalid or a required rate is missing (UC-12, М7). */
  readonly splitValid = signal(true);
  /** The form tried to save: the preview shows a missing required rate as an error. */
  readonly submitAttempted = signal(false);

  readonly maxDate = todayIsoDate();
  readonly selectedWallet = computed(() => this.wallets().find((wallet) => wallet.id === this.walletId()));
  readonly expenseCurrencyId = computed(() => this.currencyId() || this.fundCurrencyId());
  /** The account the expense lands on, else the wallet's date (a new account gets it, К4). */
  readonly minDate = computed(() => {
    const wallet = this.selectedWallet();
    if (!wallet) {
      return null;
    }
    return wallet.accounts.find((account) => account.currencyId === this.expenseCurrencyId())?.accountingStartDate ?? wallet.accountingStartDate;
  });

  /** The wallet has an account of the expense currency (else the date bound is the wallet's: a new account gets it). */
  readonly hasCurrencyAccount = computed(() => !!this.selectedWallet()?.accounts.some((account) => account.currencyId === this.expenseCurrencyId()));

  /** Expense in another currency than the fund's — converted, with an optional manual rate (М8). */
  readonly isOtherCurrency = computed(() => !!this.fundCurrencyId() && this.expenseCurrencyId() !== this.fundCurrencyId());

  /** The current rate expense currency → fund currency (units of the fund currency for 1 unit of the expense one). */
  readonly rateState = signal<RateState>({ status: 'none' });

  /** The expense in the fund currency: by the manual rate, else by the current one; null — unknown. */
  readonly convertedAmount = computed<string | null>(() => this.convert(this.amount()));

  /** `amount` in the fund currency (see {@link convertedAmount}); the validator passes the control's own value. */
  private convert(raw: string): string | null {
    const amount = raw.trim();
    if (!isValidAmount(amount)) {
      return null;
    }
    if (!this.isOtherCurrency()) {
      return amount;
    }
    const manual = this.manualRate().trim();
    if (manual && isValidAmount(manual) && isPositiveAmount(manual)) {
      return multiplyByRate(amount, manual);
    }
    const state = this.rateState();
    return state.status === 'ready' ? multiplyByRate(amount, state.pair.rate) : null;
  }

  private readonly notMoreThanRemaining: ValidatorFn = (control): ValidationErrors | null => {
    const converted = this.convert(String(control.value ?? ''));
    if (converted === null) {
      return null;
    }
    return compareAmounts(converted, this.remainingAmount()) > 0 ? { moreThanRemaining: true } : null;
  };

  /** Without a current rate the server needs a manual one (400 `rate-required`). */
  private readonly rateRequired: ValidatorFn = (control): ValidationErrors | null =>
    this.isOtherCurrency() && this.rateState().status === 'missing' && !String(control.value ?? '').trim() ? { rateRequired: true } : null;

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
    currencyId: [''],
    amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
    manualRate: ['', [optionalPositiveRateValidator]],
    spendingDate: [todayIsoDate(), Validators.required],
    /** Critic N8 (issue #130): the optional description of the created expense, the same rules as in the operation form. */
    description: ['', descriptionLengthValidator],
  });

  /** Descriptions already used in the chosen expense type (GET /operations/description-suggestions). */
  readonly descriptionSuggestions = signal<string[]>([]);
  /** Suggestions are asked for only after the field got focus once (no request for a form that never uses it). */
  private descriptionEngaged = false;
  private readonly suggestionRequests = new Subject<void>();

  constructor() {
    // Attached after construction: the validators read required inputs, which are not set during field init (NG0950).
    this.form.controls.amount.addValidators(this.notMoreThanRemaining);
    this.form.controls.spendingDate.addValidators(this.dateRange);
    this.form.controls.manualRate.addValidators(this.rateRequired);
    const controls = this.form.controls;
    controls.walletId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => this.walletId.set(id));
    controls.currencyId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => {
      this.currencyId.set(id);
      // A manual rate belongs to the previous currency.
      controls.manualRate.setValue('');
    });
    controls.amount.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => this.amount.set(value));
    controls.manualRate.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => this.manualRate.set(value));
    controls.spendingDate.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => this.spendingDate.set(value));

    // The suggestions follow the expense type and the typed text; a newer request cancels an older one (switchMap).
    controls.operationTypeId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      this.descriptionSuggestions.set([]);
      if (this.descriptionEngaged) {
        this.suggestionRequests.next();
      }
    });
    merge(this.suggestionRequests, controls.description.valueChanges.pipe(debounceTime(200)))
      .pipe(
        switchMap(() => {
          const typeId = controls.operationTypeId.value;
          return this.descriptionEngaged && typeId
            ? this.operationsApi.descriptionSuggestions(typeId, controls.description.value ?? '').pipe(catchError(() => of<string[]>([])))
            : of<string[]>([]);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((suggestions) => this.descriptionSuggestions.set(suggestions));

    effect(() => {
      this.minDate();
      this.convertedAmount();
      this.remainingAmount();
      this.form.controls.spendingDate.updateValueAndValidity({ emitEvent: false });
      this.form.controls.amount.updateValueAndValidity({ emitEvent: false });
    });

    effect(() => {
      this.rateState();
      this.isOtherCurrency();
      this.form.controls.manualRate.updateValueAndValidity({ emitEvent: false });
    });

    effect(() => {
      if (this.isSubmitting()) {
        this.form.disable({ emitEvent: false });
      } else {
        this.form.enable({ emitEvent: false });
      }
    });

    toObservable(computed(() => (this.isOtherCurrency() ? `${this.expenseCurrencyId()}|${this.fundCurrencyId()}` : '')))
      .pipe(
        switchMap((key) => {
          if (!key) {
            return of<RateState>({ status: 'none' });
          }
          const [from, to] = key.split('|');
          return this.exchangeRatesApi.getRate(from, to).pipe(
            map((pair): RateState => ({ status: 'ready', pair })),
            catchError(() => of<RateState>({ status: 'missing' })),
            startWith<RateState>({ status: 'loading' }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((state) => this.rateState.set(state));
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
    this.form.controls.currencyId.setValue(this.fundCurrencyId());
    if (this.restoreDraft()) {
      const draft = this.editorReturn.take<ReturnType<typeof this.form.getRawValue>>(SPENDING_FORM_DRAFT_KEY);
      if (draft) {
        // Key order of the form: the currency before the manual rate, which a currency change clears.
        this.form.patchValue(draft);
      }
    }
  }

  /** «Открыть справочник» in the type selector (issue #65 §6): the values are kept and this form reopens on return. */
  openTypesEditor(direction: OperationTypePickerDirection): void {
    const fundId = this.fundId();
    if (!fundId) {
      return;
    }
    const value = this.form.getRawValue();
    this.editorReturn.open(SPENDING_FORM_DRAFT_KEY, value, {
      kind: direction,
      typeId: value.operationTypeId || null,
      reopen: { [SPENDING_FORM_DRAFT_PARAM]: fundId },
    });
  }

  onSplitValidChange(valid: boolean): void {
    this.splitValid.set(valid);
  }

  onPartsChange(parts: OperationPartRequest[] | null): void {
    this.parts.set(parts);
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
    const manualRate = value.manualRate.trim();
    const request: FundSpendingRequest = {
      walletId: value.walletId,
      operationTypeId: value.operationTypeId,
      amount: value.amount.trim(),
      spendingDate: value.spendingDate,
    };
    const description = normalizeDescription(value.description);
    if (description) {
      request.description = description;
    }
    if (this.isOtherCurrency()) {
      request.currencyId = this.expenseCurrencyId();
      if (manualRate) {
        request.manualRate = manualRate;
      }
    }
    const parts = this.parts();
    if (parts) {
      request.parts = parts;
    }
    this.save.emit(request);
  }

  remainingLabel(): string {
    return `Осталось до цели: ${formatAmount(this.remainingAmount(), this.currencyCode())} ${this.currencyCode()}`.trim();
  }

  /** «Основная карта — резерв 200.00 USD» for a wallet holding the fund's reserve. */
  walletLabel(wallet: SpendingWalletOption): string {
    return wallet.reserved && isPositiveAmount(wallet.reserved)
      ? `${wallet.name} — резерв ${formatAmount(wallet.reserved, this.currencyCode())} ${this.currencyCode()}`.trim()
      : wallet.name;
  }

  expenseCurrencyCode(): string {
    return this.codeOf(this.expenseCurrencyId());
  }

  walletError(): string | null {
    return fieldError(this.form.controls.walletId, 'Выберите кошелёк');
  }

  walletHint(): string | null {
    return this.wallets().length === 0 ? 'Нет кошельков' : null;
  }

  currencyHint(): string | null {
    return missingAccountHint(this.selectedWallet(), this.expenseCurrencyId(), this.expenseCurrencyCode());
  }

  typeError(): string | null {
    return fieldError(this.form.controls.operationTypeId, 'Выберите тип расхода');
  }

  typeHint(): string | null {
    return null;
  }

  amountError(): string | null {
    return fieldError(this.form.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
      positiveAmount: 'Сумма должна быть больше нуля',
      moreThanRemaining: this.isOtherCurrency()
        ? `В пересчёте сумма больше остатка до цели (${formatAmount(this.remainingAmount(), this.currencyCode())} ${this.currencyCode()})`
        : `Сумма не может превышать остаток до цели (${formatAmount(this.remainingAmount(), this.currencyCode())} ${this.currencyCode()})`,
    });
  }

  manualRateError(): string | null {
    return fieldError(this.form.controls.manualRate, {
      rate: 'Курс — положительное число, например 0.92',
      rateRequired: `Курса ${this.expenseCurrencyCode()} → ${this.currencyCode()} нет — укажите его`,
    });
  }

  /** The current rate under the manual rate field: «Текущий курс: 1 USD = 0.92 EUR на 01.12.2026». */
  manualRateHint(): string {
    const state = this.rateState();
    const from = this.expenseCurrencyCode();
    const to = this.currencyCode();
    switch (state.status) {
      case 'loading':
        return 'Загружаем текущий курс…';
      case 'ready':
        return `Пусто — по текущему курсу: 1 ${from} = ${formatRate(state.pair.rate)} ${to} на ${formatDateText(state.pair.ratesAsOfDate)}`;
      case 'missing':
        return `Курса ${from} → ${to} нет — укажите курс вручную`;
      default:
        return '';
    }
  }

  /** «В валюте фонда: 138.00 EUR (по вашему курсу)» — what the fund will count. */
  convertedText(): string | null {
    if (!this.isOtherCurrency()) {
      return null;
    }
    const converted = this.convertedAmount();
    if (converted === null) {
      return null;
    }
    const manual = this.manualRate().trim() !== '' && this.form.controls.manualRate.valid;
    return `В валюте фонда: ${formatAmount(converted, this.currencyCode())} ${this.currencyCode()} (${manual ? 'по вашему курсу' : 'по текущему курсу, может измениться вместе с ним'})`;
  }

  /** Too long is shown at once (no silent cut, issue #130). */
  descriptionError(): string | null {
    const error = this.form.controls.description.errors?.['descriptionLength'] as { actual: number } | undefined;
    return error ? `Не длиннее ${OPERATION_DESCRIPTION_MAX_LENGTH} символов — сейчас ${error.actual}` : null;
  }

  /** The description field got focus: from now on the suggestions of the expense type are kept up to date. */
  onDescriptionFocused(): void {
    this.descriptionEngaged = true;
    this.suggestionRequests.next();
  }

  dateError(): string | null {
    return fieldError(this.form.controls.spendingDate, {
      required: 'Укажите дату',
      tooEarly: `Дата не может быть раньше ${formatDateText(this.minDate() ?? '')} — ${this.hasCurrencyAccount() ? 'начала учёта счёта' : 'начала учёта кошелька'}`,
      tooLate: `Дата не может быть позже ${formatDateText(this.maxDate)}`,
    });
  }

  walletAccounts(): { id: string; currencyId: string }[] {
    return this.selectedWallet()?.accounts ?? [];
  }

  private codeOf(currencyId: string): string {
    if (currencyId === this.fundCurrencyId() && this.currencyCode()) {
      return this.currencyCode();
    }
    return this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
  }
}
