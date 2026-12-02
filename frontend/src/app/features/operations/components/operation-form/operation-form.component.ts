import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Subject, catchError, debounceTime, distinctUntilChanged, map, of, startWith, switchMap } from 'rxjs';
import { amountValidator, formatAmount, isPositiveAmount } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import {
  CreateOperationRequest,
  ExpenseSplitProposal,
  Operation,
  UpdateOperationRequest,
} from '../../../../data-access/operations/operations-api.models';
import { OperationsApiService } from '../../../../data-access/operations/operations-api.service';
import {
  OPERATION_KINDS,
  OperationAccountOption,
  OperationCurrencyOption,
  OperationKind,
  OperationTypeOption,
  defaultOperationCurrencyId,
  operationCurrencyNote,
} from '../../operations.models';
import { SplitPreviewRow, explicitParts, needsSplit, parseRateInput, previewRows } from '../../expense-split';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { CreatedOperationType, OperationTypeCreateDialogComponent } from '../operation-type-create-dialog/operation-type-create-dialog.component';

export interface WalletOption {
  id: string;
  name: string;
  /** Code of the display currency (ADR-0012 М4). */
  currencyCode: string;
  /** Start of the wallet accounting (yyyy-MM-dd). */
  accountingStartDate?: string;
  /** Display currency of the wallet; the default operation currency when no active account decides it. */
  displayCurrencyId?: string;
  /** Accounts of the wallet, archived ones included (ADR-0012 §1). */
  accounts?: OperationAccountOption[];
}

/** Key of an expense-split request: the proposal is only used while the form still matches it. */
interface SplitKey {
  walletId: string;
  currencyId: string;
  amount: string;
  operationId: string | null;
}

type SplitState =
  | { status: 'idle' }
  | { status: 'loading'; key: SplitKey }
  | { status: 'error'; key: SplitKey }
  | { status: 'ready'; key: SplitKey; proposal: ExpenseSplitProposal };

const SPLIT_DEBOUNCE_MS = 300;

/**
 * Operation create/edit form (UC-11 income, UC-12 expense, UC-13 edit, UC-24
 * adjustment). An adjustment (selected operation type has behaviorKind = Adjustment)
 * is always a signed change of the balance (ADR-0003 §6): the amount is entered with
 * a sign and `adjustmentMode = Delta` is sent. A new balance value is stated with a
 * separate form (`StatedBalanceFormComponent`).
 *
 * The operation-type dropdown ends with "+ добавить новый" (ADR-0009 §7): a dialog creates
 * a type and the form selects it at once.
 *
 * UI v2 quick form (docs/design/v2/03 §3.2): in create mode the segments Расход / Доход /
 * Корректировка filter the operation-type dropdown by the type's real behaviorKind (the
 * transfer and the stated balance have their own forms). `presetWalletId`/`presetKind` prefill
 * the form when it is opened from a wallet (`/operations?create=operation&walletId=…&kind=…`).
 *
 * The wallet field is also available in edit mode (UC-13) — changing the
 * operation's wallet moves it to another wallet with both balances
 * recalculated (OperationUpdateRequest.walletId, openapi.yaml).
 *
 * Stage 2 (ADR-0012 §2): the operation has a currency — any active currency; the wallet's account in it is used,
 * a missing one is created (К1). An expense the account cannot cover is taken from the other accounts: the form
 * shows the server's proposal (POST /operations/expense-split) and lets the user correct the rate of each part
 * (М7); then the parts are sent explicitly, otherwise the server splits by the same policy.
 */
