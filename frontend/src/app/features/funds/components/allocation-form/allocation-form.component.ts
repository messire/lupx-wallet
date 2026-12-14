import { HttpErrorResponse } from '@angular/common/http';
import { currencyFractionDigits } from '@shared/money/currency-precision';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, effect, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, ValidationErrors, ValidatorFn, Validators } from '@angular/forms';
import { catchError, map, of, startWith, switchMap } from 'rxjs';
import { amountValidator, compareAmounts, formatAmount, isValidAmount, positiveAmountValidator } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { formatRate, multiplyByRate } from '@shared/money/rate-math';
import { ExchangeRatesApiService } from '../../../../data-access/exchange-rates/exchange-rates-api.service';
import { FundAllocationRequest } from '../../../../data-access/funds/funds-api.models';
import { ExchangeRatePair } from '../../../../data-access/exchange-rates/exchange-rates-api.models';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';

/**
 * An account for a reserve/release: `available` is its free funds (reserve) or this fund's allocation on it (release),
 * in the account currency.
 */
export interface AllocationAccountOption {
  /** The account id. */
  id: string;
  walletId: string;
  /** «Наличные · USD». */
  label: string;
  currencyId: string;
  currencyCode: string;
  available: string;
}

type RateState =
  | { status: 'none' }
  | { status: 'loading' }
  | { status: 'ready'; pair: ExchangeRatePair }
  | { status: 'missing' }
  | { status: 'error' };

/**
 * Reserve money of an account in a fund, or release a reserve (#7, ADR-0010 §4, В7; ADR-0012 М3). The account may be
 * in any currency: the amount is in the account currency and is kept in it; the fund counts it in its own currency at
 * the current rate, shown here with the rate date (question 9). The balance does not change. A reserve may not exceed
 * the account's free funds (balance − reserves of all active funds on it), a release — the fund's allocation on that
 * account; both are shown next to the account and checked here, the server re-checks (409).
 */
