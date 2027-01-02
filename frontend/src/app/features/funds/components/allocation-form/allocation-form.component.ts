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

/** An account of a wallet for an addressed reserve: `available` — its free funds in the account currency. */
export interface AllocationAccountOption {
  /** The account id. */
  id: string;
  walletId: string;
  /** «USD» (the wallet is chosen separately). */
  label: string;
  currencyId: string;
  currencyCode: string;
  available: string;
}

/**
 * A wallet for a reserve (ADR-0032 §2): its active accounts, the currency of the primary account (the default currency of
 * the reserve, ADR-0032 §1) and the wallet's free funds in it (null — unknown).
 */
export interface AllocationWalletOption {
  id: string;
  label: string;
  primaryCurrencyId: string;
  free: string | null;
  accounts: AllocationAccountOption[];
}

export interface AllocationCurrencyOption {
  id: string;
  code: string;
}

/** A position of the fund to release (ADR-0032 §4, #161): `available` — its nominal in the position currency. */
export interface AllocationPositionOption {
  /** The position (allocation) id. */
  id: string;
  /** «Карта · весь кошелёк · EUR». */
  label: string;
  currencyId: string;
  currencyCode: string;
  available: string;
}

/** The value of «Счёт» for the position of the whole wallet (no account). */
export const WHOLE_WALLET = '';

type RateState =
  | { status: 'none' }
  | { status: 'loading' }
  | { status: 'ready'; pair: ExchangeRatePair }
  | { status: 'missing' }
  | { status: 'error' };