@Component({
  selector: 'app-operation-form',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    ButtonComponent,
    FieldComponent,
    FieldControlDirective,
    SelectComponent,
    SelectOptionDirective,
    DateInputComponent,
    OperationTypeCreateDialogComponent,
  ],
  templateUrl: './operation-form.component.html',
  styleUrl: './operation-form.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OperationFormComponent {
  private readonly formBuilder = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly operationsService = inject(OperationsApiService);

  readonly wallets = input.required<WalletOption[]>();
  /** Only active types allowed for direct creation via /operations (excludes behaviorKind = Transfer). */
  readonly operationTypes = input.required<OperationTypeOption[]>();
  /** Active currencies — the choice of the operation currency (ADR-0012 §2, К1). */
  readonly currencies = input<OperationCurrencyOption[]>([]);
  readonly editingOperation = input<Operation | null>(null);
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);
  /** Create mode: wallet selected on open (e.g. the wallet the form was opened from); ignored when not in `wallets`. */
  readonly presetWalletId = input<string | null>(null);
  /** Create mode: segment selected on open; `Expense` by default. */
  readonly presetKind = input<OperationKind | null>(null);

  readonly save = output<CreateOperationRequest | UpdateOperationRequest>();
  readonly cancel = output<void>();
  /** A new operation type was created from the "+ добавить новый" row — the caller adds it to `operationTypes`. */
  readonly operationTypeCreated = output<CreatedOperationType>();

  /** The "+ добавить новый" dialog of the operation-type dropdown is open (ADR-0009 §7). */
  readonly isCreatingOperationType = signal(false);

  readonly isEditMode = computed(() => this.editingOperation() !== null);

  protected readonly kindOptions = OPERATION_KINDS;
  protected readonly formatAmount = formatAmount;
  /** Selected segment of the create form. */
  readonly kind = signal<OperationKind>('Expense');
  /**
   * Types offered in the dropdown: all of them while editing (the type of an existing operation stays
   * selectable as before); in create mode only the selected segment's types. Until the behavior kinds
   * are known (every code empty) nothing is filtered, so the dropdown is never empty by mistake.
   */
  readonly visibleOperationTypes = computed<OperationTypeOption[]>(() => {
    const types = this.operationTypes();
    if (this.isEditMode() || !types.some((type) => type.behaviorKindCode)) {
      return types;
    }
    const kind = this.kind();
    return types.filter((type) => type.behaviorKindCode === kind);
  });
  private presetWalletApplied = false;
  readonly selectedBehaviorKindCode = signal<string | null>(null);
  readonly isAdjustment = computed(() => this.selectedBehaviorKindCode() === 'Adjustment');
  readonly isExpense = computed(() => this.selectedBehaviorKindCode() === 'Expense');

  readonly selectedWalletId = signal<string | null>(null);
  readonly selectedCurrencyId = signal<string | null>(null);
  private readonly selectedWallet = computed(() => this.wallets().find((wallet) => wallet.id === this.selectedWalletId()) ?? null);
  private readonly selectedAccounts = computed<OperationAccountOption[]>(() => this.selectedWallet()?.accounts ?? []);

  /**
   * Currencies of the dropdown: the wallet's active accounts first (the usual choice), then the other active
   * currencies (a new account, К1). The currency of an archived account is offered among the rest.
   */
  readonly currencyOptions = computed<OperationCurrencyOption[]>(() => {
    const own = new Set(this.selectedAccounts().filter((account) => !account.isArchived).map((account) => account.currencyId));
    const currencies = this.currencies();
    return [...currencies.filter((currency) => own.has(currency.id)), ...currencies.filter((currency) => !own.has(currency.id))];
  });

  /** ui-kit §5 "Поля, select, checkbox, radio": сумма и валюта показаны рядом — the operation currency. */
  readonly selectedCurrencyCode = computed(() => {
    const currencyId = this.selectedCurrencyId();
    return (
      this.currencies().find((currency) => currency.id === currencyId)?.code ??
      this.selectedAccounts().find((account) => account.currencyId === currencyId)?.currencyCode ??
      (currencyId ? '' : (this.selectedWallet()?.currencyCode ?? ''))
    );
  });

  /** Account created or archived account used — said under the currency field. */
  readonly currencyNote = computed(() => {
    const currencyId = this.selectedCurrencyId();
    if (!this.selectedWallet() || !currencyId || !this.selectedWallet()?.accounts) {
      return null;
    }
    return operationCurrencyNote(this.selectedAccounts(), currencyId, this.selectedCurrencyCode());
  });

  readonly form = this.formBuilder.nonNullable.group({
    walletId: ['', Validators.required],
    operationTypeId: ['', Validators.required],
    currencyId: [''],
    amount: ['', [Validators.required, amountValidator]],
    operationDate: [this.today(), Validators.required],
  });

  // ---- Expense split preview (ADR-0012 §2, М7) ----

  readonly split = signal<SplitState>({ status: 'idle' });
  /** Rates the user typed, by account id (units of the account currency for 1 unit of the operation currency). */
  readonly rateOverrides = signal<Record<string, string>>({});
  /** Raw text of the rate inputs (an invalid entry keeps the last valid rate in `rateOverrides`). */
  readonly rateInputs = signal<Record<string, string>>({});
  private readonly splitRequests = new Subject<SplitKey | null>();

  readonly splitProposal = computed(() => {
    const state = this.split();
    return state.status === 'ready' ? state.proposal : null;
  });
  readonly splitRows = computed<SplitPreviewRow[]>(() => {
    const proposal = this.splitProposal();
    return proposal ? previewRows(proposal, this.rateOverrides()) : [];
  });
  /** The preview is shown only when the expense really spills onto other accounts or leaves a negative rest. */
  readonly showSplit = computed(() => {
    const proposal = this.splitProposal();
    return !!proposal && (needsSplit(proposal) || proposal.accountsWithoutRate.length > 0);
  });

  constructor() {
    this.form.controls.operationTypeId.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((typeId) => this.updateSelectedBehaviorKind(typeId));

    this.form.controls.walletId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((walletId) => {
      this.selectedWalletId.set(walletId || null);
      this.applyDefaultCurrency();
    });

    this.form.controls.currencyId.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((currencyId) => this.selectedCurrencyId.set(currencyId || null));

    this.form.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => this.requestSplit());

    this.splitRequests
      .pipe(
        distinctUntilChanged(
          (previous, current) =>
            previous?.walletId === current?.walletId &&
            previous?.currencyId === current?.currencyId &&
            previous?.amount === current?.amount &&
            previous?.operationId === current?.operationId,
        ),
        debounceTime(SPLIT_DEBOUNCE_MS),
        // A newer amount/wallet/currency cancels the request in flight, so a late answer never overwrites a newer one.
        switchMap((key) => {
          if (!key) {
            return of<SplitState>({ status: 'idle' });
          }
          return this.operationsService.proposeExpenseSplit(key).pipe(
            map((proposal): SplitState => ({ status: 'ready', key, proposal })),
            // The preview is a hint: on failure the server still splits the expense by itself.
            catchError(() => of<SplitState>({ status: 'error', key })),
            startWith<SplitState>({ status: 'loading', key }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((state) => {
        if (state.status !== 'loading') {
          this.rateOverrides.set({});
          this.rateInputs.set({});
        }
        this.split.set(state);
      });

    effect(() => {
      const kind = this.presetKind();
      if (kind) {
        untracked(() => this.kind.set(kind));
      }
    });

    // The wallet list may arrive after the form is opened — apply the preset once it contains the wallet.
    effect(() => {
      const walletId = this.presetWalletId();
      const wallets = this.wallets();
      if (this.presetWalletApplied || !walletId || this.isEditMode() || !wallets.some((wallet) => wallet.id === walletId)) {
        return;
      }
      this.presetWalletApplied = true;
      untracked(() => {
        if (!this.form.controls.walletId.value) {
          this.form.controls.walletId.setValue(walletId);
        }
      });
    });

    // The accounts of the chosen wallet may arrive after the wallet itself (a reload): fill the default currency then.
    effect(() => {
      this.wallets();
      untracked(() => {
        if (!this.form.controls.currencyId.value) {
          this.applyDefaultCurrency();
        }
      });
    });

    effect(() => {
      const operation = this.editingOperation();
      if (operation) {
        this.form.patchValue({
          walletId: operation.walletId,
          operationTypeId: operation.operationTypeId ?? '',
          currencyId: operation.amount.currencyId,
          amount: operation.amount.amount,
          operationDate: operation.operationDate,
        });
        this.updateSelectedBehaviorKind(operation.operationTypeId);
        this.selectedWalletId.set(operation.walletId);
        this.selectedCurrencyId.set(operation.amount.currencyId);
      }
    });

    // screen-spec.md "Операции": ожидание блокирует поля, не только повторную
    // отправку (submit() guard above already blocks that part).
    effect(() => {
      if (this.isSubmitting()) {
        this.form.disable({ emitEvent: false });
      } else {
        this.form.enable({ emitEvent: false });
      }
    });
  }

  submit(): void {
    if (this.form.invalid || this.isSubmitting()) {
      return;
    }

    const value = this.form.getRawValue();
    const adjustment = this.isAdjustment() ? { adjustmentMode: 'Delta' as const } : {};
    const parts = this.partsForSubmit(value);
    const partsField = parts !== undefined ? { parts } : {};

    const editing = this.editingOperation();
    if (editing) {
      // Omitted currency keeps the operation's currency (openapi OperationUpdateRequest).
      const currency = value.currencyId && value.currencyId !== editing.amount.currencyId ? { currencyId: value.currencyId } : {};
      const request: UpdateOperationRequest = {
        walletId: value.walletId,
        operationTypeId: value.operationTypeId,
        amount: value.amount,
        operationDate: value.operationDate,
        ...currency,
        ...partsField,
        ...adjustment,
      };
      this.save.emit(request);
      return;
    }

    const request: CreateOperationRequest = {
      walletId: value.walletId,
      operationTypeId: value.operationTypeId,
      amount: value.amount,
      operationDate: value.operationDate,
      ...(value.currencyId && { currencyId: value.currencyId }),
      ...partsField,
      ...adjustment,
    };
    this.save.emit(request);
  }

  /** The user corrects the rate of a part taken from another account (М7); an invalid value is shown, not applied. */
  setRate(accountId: string, raw: string): void {
    this.rateInputs.update((inputs) => ({ ...inputs, [accountId]: raw }));
    const rate = parseRateInput(raw);
    if (rate) {
      this.rateOverrides.update((overrides) => ({ ...overrides, [accountId]: rate }));
    }
  }

  /** Back to the current rate of the proposal. */
  resetRate(accountId: string): void {
    const without = (values: Record<string, string>) => Object.fromEntries(Object.entries(values).filter(([id]) => id !== accountId));
    this.rateInputs.update(without);
    this.rateOverrides.update(without);
  }

  rateInputValue(row: SplitPreviewRow): string {
    return (row.accountId && this.rateInputs()[row.accountId]) ?? row.rate;
  }

  isRateInvalid(row: SplitPreviewRow): boolean {
    const raw = row.accountId ? this.rateInputs()[row.accountId] : undefined;
    return raw !== undefined && parseRateInput(raw) === null;
  }

  currencyCodeOf(currencyId: string): string {
    return (
      this.currencies().find((currency) => currency.id === currencyId)?.code ??
      this.selectedAccounts().find((account) => account.currencyId === currencyId)?.currencyCode ??
      ''
    );
  }

  /** Codes of the accounts the proposal could not use for a missing rate. */
  readonly accountsWithoutRateText = computed(() =>
    (this.splitProposal()?.accountsWithoutRate ?? [])
      .map((id) => this.selectedAccounts().find((account) => account.id === id)?.currencyCode ?? '')
      .filter(Boolean)
      .join(', '),
  );

  readonly hasUncovered = computed(() => {
    const proposal = this.splitProposal();
    return !!proposal && isPositiveAmount(proposal.uncoveredAmount.amount);
  });

  /** Switches the create-form segment; a selected type of another kind is cleared (it is no longer offered). */
  selectKind(kind: OperationKind): void {
    if (this.kind() === kind || this.isSubmitting()) {
      return;
    }
    this.kind.set(kind);
    const typeId = this.form.controls.operationTypeId.value;
    if (typeId && !this.visibleOperationTypes().some((type) => type.id === typeId)) {
      this.form.controls.operationTypeId.setValue('');
      this.form.controls.operationTypeId.markAsUntouched();
    }
  }

  /** The new type is selected right away; its behavior kind is taken from the dialog, as the `operationTypes` input updates later. */
  onOperationTypeCreated(created: CreatedOperationType): void {
    this.isCreatingOperationType.set(false);
    // A type of another behavior kind moves the segment with it, so the selection stays visible.
    const createdKind = OPERATION_KINDS.find((option) => option.value === created.behaviorKindCode)?.value;
    if (createdKind && !this.isEditMode()) {
      this.kind.set(createdKind);
    }
    this.operationTypeCreated.emit(created);
    this.form.controls.operationTypeId.setValue(created.operationType.id);
    this.form.controls.operationTypeId.markAsTouched();
    this.selectedBehaviorKindCode.set(created.behaviorKindCode || null);
    this.requestSplit();
  }

  onCancel(): void {
    this.cancel.emit();
  }

  walletError(): string | null {
    return fieldError(this.form.controls.walletId, 'Выберите кошелек');
  }

  operationTypeError(): string | null {
    return fieldError(this.form.controls.operationTypeId, 'Выберите тип операции');
  }

  operationDateError(): string | null {
    return fieldError(this.form.controls.operationDate, 'Укажите дату');
  }

  amountError(): string | null {
    return fieldError(this.form.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число с точкой в качестве разделителя (например, 1234.56)',
    });
  }

  /**
   * Hint under the amount of an adjustment (the label is "Изменение на сумму (+/−)"): the sign carries the direction
   * of the change, and the way to state the actual balance for a date is the separate "Указать баланс" action
   * (ADR-0003 §6, p.9; the hint is plain text, as a link would have to close this dialog and open the other one).
   */
  readonly amountHint = computed(() =>
    this.isAdjustment()
      ? 'Изменение на сумму: плюс увеличивает баланс, минус уменьшает. ' +
        'Чтобы задать фактический баланс на дату, используйте «Указать баланс»'
      : null,
  );

  /**
   * A chosen wallet of a new operation gets its default currency. An edited operation keeps its currency even when
   * moved to another wallet (the amount means money of that currency; a missing account is created, К1).
   */
  private applyDefaultCurrency(): void {
    if (this.editingOperation()) {
      return;
    }
    const wallet = this.selectedWallet();
    const currencyId = wallet ? defaultOperationCurrencyId(wallet.accounts ?? [], wallet.displayCurrencyId ?? null) : null;
    this.form.controls.currencyId.setValue(currencyId ?? '');
  }

  private requestSplit(): void {
    const value = this.form.getRawValue();
    const amount = value.amount.trim();
    const ready = this.isExpense() && !!value.walletId && !!value.currencyId && isPositiveAmount(amount);
    this.splitRequests.next(
      ready ? { walletId: value.walletId, currencyId: value.currencyId, amount, operationId: this.editingOperation()?.id ?? null } : null,
    );
  }

  /** Explicit parts only for an expense whose proposal still matches the form (otherwise the server splits). */
  private partsForSubmit(value: { walletId: string; currencyId: string; amount: string }) {
    const state = this.split();
    if (!this.isExpense() || state.status !== 'ready') {
      return undefined;
    }
    const matches =
      state.key.walletId === value.walletId && state.key.currencyId === value.currencyId && state.key.amount === value.amount.trim();
    return matches ? explicitParts(state.proposal, this.splitRows()) : undefined;
  }

  private updateSelectedBehaviorKind(typeId: string | null): void {
    const type = this.operationTypes().find((candidate) => candidate.id === typeId);
    this.selectedBehaviorKindCode.set(type?.behaviorKindCode ?? null);
  }

  private today(): string {
    return new Date().toISOString().slice(0, 10);
  }
}