@Component({
  selector: 'app-allocation-form',
  standalone: true,
  imports: [ReactiveFormsModule, ButtonComponent, FieldComponent, FieldControlDirective, AmountInputDirective, SelectComponent, SelectOptionDirective],
  templateUrl: './allocation-form.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AllocationFormComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly exchangeRatesApi = inject(ExchangeRatesApiService);

  readonly mode = input<'reserve' | 'release'>('reserve');
  readonly accounts = input.required<AllocationAccountOption[]>();
  /** The fund currency — the reserve is shown converted into it. */
  readonly fundCurrencyId = input('');
  /** Code of the fund currency. */
  readonly currencyCode = input('');
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);

  readonly save = output<FundAllocationRequest>();
  readonly cancel = output<void>();

  private readonly accountId = signal('');
  private readonly amount = signal('');
  readonly selectedAccount = computed(() => this.accounts().find((account) => account.id === this.accountId()) ?? null);

  /** The current rate account currency → fund currency, when they differ. */
  readonly rateState = signal<RateState>({ status: 'none' });

  private readonly notMoreThanAvailable: ValidatorFn = (control): ValidationErrors | null => {
    const value = String(control.value ?? '').trim();
    const account = this.selectedAccount();
    if (!account || !value || !isValidAmount(value)) {
      return null;
    }
    return compareAmounts(value, account.available) > 0 ? { moreThanAvailable: true } : null;
  };

  readonly form = this.formBuilder.nonNullable.group({
    accountId: ['', Validators.required],
    amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
  });

  constructor() {
    this.form.controls.amount.addValidators(this.notMoreThanAvailable);
    this.form.controls.accountId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => this.accountId.set(id));
    this.form.controls.amount.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => this.amount.set(value));
    effect(() => {
      this.selectedAccount();
      this.form.controls.amount.updateValueAndValidity({ emitEvent: false });
    });
    effect(() => {
      if (this.isSubmitting()) {
        this.form.disable({ emitEvent: false });
      } else {
        this.form.enable({ emitEvent: false });
      }
    });

    toObservable(
      computed(() => {
        const from = this.selectedAccount()?.currencyId;
        const to = this.fundCurrencyId();
        return from && to && from !== to ? `${from}|${to}` : '';
      }),
    )
      .pipe(
        switchMap((key) => {
          if (!key) {
            return of<RateState>({ status: 'none' });
          }
          const [from, to] = key.split('|');
          return this.exchangeRatesApi.getRate(from, to).pipe(
            map((pair): RateState => ({ status: 'ready', pair })),
            // 404 — no rate for the pair; any other failure reads the same here: the reserve is still allowed.
            catchError((error: unknown) =>
              of<RateState>(error instanceof HttpErrorResponse && error.status !== 404 ? { status: 'error' } : { status: 'missing' }),
            ),
            startWith<RateState>({ status: 'loading' }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((state) => this.rateState.set(state));
  }

  ngOnInit(): void {
    const accounts = this.accounts();
    if (accounts.length === 1) {
      this.form.controls.accountId.setValue(accounts[0].id);
    }
  }

  /** "Всё доступное" — fills the whole free amount / allocation. */
  fillAvailable(): void {
    const account = this.selectedAccount();
    if (account) {
      this.form.controls.amount.setValue(account.available);
      this.form.controls.amount.markAsTouched();
    }
  }

  /** The amount field's currency: the account's (a reserve is kept in it). */
  amountCurrencyCode(): string {
    return this.selectedAccount()?.currencyCode ?? '';
  }

  availableHint(): string | null {
    const account = this.selectedAccount();
    if (!account) {
      return this.accounts().length === 0 ? this.emptyText() : null;
    }
    const prefix = this.mode() === 'reserve' ? 'Свободно на счёте' : 'Зарезервировано на этом счёте';
    return `${prefix}: ${formatAmount(account.available, account.currencyCode)} ${account.currencyCode}`;
  }

  /**
   * «≈ 92.00 EUR в валюте фонда по курсу 1 USD = 0.92 EUR на 01.12.2026» — the reserve as the fund will count it now;
   * it changes with the rate (question 9).
   */
  conversionText(): string | null {
    const account = this.selectedAccount();
    if (!account || account.currencyId === this.fundCurrencyId()) {
      return null;
    }
    const state = this.rateState();
    if (state.status === 'loading') {
      return 'Загружаем курс…';
    }
    if (state.status === 'missing') {
      return `Курса ${account.currencyCode} → ${this.currencyCode()} пока нет — резерв войдёт в фонд, когда курс появится`;
    }
    if (state.status === 'error') {
      return 'Не удалось загрузить курс — резерв в валюте фонда посчитается позже';
    }
    if (state.status !== 'ready') {
      return null;
    }
    const rateText = `1 ${account.currencyCode} = ${formatRate(state.pair.rate)} ${this.currencyCode()} на ${formatDateText(state.pair.ratesAsOfDate)}`;
    const amount = this.amount().trim();
    const converted = isValidAmount(amount) ? multiplyByRate(amount, state.pair.rate, currencyFractionDigits(this.currencyCode())) : null;
    return converted
      ? `≈ ${formatAmount(converted, this.currencyCode())} ${this.currencyCode()} в валюте фонда по курсу ${rateText}; сумма в фонде меняется вместе с курсом`
      : `В валюту фонда — по текущему курсу: ${rateText}`;
  }

  emptyText(): string {
    return this.mode() === 'reserve' ? 'Нет счетов, с которых можно зарезервировать' : 'В фонде нет резервов';
  }

  canFillAvailable(): boolean {
    const account = this.selectedAccount();
    return !!account && compareAmounts(account.available, '0') > 0;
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
    this.save.emit({ accountId: value.accountId, amount: value.amount.trim() });
  }

  accountError(): string | null {
    return fieldError(this.form.controls.accountId, 'Выберите счёт');
  }

  amountError(): string | null {
    const account = this.selectedAccount();
    const available = `${formatAmount(account?.available ?? '0', account?.currencyCode)} ${account?.currencyCode ?? ''}`.trim();
    return fieldError(this.form.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
      positiveAmount: 'Сумма должна быть больше нуля',
      moreThanAvailable: this.mode() === 'reserve' ? `Не больше свободных средств счёта (${available})` : `Не больше резерва на этом счёте (${available})`,
    });
  }
}