/**
 * Reserve money in a fund, or release a reserve position (#7, ADR-0010 §4; ADR-0032 §2, §4; #161). A reserve needs a wallet,
 * an amount and a currency: «Счёт» is optional and «Весь кошелёк» by default (even with one account); the currency defaults to
 * the primary account's (or the chosen account's) until the user picks one, and needs no account of it. Changing the wallet
 * resets an account of another wallet. A release names the position by id and is in the position currency. The amount is
 * shown converted into the fund currency at the current rate. Known limits (wallet free funds in its currency, the position
 * nominal) are checked here; the account's free funds are only shown — whole-wallet reserves it covers may move (ADR-0032 §3);
 * the server re-checks the coverage of ADR-0032 §3 (409).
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
  /** Reserve: active wallets with their active accounts. */
  readonly wallets = input<AllocationWalletOption[]>([]);
  /** Reserve: the currencies a reserve may be in. */
  readonly currencies = input<AllocationCurrencyOption[]>([]);
  /** Release: the fund's positions. */
  readonly positions = input<AllocationPositionOption[]>([]);
  /** The fund currency — the reserve is shown converted into it. */
  readonly fundCurrencyId = input('');
  /** Code of the fund currency. */
  readonly currencyCode = input('');
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);

  readonly save = output<FundAllocationRequest>();
  readonly cancel = output<void>();

  readonly wholeWallet = WHOLE_WALLET;

  private readonly walletId = signal('');
  private readonly accountId = signal(WHOLE_WALLET);
  private readonly currencyId = signal('');
  private readonly positionId = signal('');
  private readonly amount = signal('');

  readonly selectedWallet = computed(() => this.wallets().find((wallet) => wallet.id === this.walletId()) ?? null);
  readonly walletAccounts = computed(() => this.selectedWallet()?.accounts ?? []);
  readonly selectedAccount = computed(() => this.walletAccounts().find((account) => account.id === this.accountId()) ?? null);
  readonly selectedPosition = computed(() => this.positions().find((position) => position.id === this.positionId()) ?? null);

  /** The currency of the amount: the chosen one (reserve) or the position's (release). */
  readonly positionCurrencyId = computed(() =>
    this.mode() === 'release' ? (this.selectedPosition()?.currencyId ?? '') : this.currencyId(),
  );

  /** The known limit in the position currency: the nominal (release), the account's or the wallet's free funds (reserve). */
  readonly limit = computed<{ amount: string; code: string; text: string } | null>(() => {
    if (this.mode() === 'release') {
      const position = this.selectedPosition();
      return position ? { amount: position.available, code: position.currencyCode, text: 'Зарезервировано' } : null;
    }
    const currencyId = this.currencyId();
    const code = this.codeOf(currencyId);
    const account = this.selectedAccount();
    if (account) {
      return account.currencyId === currencyId ? { amount: account.available, code, text: 'Свободно на счёте' } : null;
    }
    const wallet = this.selectedWallet();
    return wallet && wallet.free !== null && wallet.primaryCurrencyId === currencyId
      ? { amount: wallet.free, code, text: 'Свободно в кошельке' }
      : null;
  });

  /** The current rate position currency → fund currency, when they differ. */
  readonly rateState = signal<RateState>({ status: 'none' });

  /**
   * The limit the amount is checked against here. An addressed reserve is not limited by the account's free funds: they are
   * net of the parts of whole-wallet reserves the account covers now, and those parts move to other accounts (ADR-0032 §3,
   * example 2 of §5) — only the server's coverage check knows whether they can (409).
   */
  private readonly checkedLimit = computed(() => (this.mode() === 'reserve' && this.selectedAccount() ? null : this.limit()));

  private readonly notMoreThanAvailable: ValidatorFn = (control): ValidationErrors | null => {
    const value = String(control.value ?? '').trim();
    const limit = this.checkedLimit();
    if (!limit || !value || !isValidAmount(value)) {
      return null;
    }
    return compareAmounts(value, limit.amount) > 0 ? { moreThanAvailable: true } : null;
  };

  readonly form = this.formBuilder.nonNullable.group({
    walletId: [''],
    accountId: [WHOLE_WALLET as string],
    currencyId: [''],
    positionId: [''],
    amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
  });

  constructor() {
    this.form.controls.amount.addValidators(this.notMoreThanAvailable);
    const controls = this.form.controls;
    controls.walletId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => this.onWalletChanged(id));
    controls.accountId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => this.onAccountChanged(id));
    controls.currencyId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => this.currencyId.set(id));
    controls.positionId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => this.positionId.set(id));
    controls.amount.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => this.amount.set(value));
    effect(() => {
      this.checkedLimit();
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
        const from = this.positionCurrencyId();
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
    const controls = this.form.controls;
    if (this.mode() === 'release') {
      controls.positionId.addValidators(Validators.required);
      const positions = this.positions();
      if (positions.length === 1) {
        controls.positionId.setValue(positions[0].id);
      }
      return;
    }
    controls.walletId.addValidators(Validators.required);
    controls.currencyId.addValidators(Validators.required);
    const wallets = this.wallets();
    if (wallets.length === 1) {
      controls.walletId.setValue(wallets[0].id);
    }
  }

  /**
   * ADR-0032 §2: an account of another wallet is reset to «Весь кошелёк»; a currency the user has not picked follows the
   * primary account of the new wallet (an explicit choice is kept).
   */
  private onWalletChanged(id: string): void {
    this.walletId.set(id);
    const controls = this.form.controls;
    if (!this.walletAccounts().some((account) => account.id === controls.accountId.value)) {
      controls.accountId.setValue(WHOLE_WALLET);
    }
    this.applyDefaultCurrency();
  }

  private onAccountChanged(id: string): void {
    this.accountId.set(id);
    this.applyDefaultCurrency();
  }

  /** The default currency — of the chosen account, else of the primary account — unless the user picked one. */
  private applyDefaultCurrency(): void {
    const control = this.form.controls.currencyId;
    if (control.dirty) {
      return;
    }
    const currencyId = this.selectedAccount()?.currencyId ?? this.selectedWallet()?.primaryCurrencyId ?? '';
    if (control.value !== currencyId) {
      control.setValue(currencyId);
    }
  }

  private codeOf(currencyId: string): string {
    return this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
  }

  /** «Всё свободное» / «Весь резерв» — fills the known limit. */
  fillAvailable(): void {
    const limit = this.limit();
    if (limit) {
      this.form.controls.amount.setValue(limit.amount);
      this.form.controls.amount.markAsTouched();
    }
  }

  /** The amount field's currency: the position's (a reserve is kept in it). */
  amountCurrencyCode(): string {
    return this.mode() === 'release' ? (this.selectedPosition()?.currencyCode ?? '') : this.codeOf(this.currencyId());
  }

  availableHint(): string | null {
    const limit = this.limit();
    return limit ? `${limit.text}: ${formatAmount(limit.amount, limit.code)} ${limit.code}` : null;
  }

  /**
   * «≈ 92.00 EUR в валюте фонда по курсу 1 USD = 0.92 EUR на 01.12.2026» — the reserve as the fund will count it now;
   * it changes with the rate (question 9).
   */
  conversionText(): string | null {
    const currencyId = this.positionCurrencyId();
    const code = this.amountCurrencyCode();
    if (!currencyId || currencyId === this.fundCurrencyId()) {
      return null;
    }
    const state = this.rateState();
    if (state.status === 'loading') {
      return 'Загружаем курс…';
    }
    if (state.status === 'missing') {
      return `Курса ${code} → ${this.currencyCode()} пока нет — резерв войдёт в фонд, когда курс появится`;
    }
    if (state.status === 'error') {
      return 'Не удалось загрузить курс — резерв в валюте фонда посчитается позже';
    }
    if (state.status !== 'ready') {
      return null;
    }
    const rateText = `1 ${code} = ${formatRate(state.pair.rate)} ${this.currencyCode()} на ${formatDateText(state.pair.ratesAsOfDate)}`;
    const amount = this.amount().trim();
    const converted = isValidAmount(amount) ? multiplyByRate(amount, state.pair.rate, currencyFractionDigits(this.currencyCode())) : null;
    return converted
      ? `≈ ${formatAmount(converted, this.currencyCode())} ${this.currencyCode()} в валюте фонда по курсу ${rateText}; сумма в фонде меняется вместе с курсом`
      : `В валюту фонда — по текущему курсу: ${rateText}`;
  }

  canFillAvailable(): boolean {
    const limit = this.limit();
    return !!limit && compareAmounts(limit.amount, '0') > 0;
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
    const amount = value.amount.trim();
    if (this.mode() === 'release') {
      this.save.emit({ allocationId: value.positionId, amount });
      return;
    }
    this.save.emit({ walletId: value.walletId, accountId: value.accountId || null, currencyId: value.currencyId, amount });
  }

  walletError(): string | null {
    return fieldError(this.form.controls.walletId, 'Выберите кошелёк');
  }

  currencyError(): string | null {
    return fieldError(this.form.controls.currencyId, 'Выберите валюту');
  }

  positionError(): string | null {
    return fieldError(this.form.controls.positionId, 'Выберите резерв');
  }

  amountError(): string | null {
    const limit = this.limit();
    const available = limit ? `${formatAmount(limit.amount, limit.code)} ${limit.code}`.trim() : '';
    const moreThan = this.mode() === 'release' ? `Не больше резерва (${available})` : `Не больше свободных средств кошелька (${available})`;
    return fieldError(this.form.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
      positiveAmount: 'Сумма должна быть больше нуля',
      moreThanAvailable: moreThan,
    });
  }
}
