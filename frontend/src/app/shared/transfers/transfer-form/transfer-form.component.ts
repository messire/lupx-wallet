import { DestroyRef, ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { FormBuilder, FormGroup, ReactiveFormsModule, ValidationErrors, ValidatorFn, Validators } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { catchError, map, of, startWith, switchMap } from 'rxjs';
import { amountValidator, formatAmount, isValidAmount } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import { formatDateText, todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { CreateTransferRequest, TransferFeeMode } from '../../../data-access/transfers/transfers-api.models';
import { ExchangeRatePair } from '../../../data-access/exchange-rates/exchange-rates-api.models';
import { ExchangeRatesApiService } from '../../../data-access/exchange-rates/exchange-rates-api.service';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { RadioGroupComponent } from '@shared/ui/radio/radio-group.component';
import { RadioOptionComponent } from '@shared/ui/radio/radio-option.component';
import { CheckboxComponent } from '@shared/ui/checkbox/checkbox.component';
import { amountWithExact, computeTransferFee, exactAmountTitle, TransferFeeResult } from '../transfer-fee';
import { divideAmounts, formatRate, multiplyByRate } from '@shared/money/rate-math';
import { currencyFractionDigits } from '@shared/money/currency-precision';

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
  /** The wallet's display currency — where «Конвертация» puts the money (К13, ADR-0012 М21). */
  displayCurrencyId: string;
  /** Resolved by the page from /currencies (the display currency may have no account in the wallet, М14). */
  displayCurrencyCode: string;
  accounts: TransferAccountOption[];
}

/**
 * How a transfer to another wallet is credited (К13, ADR-0012 М21): `convert` — into the target wallet's display
 * currency, at the rate (the default); `move` — into the source account's currency, no conversion.
 */
export type TransferMode = 'convert' | 'move';

let nextFormId = 0;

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
 * Transfer create form (UC-16, ADR-0012 §3, М2, К7, К13): from an account of a wallet to a wallet and a currency — any
 * two different accounts, of one wallet or of two. Between two wallets the mode decides the target currency (К13, М21):
 * «Конвертация» (default) — the target wallet's display currency, «Перемещение» — the source currency; the form names
 * the account that is credited. Within one wallet there is nothing to move (the same currency is the same account), so
 * the mode is not shown and the target account is chosen among the wallet's other accounts, its display currency first.
 * The target account is the target wallet's account of the target currency; when the wallet has none, the server
 * creates it during the transfer (К7, М15). Between different currencies the
 * amount to put on the target is prefilled from the current rate (GET /exchange-rates/rate, a cross rate through the
 * primary currency when there is no direct one) and can be edited; the rate and its date are shown. Without a rate the
 * target amount has to be typed (the server answers 400 `rate-required` otherwise).
 *
 * Create only — editing a transfer is not part of the contract, only deletion.
 */
@Component({
  selector: 'app-transfer-form',
  standalone: true,
  imports: [
    SelectComponent,
    SelectOptionDirective,
    DateInputComponent,
    RadioGroupComponent,
    RadioOptionComponent,
    CheckboxComponent,
    ReactiveFormsModule,
    ButtonComponent,
    FieldComponent,
    FieldControlDirective, AmountInputDirective,
  ],
  templateUrl: './transfer-form.component.html',
  styleUrl: './transfer-form.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TransferFormComponent {
  private readonly formBuilder = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly exchangeRatesApi = inject(ExchangeRatesApiService);

  readonly wallets = input.required<ReadonlyArray<TransferWalletOption>>();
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
  /**
   * The preset target (a dropped wallet card, a wallet's or account's link) waits here while the source wallet has
   * several accounts and the user has not picked the one to transfer from yet (UC-16: both wallets come chosen).
   */
  private applyingPresets = false;
  private readonly pendingTarget = signal<{ walletId: string | null; accountId: string | null } | null>(null);

  readonly save = output<CreateTransferRequest>();
  readonly cancel = output<void>();

  readonly maxTransferDate = this.today();
  /** Id of the mode group's caption (`aria-labelledby` of the radio group). */
  readonly modeLabelId = `transfer-mode-label-${nextFormId++}`;

  readonly form = this.formBuilder.nonNullable.group(
    {
      sourceWalletId: ['', Validators.required],
      sourceAccountId: ['', Validators.required],
      targetWalletId: ['', Validators.required],
      mode: ['convert' as TransferMode],
      targetCurrencyId: ['', Validators.required],
      amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
      targetAmount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
      transferDate: [this.today(), Validators.required],
      // Issue #120: the optional fee — off by default; while off the value is disabled (not validated, never sent).
      feeEnabled: [false],
      feeMode: ['Fixed' as TransferFeeMode],
      feeValue: [{ value: '', disabled: true }, [amountValidator]],
    },
    { validators: transferRouteValidator },
  );

  private readonly sourceWalletId = signal('');
  private readonly sourceAccountId = signal('');
  private readonly targetWalletId = signal('');
  readonly mode = signal<TransferMode>('convert');
  private readonly targetCurrencyId = signal('');
  private readonly amount = signal('');
  private readonly targetAmount = signal('');
  readonly feeEnabled = signal(false);
  readonly feeMode = signal<TransferFeeMode>('Fixed');
  private readonly feeValue = signal('');
  /** The user typed the target amount: it is no longer replaced by the amount at the current rate. */
  readonly targetAmountEdited = signal(false);
  /** Set while the form itself writes the target amount, so the write is not taken for a user edit. */
  private writingTargetAmount = false;

  readonly walletOptions = computed<ReadonlyArray<TransferWalletOption>>(() => this.wallets());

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

  /** A transfer between accounts of one wallet: no mode, the target account is chosen (К13, ADR-0012 М21). */
  readonly isSameWallet = computed(() => !!this.selectedTargetWallet() && this.targetWalletId() === this.sourceWalletId());

  /** The mode switch is shown for a transfer to another wallet only. */
  readonly showModeSwitch = computed(() => !!this.selectedSourceAccount() && !!this.selectedTargetWallet() && !this.isSameWallet());

  /** «Конвертация в USD — валюту кошелька» / «Перемещение в EUR — без конвертации» (К13). */
  readonly convertModeLabel = computed(() => {
    const code = this.selectedTargetWallet()?.displayCurrencyCode;
    return code ? `Конвертация в ${code} — валюту кошелька` : 'Конвертация в валюту кошелька';
  });

  readonly moveModeLabel = computed(() => {
    const code = this.selectedSourceCurrencyCode();
    return code ? `Перемещение в ${code} — без конвертации` : 'Перемещение без конвертации';
  });

  /**
   * Target currencies the form can credit, each with its account in the target wallet (`accountId = null` — none, it is
   * created, or an archived one is returned, К7, К10). Another wallet: the display currency («Конвертация») and the
   * source currency («Перемещение»); the mode picks one. One wallet: its other accounts, plus its display currency when
   * it has no account of it yet (М15) — the user picks one.
   */
  readonly targetCurrencyOptions = computed<TransferTargetCurrencyOption[]>(() => {
    const source = this.selectedSourceAccount();
    const wallet = this.selectedTargetWallet();
    if (!source || !wallet) {
      return [];
    }
    if (wallet.id !== this.sourceWalletId()) {
      const candidates = [targetOptionFor(wallet, wallet.displayCurrencyId, wallet.displayCurrencyCode)];
      if (source.currencyId !== wallet.displayCurrencyId) {
        candidates.push(targetOptionFor(wallet, source.currencyId, source.currencyCode));
      }
      return candidates;
    }
    const options: TransferTargetCurrencyOption[] = wallet.accounts
      .filter((account) => !account.isArchived && account.id !== source.id)
      .map((account) => ({
        currencyId: account.currencyId,
        currencyCode: account.currencyCode,
        accountId: account.id,
        accountingStartDate: account.accountingStartDate,
        label: account.currencyCode,
      }));
    if (wallet.displayCurrencyId !== source.currencyId && !options.some((option) => option.currencyId === wallet.displayCurrencyId)) {
      options.unshift(targetOptionFor(wallet, wallet.displayCurrencyId, wallet.displayCurrencyCode));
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

  /**
   * The fee (issue #120) for the typed transfer amount N: F and the debit G = N + F, an error, or `null` — no fee (off,
   * empty or zero). Exact decimal strings (ADR-0005); the server computes the fee itself, this is the preview and the
   * client check. The fee never changes the credited amount — only the debit.
   */
  readonly feeResult = computed<TransferFeeResult | null>(() =>
    this.feeEnabled() ? computeTransferFee(this.amount(), this.feeMode(), this.feeValue()) : null,
  );

  /** The fee that will be sent and shown; `null` — none (or invalid). */
  readonly fee = computed(() => {
    const result = this.feeResult();
    return result && 'fee' in result ? result : null;
  });

  /** The conversion rate the entered amounts give: target amount / amount (the transfer amount N). */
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

  /** The fee value against the current amount and mode (reads the control's own value: its signal is updated after). */
  private readonly feeValueValidator: ValidatorFn = (control): ValidationErrors | null => {
    const result = computeTransferFee(this.amount(), this.feeMode(), String(control.value ?? ''));
    return result && 'error' in result ? { [`fee_${result.error}`]: true } : null;
  };

  constructor() {
    this.form.controls.feeValue.addValidators(this.feeValueValidator);
    // Attached here and revalidated only from the effect below: the validator reads the required `wallets` input,
    // which is not set during field initialization (NG0950).
    this.form.controls.transferDate.addValidators(this.transferDateRangeValidator);

    const controls = this.form.controls;
    controls.sourceWalletId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => {
      // The preset target belongs to the preset source; another source wallet chosen by the user drops it.
      if (!this.applyingPresets) {
        this.pendingTarget.set(null);
      }
      this.sourceWalletId.set(id);
      // The only account of the wallet is chosen at once; otherwise the user picks the currency.
      const accounts = this.sourceAccountOptions();
      controls.sourceAccountId.setValue(accounts.length === 1 ? accounts[0].id : '');
    });
    controls.sourceAccountId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => {
      this.sourceAccountId.set(id);
      if (this.selectedSourceAccount() && this.pendingTarget()) {
        this.applyPendingTarget();
        return;
      }
      // The target wallet stays while it can still take the transfer; only its currency is chosen again (it depends on
      // the source currency, К7). A wallet that no longer fits (the source wallet itself without another account) is cleared.
      const targetWalletId = controls.targetWalletId.value;
      if (!targetWalletId) {
        return;
      }
      if (this.targetWalletOptions().some((wallet) => wallet.id === targetWalletId)) {
        controls.targetCurrencyId.setValue(this.defaultTargetCurrencyId());
      } else {
        controls.targetWalletId.setValue('');
      }
    });
    controls.targetWalletId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => {
      this.targetWalletId.set(id);
      controls.targetCurrencyId.setValue(this.defaultTargetCurrencyId());
    });
    // К13: between two wallets the mode decides the target currency.
    controls.mode.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((mode) => {
      this.mode.set(mode);
      if (this.selectedTargetWallet() && !this.isSameWallet()) {
        controls.targetCurrencyId.setValue(this.defaultTargetCurrencyId());
      }
    });
    controls.targetCurrencyId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((id) => this.targetCurrencyId.set(id));
    controls.amount.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => this.amount.set(value));
    // Issue #120: turning the fee off clears it (a hidden value is never sent); another mode clears it (2 EUR ≠ 2 %).
    controls.feeEnabled.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((enabled) => {
      this.feeEnabled.set(enabled);
      if (!enabled) {
        controls.feeValue.setValue('');
        controls.feeMode.setValue('Fixed');
      }
    });
    controls.feeMode.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((mode) => {
      if (mode === this.feeMode()) {
        return;
      }
      this.feeMode.set(mode);
      controls.feeValue.setValue('');
    });
    controls.feeValue.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => this.feeValue.set(value ?? ''));

    // Another source currency clears a fixed fee (it was in the old currency); a percent stays and is recomputed.
    let feeCurrencyId: string | undefined;
    effect(() => {
      const currencyId = this.selectedSourceAccount()?.currencyId;
      untracked(() => {
        if (feeCurrencyId && currencyId && currencyId !== feeCurrencyId && this.feeMode() === 'Fixed') {
          controls.feeValue.setValue('');
        }
        if (currencyId) {
          feeCurrencyId = currencyId;
        }
      });
    });

    // The fee is checked against the current amount and mode.
    effect(() => {
      this.amount();
      this.feeMode();
      untracked(() => controls.feeValue.updateValueAndValidity({ emitEvent: false }));
    });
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
          return this.exchangeRatesApi.getRate(from, to).pipe(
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

    // Until the user types the target amount, it follows the amount at the current rate (М2); the fee (#120) is charged
    // on top of the amount and never changes it.
    effect(() => {
      const state = this.rateState();
      const amount = this.amount().trim();
      const conversion = this.isConversion();
      if (!conversion || this.targetAmountEdited()) {
        return;
      }
      const prefilled = state.status === 'ready' && isValidAmount(amount) ? this.amountAtRate(amount, state.pair.rate) : null;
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
      const feeEnabled = this.feeEnabled();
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
        if (!feeEnabled) {
          controls.feeMode.disable({ emitEvent: false });
          controls.feeValue.disable({ emitEvent: false });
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
      this.writeTargetAmount(this.amountAtRate(amount, state.pair.rate) ?? '');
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
    // Issue #120: only a real (non-zero) fee is sent, as entered; off, empty or zero — the former request shape.
    const fee = this.fee();
    if (value.feeEnabled && fee) {
      request.fee = { mode: value.feeMode, value: value.feeValue.trim() };
    }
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
      const pending = this.pendingTargetWalletName();
      return pending ? `Получатель «${pending}» будет выбран после счёта списания` : 'Сначала выберите источник';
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

  /**
   * Under the mode switch: which account of the target wallet is credited (К13) — «Зачисление на счёт USD», a new
   * account, or one returned from the archive (К10).
   */
  targetAccountText(): string | null {
    const target = this.selectedTargetCurrency();
    if (!target) {
      return null;
    }
    if (target.accountId) {
      const conversion = this.isConversion() ? '' : ' — без конвертации';
      return `Зачисление на счёт ${target.currencyCode}${conversion}`;
    }
    return newTargetAccountHint(target.currencyCode, this.selectedTargetWallet(), target.currencyId);
  }

  amountError(): string | null {
    return fieldError(this.form.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
      negativeAmount: 'Сумма перевода должна быть положительной',
    });
  }

  feeValueError(): string | null {
    return fieldError(this.form.controls.feeValue, {
      amount: 'Комиссия — число, например 2.50',
      fee_invalid: 'Комиссия — число, например 2.50',
      fee_negative: 'Комиссия не может быть отрицательной',
      fee_percentTooBig: 'Процент должен быть меньше 100',
    });
  }

  /**
   * The options of the fee mode switch (review #120 R-120-2): the source currency (or «Сумма» before it is known) for a
   * fixed fee and «%» for a percent of the transfer amount; the accessible names keep the visible text.
   */
  feeModeOptions(): { mode: TransferFeeMode; label: string; ariaLabel: string }[] {
    const code = this.selectedSourceCurrencyCode();
    return [
      { mode: 'Fixed', label: code || 'Сумма', ariaLabel: code ? `Сумма в ${code}` : 'Сумма' },
      { mode: 'Percent', label: '%', ariaLabel: '% от суммы перевода' },
    ];
  }

  /** Picks the fee mode from the switch; the value is cleared by the mode subscription (2 EUR ≠ 2 %). */
  setFeeMode(mode: TransferFeeMode): void {
    const control = this.form.controls.feeMode;
    if (control.value !== mode) {
      control.setValue(mode);
      control.markAsDirty();
    }
  }

  /** Suffix of the fee field: the source currency for a fixed fee, «%» for a percent. */
  feeSuffix(): string {
    return this.feeMode() === 'Percent' ? '%' : this.selectedSourceCurrencyCode();
  }

  /**
   * The summary of a transfer with a fee (issue #120): «Сумма перевода / Комиссия / Спишется / Зачислится» and, for a
   * conversion, both rates (T / N and T / G). Shown only for a real fee; amounts rounded to the currency for display with
   * the exact value next to it when rounding hides digits. `null` — no fee.
   */
  feeSummary(): { label: string; value: string; title?: string | null }[] | null {
    const fee = this.fee();
    const amount = this.amount().trim();
    if (!fee || !isValidAmount(amount)) {
      return null;
    }
    const from = this.selectedSourceCurrencyCode();
    const to = this.selectedTargetCurrency()?.currencyCode ?? '';
    const percent = this.feeMode() === 'Percent' ? ` · ${formatAmount(this.feeValue().trim())} %` : '';
    const rows: { label: string; value: string; title?: string | null }[] = [
      { label: 'Сумма перевода', value: amountWithExact(amount, from), title: exactAmountTitle(amount, from) },
      { label: 'Комиссия', value: `${amountWithExact(fee.fee, from)}${percent}`, title: exactAmountTitle(fee.fee, from) },
      { label: 'Спишется', value: amountWithExact(fee.debit, from), title: exactAmountTitle(fee.debit, from) },
    ];
    if (!this.isConversion()) {
      rows.push({ label: 'Зачислится', value: amountWithExact(amount, from), title: exactAmountTitle(amount, from) });
      return rows;
    }
    const target = this.targetAmount().trim();
    if (isValidAmount(target)) {
      rows.push({ label: 'Зачислится', value: amountWithExact(target, to), title: exactAmountTitle(target, to) });
      // Review #120 R-120-1: in the auto mode the credited amount is N at the current rate, rounded to the target
      // currency — T / N of that rounded amount (1.083208) would look like a second rate of the pair next to the current
      // one (1.083199). The conversion rate is then the current rate itself; a manual amount gives its own T / N.
      const state = this.rateState();
      const conversion =
        !this.targetAmountEdited() && state.status === 'ready' ? formatRate(state.pair.rate) : divideAmounts(target, amount);
      const effective = divideAmounts(target, fee.debit);
      if (conversion && effective) {
        rows.push({ label: 'Курс конвертации', value: `1 ${from} = ${conversion} ${to}` });
        rows.push({ label: 'С учётом комиссии', value: `1 ${from} = ${effective} ${to}` });
      }
    }
    return rows;
  }

  /** «Сумма перевода» while a fee is on (the debit is the amount plus the fee), otherwise the former labels. */
  amountLabel(): string {
    if (this.feeEnabled()) {
      return 'Сумма перевода';
    }
    return this.isConversion() ? 'Сумма списания' : 'Сумма';
  }

  targetAmountError(): string | null {
    return fieldError(this.form.controls.targetAmount, {
      required: this.rateState().status === 'missing' ? 'Курса для этих валют нет — укажите сумму зачисления' : 'Укажите сумму зачисления',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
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
      transferDateTooEarly: `Дата не может быть раньше ${formatDateText(this.minTransferDate())} — начала учёта одного из счетов`,
      transferDateTooLate: `Дата не может быть позже ${formatDateText(this.maxTransferDate)}`,
    });
  }

  /** Shown below the date field even without an error, so the bound is visible up front. */
  transferDateHint(): string {
    const min = this.minTransferDate();
    const max = formatDateText(this.maxTransferDate);
    return min ? `Дата — от ${formatDateText(min)} до ${max}` : `Дата — не позже ${max}`;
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
    const targetAccountId = this.presetTargetAccountId();
    const targetWalletId = this.presetTargetWalletId();
    if (targetAccountId || targetWalletId) {
      this.pendingTarget.set({ walletId: targetWalletId, accountId: targetAccountId });
    }
    // Setting the source wallet picks its only account, and choosing the account applies the pending target.
    this.applyingPresets = true;
    controls.sourceWalletId.setValue(sourceWallet.id);
    this.applyingPresets = false;
    if (sourceAccountId && !this.selectedSourceAccount() && this.sourceAccountOptions().some((account) => account.id === sourceAccountId)) {
      controls.sourceAccountId.setValue(sourceAccountId);
    }
  }

  /** The wallet of the preset target, while it waits for the source account (named in the hint of the target field). */
  private pendingTargetWalletName(): string | null {
    const pending = this.pendingTarget();
    if (!pending) {
      return null;
    }
    const wallet = pending.accountId
      ? this.walletOptions().find((candidate) => candidate.accounts.some((account) => account.id === pending.accountId))
      : this.walletOptions().find((candidate) => candidate.id === pending.walletId);
    return wallet?.name ?? null;
  }

  /** Selects the preset target once the source account is known (once: a later change of the source keeps the usual rules). */
  private applyPendingTarget(): void {
    const pending = this.pendingTarget();
    this.pendingTarget.set(null);
    if (!pending) {
      return;
    }
    const controls = this.form.controls;
    const targetWallet = pending.accountId
      ? this.targetWalletOptions().find((wallet) => wallet.accounts.some((account) => account.id === pending.accountId && !account.isArchived))
      : this.targetWalletOptions().find((wallet) => wallet.id === pending.walletId);
    if (!targetWallet) {
      if (controls.targetWalletId.value) {
        controls.targetWalletId.setValue('');
      }
      return;
    }
    controls.targetWalletId.setValue(targetWallet.id);
    const targetAccount = targetWallet.accounts.find((account) => account.id === pending.accountId);
    if (!targetAccount) {
      return;
    }
    if (this.isSameWallet()) {
      if (this.targetCurrencyOptions().some((option) => option.accountId === targetAccount.id)) {
        controls.targetCurrencyId.setValue(targetAccount.currencyId);
      }
      return;
    }
    // Another wallet: the account is reached by the mode whose currency it has (К13); any other one keeps the default.
    if (targetAccount.currencyId === targetWallet.displayCurrencyId) {
      controls.mode.setValue('convert');
    } else if (targetAccount.currencyId === this.selectedSourceAccount()?.currencyId) {
      controls.mode.setValue('move');
    }
  }

  /** `amount × rate` to the target currency's digits (ISO 4217: JPY 0, KWD 3). */
  private amountAtRate(amount: string, rate: string): string | null {
    return multiplyByRate(amount, rate, currencyFractionDigits(this.selectedTargetCurrency()?.currencyCode));
  }

  /**
   * К13: another wallet — the currency of the mode (the display currency for «Конвертация», the source currency for
   * «Перемещение»); one wallet — its display currency when it is not the source's, else the only other account.
   */
  private defaultTargetCurrencyId(): string {
    const source = this.selectedSourceAccount();
    const wallet = this.selectedTargetWallet();
    if (!source || !wallet) {
      return '';
    }
    if (!this.isSameWallet()) {
      return this.form.controls.mode.value === 'move' ? source.currencyId : wallet.displayCurrencyId;
    }
    const options = this.targetCurrencyOptions();
    if (options.some((option) => option.currencyId === wallet.displayCurrencyId)) {
      return wallet.displayCurrencyId;
    }
    return options.length === 1 ? options[0].currencyId : '';
  }

  private writeTargetAmount(value: string): void {
    this.writingTargetAmount = true;
    this.form.controls.targetAmount.setValue(value);
    this.writingTargetAmount = false;
  }

  private today(): string {
    return todayIsoDate();
  }
}

// ---- К10 (owner's answer «Б», docs/PROGRESS.md; ADR-0012 М18): a currency whose only account in the target wallet is
// archived. The server records the transfer on that account and returns it from the archive; the form says so. Kept in
// these functions so another answer changes only them.

/** The target of one currency in a wallet: its not archived account, or none (created or returned from the archive). */
function targetOptionFor(wallet: TransferWalletOption, currencyId: string, currencyCode: string): TransferTargetCurrencyOption {
  const account = wallet.accounts.find((candidate) => !candidate.isArchived && candidate.currencyId === currencyId);
  return account
    ? { currencyId, currencyCode, accountId: account.id, accountingStartDate: account.accountingStartDate, label: currencyCode }
    : { currencyId, currencyCode, accountId: null, accountingStartDate: null, label: newTargetAccountLabel(currencyCode, wallet, currencyId) };
}

function archivedAccountOf(wallet: TransferWalletOption | undefined, currencyId: string): TransferAccountOption | undefined {
  return wallet?.accounts.find((account) => account.isArchived && account.currencyId === currencyId);
}

function newTargetAccountLabel(currencyCode: string, wallet: TransferWalletOption, currencyId: string): string {
  return archivedAccountOf(wallet, currencyId) ? `${currencyCode} — счёт в архиве, вернётся из архива` : `${currencyCode} — новый счёт`;
}

function newTargetAccountHint(currencyCode: string, wallet: TransferWalletOption | undefined, currencyId: string): string {
  return archivedAccountOf(wallet, currencyId)
    ? `Счёт ${currencyCode} этого кошелька в архиве — он будет возвращён из архива, деньги зачислятся на него`
    : `Счёта в ${currencyCode} в кошельке нет — он будет создан при переводе`;
}
