import { DestroyRef, ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { FormBuilder, FormGroup, ReactiveFormsModule, ValidationErrors, ValidatorFn, Validators } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { catchError, map, of, startWith, switchMap } from 'rxjs';
import { amountValidator, isValidAmount } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { CreateTransferRequest } from '../../../data-access/transfers/transfers-api.models';
import { ExchangeRatePair, getRatePair } from '../../../data-access/transfers/accounts-contract';
import { ExchangeRatesApiService } from '../../../data-access/exchange-rates/exchange-rates-api.service';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { divideAmounts, formatRate, multiplyByRate } from '../rate-math';

/** An account of a wallet offered by the transfer form (FE-A ↔ FE-B contract, docs/PROGRESS.md «Этап 2», W1). */
export interface TransferAccountOption {
  id: string;
  currencyId: string;
  /** For the amount fields' input-suffix (ui-kit §5) — resolved by the page from /currencies. */
  currencyCode: string;
  /** For the transferDate field's client-side lower bound. */
  accountingStartDate: string;
  /** An archived account is never offered (К8); it is passed so the form knows the currency is taken (К10). */
  isArchived: boolean;
}

/** A wallet with its accounts (built by the page from `Wallet.accounts`). */
export interface TransferWalletOption {
  id: string;
  name: string;
  accounts: TransferAccountOption[];
}

/**
 * The single-currency shape of a wallet option used before stage 2 — still accepted so a page that has not moved to
 * accounts keeps working (the wallet is read as one account with the wallet's id, ADR-0013). W1.5: remove.
 */
export interface LegacyTransferWalletOption {
  id: string;
  name: string;
  currencyId: string;
  currencyCode: string;
  accountingStartDate: string;
}

/** One choice of the target currency: an existing account of the target wallet, or a new one (К7). */
export interface TransferTargetCurrencyOption {
  currencyId: string;
  currencyCode: string;
  /** The not archived account of this currency in the target wallet; `null` — none (it is created, or an archived one is used). */
  accountId: string | null;
  accountingStartDate: string | null;
  label: string;
}

type RateState =
  | { status: 'none' }
  | { status: 'loading' }
  | { status: 'ready'; pair: ExchangeRatePair }
  | { status: 'missing' }
  | { status: 'error' };

/**
 * A transfer amount must be positive. `amountValidator` alone only checks the string format (ADR-0005) and allows a
 * leading '-' for other forms; a value made of zeros only ("0", "0.00") is rejected too — the server rejects it.
 */
const positiveAmountValidator: ValidatorFn = (control): ValidationErrors | null => {
  const value = control.value;
  if (value === null || value === undefined || value === '') {
    return null;
  }
  const trimmed = String(value).trim();
  return trimmed.startsWith('-') || /^0*\.?0*$/.test(trimmed) ? { negativeAmount: true } : null;
};

/**
 * The source and the target must be chosen and be different accounts (openapi.yaml, POST /transfers: 409 for one and
 * the same account). Reads `getRawValue()`: disabled controls are skipped by `FormGroup.invalid`, so an empty,
 * disabled target would otherwise let a transfer submit with no recipient.
 */
const transferRouteValidator: ValidatorFn = (control): ValidationErrors | null => {
  if (!(control instanceof FormGroup)) {
    return null;
  }
  const raw = control.getRawValue() as {
    sourceWalletId: string;
    sourceAccountId: string;
    targetWalletId: string;
    targetCurrencyId: string;
  };
  if (!raw.sourceAccountId) {
    return { sourceAccountRequired: true };
  }
  if (!raw.targetWalletId) {
    return { targetWalletRequired: true };
  }
  if (!raw.targetCurrencyId) {
    return { targetCurrencyRequired: true };
  }
  return null;
};

/**
 * Transfer create form (UC-16, ADR-0012 §3, М2, К7): from an account of a wallet to a wallet and a currency — any two
 * different accounts, of one wallet or of two. The target account is the target wallet's account of the chosen
 * currency; when the wallet has none, the server creates it during the transfer (К7). Between different currencies the
 * amount to put on the target is prefilled from the current rate (GET /exchange-rates/rate, a cross rate through the
 * primary currency when there is no direct one) and can be edited; the rate and its date are shown. Without a rate the
 * target amount has to be typed (the server answers 400 `rate-required` otherwise).
 *
 * Create only — editing a transfer is not part of the contract, only deletion.
 */
@Component({
  selector: 'app-transfer-form',
  standalone: true,
  imports: [SelectComponent, SelectOptionDirective, DateInputComponent, ReactiveFormsModule, ButtonComponent, FieldComponent, FieldControlDirective],
  templateUrl: './transfer-form.component.html',
  styleUrl: './transfer-form.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TransferFormComponent {
  private readonly formBuilder = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly exchangeRatesApi = inject(ExchangeRatesApiService);

  readonly wallets = input.required<ReadonlyArray<TransferWalletOption | LegacyTransferWalletOption>>();
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);
  /** Source wallet selected on open (UI v2: «Перевод» from a wallet); ignored when not in `wallets`. */
  readonly presetSourceWalletId = input<string | null>(null);
  /** Target wallet selected on open together with the source (wallets page: a card dropped onto another). */
  readonly presetTargetWalletId = input<string | null>(null);
  /** Source account selected on open (its wallet is selected with it); wins over `presetSourceWalletId`. */
  readonly presetSourceAccountId = input<string | null>(null);
  /** Target account selected on open (its wallet and currency are selected with it); wins over `presetTargetWalletId`. */
  readonly presetTargetAccountId = input<string | null>(null);
  private presetApplied = false;

  readonly save = output<CreateTransferRequest>();
  readonly cancel = output<void>();

  readonly maxTransferDate = this.today();

  readonly form = this.formBuilder.nonNullable.group(
    {
      sourceWalletId: ['', Validators.required],
      sourceAccountId: ['', Validators.required],
      targetWalletId: ['', Validators.required],
      targetCurrencyId: ['', Validators.required],
      amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
      targetAmount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
      transferDate: [this.today(), Validators.required],
    },
    { validators: transferRouteValidator },
  );

  private readonly sourceWalletId = signal('');
  private readonly sourceAccountId = signal('');
  private readonly targetWalletId = signal('');
  private readonly targetCurrencyId = signal('');
  private readonly amount = signal('');
  private readonly targetAmount = signal('');
  /** The user typed the target amount: it is no longer replaced by the amount at the current rate. */
  readonly targetAmountEdited = signal(false);
  /** Set while the form itself writes the target amount, so the write is not taken for a user edit. */
  private writingTargetAmount = false;

  /** Wallets in the accounts shape; the legacy single-currency shape is read as one account with the wallet's id. */
  readonly walletOptions = computed<TransferWalletOption[]>(() =>
    this.wallets().map((wallet) =>
      'accounts' in wallet
        ? wallet
        : {
            id: wallet.id,
            name: wallet.name,
            accounts: [
              { id: wallet.id, currencyId: wallet.currencyId, currencyCode: wallet.currencyCode, accountingStartDate: wallet.accountingStartDate, isArchived: false },
            ],
          },
    ),
  );

  /** Wallets that have an account to transfer from (archived accounts are not offered, К8). */
  readonly sourceWalletOptions = computed(() => this.walletOptions().filter((wallet) => wallet.accounts.some((account) => !account.isArchived)));

  readonly selectedSourceWallet = computed(() => this.walletOptions().find((wallet) => wallet.id === this.sourceWalletId()));

  /** Accounts of the source wallet that can be chosen. */
  readonly sourceAccountOptions = computed(() => this.selectedSourceWallet()?.accounts.filter((account) => !account.isArchived) ?? []);

  readonly selectedSourceAccount = computed(() => this.sourceAccountOptions().find((account) => account.id === this.sourceAccountId()));

  /** The amount field's currency code (ui-kit §5: the amount and its currency side by side). */
  readonly selectedSourceCurrencyCode = computed(() => this.selectedSourceAccount()?.currencyCode ?? '');

  /**
   * Target wallets: every wallet — the source wallet too while it has another account (a transfer between accounts of
   * one wallet, ADR-0012 §3).
   */
  readonly targetWalletOptions = computed<TransferWalletOption[]>(() => {
    const source = this.selectedSourceAccount();
    if (!source) {
      return [];
    }
    return this.walletOptions().filter(
      (wallet) => wallet.id !== this.sourceWalletId() || wallet.accounts.some((account) => !account.isArchived && account.id !== source.id),
    );
  });

  readonly selectedTargetWallet = computed(() => this.targetWalletOptions().find((wallet) => wallet.id === this.targetWalletId()));

  /**
   * Currencies of the target: the target wallet's accounts, plus the source currency (К7: an account of it is created
   * in the target wallet when there is none). Within one wallet — only its other accounts.
   */
  readonly targetCurrencyOptions = computed<TransferTargetCurrencyOption[]>(() => {
    const source = this.selectedSourceAccount();
    const wallet = this.selectedTargetWallet();
    if (!source || !wallet) {
      return [];
    }
    const sameWallet = wallet.id === this.sourceWalletId();
    const options: TransferTargetCurrencyOption[] = wallet.accounts
      .filter((account) => !account.isArchived && account.id !== source.id)
      .map((account) => ({
        currencyId: account.currencyId,
        currencyCode: account.currencyCode,
        accountId: account.id,
        accountingStartDate: account.accountingStartDate,
        label: account.currencyCode,
      }));
    if (!sameWallet && !options.some((option) => option.currencyId === source.currencyId)) {
      options.unshift({
        currencyId: source.currencyId,
        currencyCode: source.currencyCode,
        accountId: null,
        accountingStartDate: null,
        label: newTargetAccountLabel(source.currencyCode, wallet, source.currencyId),
      });
    }
    return options;
  });

  readonly selectedTargetCurrency = computed(() => this.targetCurrencyOptions().find((option) => option.currencyId === this.targetCurrencyId()));

  /** Different currencies — the target amount is asked and the rate is shown (ADR-0012 §3). */
  readonly isConversion = computed(() => {
    const source = this.selectedSourceAccount();
    const target = this.selectedTargetCurrency();
    return !!source && !!target && source.currencyId !== target.currencyId;
  });

  /** The current rate of the pair (source → target), loaded when the currencies differ. */
  readonly rateState = signal<RateState>({ status: 'none' });

  /** The rate the entered amounts give: target amount / amount. */
  readonly effectiveRate = computed<string | null>(() => {
    const amount = this.amount().trim();
    const targetAmount = this.targetAmount().trim();
    if (!this.isConversion() || !isValidAmount(amount) || !isValidAmount(targetAmount)) {
      return null;
    }
    return divideAmounts(targetAmount, amount);
  });

  /**
   * Lower bound for `transferDate`: the later accounting start date of the source account and of the existing target
   * account (a new target account starts at the wallet's date). A client-side convenience only — the server is the
   * source of truth and its error stays visible.
   */
  readonly minTransferDate = computed<string | null>(() => {
    const dates = [this.selectedSourceAccount()?.accountingStartDate, this.selectedTargetCurrency()?.accountingStartDate ?? undefined].filter(
      (date): date is string => !!date,
    );
    return dates.length === 0 ? null : dates.reduce((later, date) => (date > later ? date : later));
  });

  private readonly transferDateRangeValidator: ValidatorFn = (control): ValidationErrors | null => {
    const value = control.value;
    if (!value) {
      return null;
    }
    const min = this.minTransferDate();
    if (min && value < min) {
      return { transferDateTooEarly: true };
    }
    if (value > this.maxTransferDate) {
      return { transferDateTooLate: true };
    }
    return null;
  };

  constructor() {
    // Attached here and revalidated only from the effect below: the validator reads the required `wallets` input,
    // which is not set during field initialization (NG0950).
    this.form.controls.transferDate.addValidators(this.transferDateRangeValidator);

    const controls = this.form.controls;
    controls.sourceWalletId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => {
      this.sourceWalletId.set(id);
      // The only account of the wallet is chosen at once; otherwise the user picks the currency.
      const accounts = this.sourceAccountOptions();
      controls.sourceAccountId.setValue(accounts.length === 1 ? accounts[0].id : '');
    });
    controls.sourceAccountId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => {
      this.sourceAccountId.set(id);
      // The target belongs to the previous source (its currency, the same-wallet rule) — it is chosen again.
      if (controls.targetWalletId.value) {
        controls.targetWalletId.setValue('');
      }
    });
    controls.targetWalletId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => {
      this.targetWalletId.set(id);
      controls.targetCurrencyId.setValue(this.defaultTargetCurrencyId());
    });
    controls.targetCurrencyId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => this.targetCurrencyId.set(id));
    controls.amount.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => this.amount.set(value));
    controls.targetAmount.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => {
      this.targetAmount.set(value);
      if (!this.writingTargetAmount) {
        this.targetAmountEdited.set(value.trim() !== '');
      }
    });

    // The current rate of the pair: loaded again whenever the source or target currency changes.
    toObservable(
      computed(() => {
        const source = this.selectedSourceAccount()?.currencyId;
        const target = this.selectedTargetCurrency()?.currencyId;
        return source && target && source !== target ? `${source}|${target}` : '';
      }),
    )
      .pipe(
        switchMap((pairKey) => {
          if (!pairKey) {
            return of<RateState>({ status: 'none' });
          }
          const [from, to] = pairKey.split('|');
          return getRatePair(this.exchangeRatesApi, from, to).pipe(
            map((pair): RateState => ({ status: 'ready', pair })),
            catchError((error: unknown) =>
              of<RateState>(error instanceof HttpErrorResponse && error.status === 404 ? { status: 'missing' } : { status: 'error' }),
            ),
            startWith<RateState>({ status: 'loading' }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((state) => this.rateState.set(state));

    // A new pair starts from the current rate again.
    effect(() => {
      this.selectedSourceAccount();
      this.selectedTargetCurrency();
      untracked(() => this.targetAmountEdited.set(false));
    });

    // Until the user types the target amount, it follows the amount at the current rate (М2).
    effect(() => {
      const state = this.rateState();
      const amount = this.amount().trim();
      const conversion = this.isConversion();
      if (!conversion || this.targetAmountEdited()) {
        return;
      }
      const prefilled = state.status === 'ready' && isValidAmount(amount) ? multiplyByRate(amount, state.pair.rate) : null;
      untracked(() => this.writeTargetAmount(prefilled ?? ''));
    });

    // Opened from a wallet or an account: select them once the list (possibly loaded later) contains them.
    effect(() => {
      const wallets = this.walletOptions();
      const sourceAccountId = this.presetSourceAccountId();
      const sourceWalletId = this.presetSourceWalletId();
      if (this.presetApplied || (!sourceAccountId && !sourceWalletId)) {
        return;
      }
      const sourceWallet = sourceAccountId
        ? wallets.find((wallet) => wallet.accounts.some((account) => account.id === sourceAccountId && !account.isArchived))
        : wallets.find((wallet) => wallet.id === sourceWalletId);
      if (!sourceWallet) {
        return;
      }
      this.presetApplied = true;
      untracked(() => this.applyPresets(sourceWallet, sourceAccountId));
    });

    // The date bound depends on the selection — re-run the validator whenever it moves.
    effect(() => {
      this.minTransferDate();
      this.form.controls.transferDate.updateValueAndValidity({ emitEvent: false });
    });

    // Waiting for the request locks the fields; a field waits for the one before it; the target amount is asked only
    // between different currencies.
    effect(() => {
      const submitting = this.isSubmitting();
      const sourceWallet = this.sourceWalletId();
      const sourceAccounts = this.sourceAccountOptions().length;
      const source = this.selectedSourceAccount();
      const targetWallet = this.targetWalletId();
      const targets = this.targetWalletOptions().length;
      const conversion = this.isConversion();
      untracked(() => {
        if (submitting) {
          this.form.disable({ emitEvent: false });
          return;
        }
        this.form.enable({ emitEvent: false });
        if (!sourceWallet || sourceAccounts <= 1) {
          controls.sourceAccountId.disable({ emitEvent: false });
        }
        if (!source || targets === 0) {
          controls.targetWalletId.disable({ emitEvent: false });
        }
        if (!targetWallet) {
          controls.targetCurrencyId.disable({ emitEvent: false });
        }
        if (!conversion) {
          controls.targetAmount.disable({ emitEvent: false });
        }
        this.form.updateValueAndValidity({ emitEvent: false });
      });
    });
  }

  /** «По курсу»: the typed target amount is replaced by the amount at the current rate again. */
  useCurrentRate(): void {
    this.targetAmountEdited.set(false);
    const state = this.rateState();
    const amount = this.amount().trim();
    if (state.status === 'ready' && isValidAmount(amount)) {
      this.writeTargetAmount(multiplyByRate(amount, state.pair.rate) ?? '');
    }
  }

  submit(): void {
    if (this.isSubmitting()) {
      return;
    }
    const value = this.form.getRawValue();
    const target = this.selectedTargetCurrency();
    if (this.form.invalid || !this.selectedSourceAccount() || !target) {
      this.form.markAllAsTouched();
      return;
    }
    const request: CreateTransferRequest = {
      sourceAccountId: value.sourceAccountId,
      targetWalletId: value.targetWalletId,
      ...(target.accountId ? { targetAccountId: target.accountId } : { targetCurrencyId: target.currencyId }),
      amount: value.amount.trim(),
      targetAmount: this.isConversion() ? value.targetAmount.trim() : null,
      transferDate: value.transferDate,
    };
    this.save.emit(request);
  }

  onCancel(): void {
    this.cancel.emit();
  }

  sourceWalletError(): string | null {
    return fieldError(this.form.controls.sourceWalletId, 'Выберите кошелек-источник');
  }

  sourceAccountError(): string | null {
    return fieldError(this.form.controls.sourceAccountId, 'Выберите счёт, с которого списать');
  }

  targetWalletError(): string | null {
    return fieldError(this.form.controls.targetWalletId, 'Выберите кошелек-получатель');
  }

  targetCurrencyError(): string | null {
    return fieldError(this.form.controls.targetCurrencyId, 'Выберите валюту зачисления');
  }

  /** No techspeak — replaces the field's error/help depending on state. */
  targetWalletHint(): string | null {
    if (!this.selectedSourceAccount()) {
      return 'Сначала выберите источник';
    }
    if (this.targetWalletOptions().length === 0) {
      return 'Нет других кошельков и счетов, куда можно перевести';
    }
    return null;
  }

  targetCurrencyHint(): string | null {
    const target = this.selectedTargetCurrency();
    if (!target) {
      return null;
    }
    if (target.accountId) {
      return null;
    }
    return newTargetAccountHint(target.currencyCode, this.selectedTargetWallet(), target.currencyId);
  }

  amountError(): string | null {
    return fieldError(this.form.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число с точкой в качестве разделителя (например, 1234.56)',
      negativeAmount: 'Сумма перевода должна быть положительной',
    });
  }

  targetAmountError(): string | null {
    return fieldError(this.form.controls.targetAmount, {
      required: this.rateState().status === 'missing' ? 'Курса для этих валют нет — укажите сумму зачисления' : 'Укажите сумму зачисления',
      amount: 'Сумма — число с точкой в качестве разделителя (например, 1234.56)',
      negativeAmount: 'Сумма зачисления должна быть положительной',
    });
  }

  /** «Курс: 1 EUR = 1.0832 USD на 01.12.2026» — the current rate and its date; or why there is none. */
  rateText(): string | null {
    if (!this.isConversion()) {
      return null;
    }
    const state = this.rateState();
    const from = this.selectedSourceCurrencyCode();
    const to = this.selectedTargetCurrency()?.currencyCode ?? '';
    switch (state.status) {
      case 'loading':
        return 'Загружаем курс…';
      case 'missing':
        return `Курса ${from} → ${to} пока нет — укажите сумму зачисления сами`;
      case 'error':
        return 'Не удалось загрузить курс — укажите сумму зачисления сами';
      case 'ready':
        return `Курс: 1 ${from} = ${formatRate(state.pair.rate)} ${to} на ${formatDateText(state.pair.ratesAsOfDate)}${
          state.pair.isCross ? ' (через основную валюту)' : ''
        }`;
      default:
        return null;
    }
  }

  /** The rate of the typed amounts, shown when it differs from the current one (М2: the user's own target amount). */
  ownRateText(): string | null {
    const own = this.effectiveRate();
    if (!own || !this.targetAmountEdited()) {
      return null;
    }
    const state = this.rateState();
    if (state.status === 'ready' && formatRate(state.pair.rate) === own) {
      return null;
    }
    return `Ваш курс: 1 ${this.selectedSourceCurrencyCode()} = ${own} ${this.selectedTargetCurrency()?.currencyCode ?? ''}`;
  }

  canUseCurrentRate(): boolean {
    return this.targetAmountEdited() && this.rateState().status === 'ready';
  }

  transferDateError(): string | null {
    return fieldError(this.form.controls.transferDate, {
      required: 'Укажите дату',
      transferDateTooEarly: `Дата не может быть раньше ${this.minTransferDate()} — начала учёта одного из счетов`,
      transferDateTooLate: `Дата не может быть позже ${this.maxTransferDate}`,
    });
  }

  /** Shown below the date field even without an error, so the bound is visible up front. */
  transferDateHint(): string {
    const min = this.minTransferDate();
    return min ? `Дата — от ${min} до ${this.maxTransferDate}` : `Дата — не позже ${this.maxTransferDate}`;
  }

  /** «Наличные · EUR» — a wallet's account in the source select. */
  accountLabel(account: TransferAccountOption): string {
    return account.currencyCode || account.currencyId;
  }

  private applyPresets(sourceWallet: TransferWalletOption, sourceAccountId: string | null): void {
    const controls = this.form.controls;
    if (controls.sourceWalletId.value) {
      return;
    }
    controls.sourceWalletId.setValue(sourceWallet.id);
    if (sourceAccountId && this.sourceAccountOptions().some((account) => account.id === sourceAccountId)) {
      controls.sourceAccountId.setValue(sourceAccountId);
    }
    if (!this.selectedSourceAccount()) {
      return;
    }
    // Setting the source clears the target, so the preset target goes in afterwards.
    const targetAccountId = this.presetTargetAccountId();
    const targetWallet = targetAccountId
      ? this.targetWalletOptions().find((wallet) => wallet.accounts.some((account) => account.id === targetAccountId && !account.isArchived))
      : this.targetWalletOptions().find((wallet) => wallet.id === this.presetTargetWalletId());
    if (!targetWallet) {
      return;
    }
    controls.targetWalletId.setValue(targetWallet.id);
    const targetAccount = targetWallet.accounts.find((account) => account.id === targetAccountId);
    if (targetAccount && this.targetCurrencyOptions().some((option) => option.accountId === targetAccount.id)) {
      controls.targetCurrencyId.setValue(targetAccount.currencyId);
    }
  }

  /** The source currency when the target can take it (К7: «по умолчанию — валюта источника»), else the only choice. */
  private defaultTargetCurrencyId(): string {
    const options = this.targetCurrencyOptions();
    const sourceCurrencyId = this.selectedSourceAccount()?.currencyId;
    if (options.some((option) => option.currencyId === sourceCurrencyId)) {
      return sourceCurrencyId!;
    }
    return options.length === 1 ? options[0].currencyId : '';
  }

  private writeTargetAmount(value: string): void {
    this.writingTargetAmount = true;
    this.form.controls.targetAmount.setValue(value);
    this.writingTargetAmount = false;
  }

  private today(): string {
    return new Date().toISOString().slice(0, 10);
  }
}

// ---- К10 (docs/PROGRESS.md, CLARIFICATION_NEEDED К10, variant A for now): a currency whose only account in the target
// wallet is archived. Under A the server records the transfer on that archived account, which stays archived; the
// form says so. Kept in these two functions so another answer changes only them.

function archivedAccountOf(wallet: TransferWalletOption | undefined, currencyId: string): TransferAccountOption | undefined {
  return wallet?.accounts.find((account) => account.isArchived && account.currencyId === currencyId);
}

function newTargetAccountLabel(currencyCode: string, wallet: TransferWalletOption, currencyId: string): string {
  return archivedAccountOf(wallet, currencyId) ? `${currencyCode} — счёт в архиве` : `${currencyCode} — новый счёт`;
}

function newTargetAccountHint(currencyCode: string, wallet: TransferWalletOption | undefined, currencyId: string): string {
  return archivedAccountOf(wallet, currencyId)
    ? `Счёт ${currencyCode} этого кошелька в архиве — деньги зачислятся на него, счёт останется в архиве`
    : `В кошельке нет счёта ${currencyCode} — он будет создан при переводе`;
}
