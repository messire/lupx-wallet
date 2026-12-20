import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject, catchError, debounceTime, map, merge, of, switchMap } from 'rxjs';
import { todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { amountValidator } from '@shared/money/money';
import { fieldError } from '@shared/forms/field-error';
import {
  CreateOperationRequest,
  Operation,
  OperationPartRequest,
  UpdateOperationRequest,
} from '../../../../data-access/operations/operations-api.models';
import {
  OPERATION_DESCRIPTION_MAX_LENGTH,
  OPERATION_KINDS,
  OperationAccountOption,
  OperationCurrencyOption,
  OperationFormKind,
  OperationTypeOption,
  defaultOperationCurrencyId,
  descriptionLengthValidator,
  kindHasDescription,
  normalizeDescription,
  operationCurrencyNote,
} from '../../operations.models';
import { OperationsApiService } from '../../../../data-access/operations/operations-api.service';
import { SuggestInputComponent } from '@shared/ui/suggest-input/suggest-input.component';
import { ExpenseSplitPreviewComponent } from '@shared/transfers/expense-split-preview/expense-split-preview.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { AmountInputDirective } from '@shared/money/amount-input.directive';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { CreatedOperationType, OperationTypeCreateDialogComponent } from '@shared/operation-types/operation-type-create-dialog/operation-type-create-dialog.component';
import { OperationTypePickerComponent, OperationTypePickerDirection } from '@shared/operation-types/operation-type-picker/operation-type-picker.component';
import { OperationTypesEditorReturn } from '@shared/operation-types/operation-types-editor-return';
import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import { OperationTypeDirection } from '../../../../data-access/reference-data/operation-type-tree';
import { LastExpenseChoice, LastOperationDate } from '../../last-operation-date';

/** Key of the form draft saved before «Открыть справочник» (issue #65 §6), create and edit alike. */
export const OPERATION_FORM_DRAFT_KEY = 'operation-form';

/** The saved form draft. */
export interface OperationFormDraft {
  kind: OperationFormKind;
  /** Edit mode: the edited operation as it was opened (the page reopens its edit form); absent/null — create. */
  editing?: Operation | null;
  walletId: string;
  operationTypeId: string;
  currencyId: string;
  amount: string;
  operationDate: string;
  /** Issue #130 (absent in a draft saved before it). */
  description?: string;
}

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
  /** An archived wallet is never filled in from the last created expense (issue #136). */
  isArchived?: boolean;
}

/** What the expense split preview was computed for: its parts are only sent while the form still matches. */
interface SplitKey {
  walletId: string;
  currencyId: string;
  amount: string;
  operationDate: string;
}

/**
 * Operation create/edit form (UC-11 income, UC-12 expense, UC-13 edit, UC-24
 * adjustment). An adjustment (selected operation type has behaviorKind = DeltaAdjustment)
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
 * shows the shared expense split preview (POST /operations/expense-split, the same one as the fund expense, plan
 * execution and loan payment) where the user corrects the rate of a part (М7) or gives the rate of an account that has
 * none (UC-12); then the parts are sent explicitly, otherwise the server splits by the same policy.
 */
@Component({
  selector: 'app-operation-form',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    ButtonComponent,
    FieldComponent,
    FieldControlDirective, AmountInputDirective,
    SelectComponent,
    SelectOptionDirective,
    DateInputComponent,
    OperationTypeCreateDialogComponent,
    OperationTypePickerComponent,
    ExpenseSplitPreviewComponent,
    SuggestInputComponent,
  ],
  templateUrl: './operation-form.component.html',
  styleUrl: './operation-form.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OperationFormComponent {
  private readonly formBuilder = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly typesStore = inject(OperationTypesStore);
  private readonly editorReturn = inject(OperationTypesEditorReturn);
  private readonly lastOperationDate = inject(LastOperationDate);
  private readonly operationsApi = inject(OperationsApiService);

  readonly wallets = input.required<WalletOption[]>();
  /** Only active types allowed for direct creation via /operations (behavior Income, Expense or DeltaAdjustment). */
  readonly operationTypes = input.required<OperationTypeOption[]>();
  /** Active currencies — the choice of the operation currency (ADR-0012 §2, К1). */
  readonly currencies = input<OperationCurrencyOption[]>([]);
  readonly editingOperation = input<Operation | null>(null);
  readonly isSubmitting = input(false);
  readonly errorMessage = input<string | null>(null);
  /** Create mode: wallet selected on open (e.g. the wallet the form was opened from); ignored when not in `wallets`. */
  readonly presetWalletId = input<string | null>(null);
  /** Create mode: segment selected on open; `Expense` by default. */
  readonly presetKind = input<OperationFormKind | null>(null);
  /**
   * Create mode: the operation date on open (`yyyy-MM-dd`, e.g. the calendar day the form was opened from — issue #65
   * §3). When null: the date of the operation created within the last hour ({@link LastOperationDate}, UC-11/UC-12),
   * otherwise today. The server's rule «not later than today» is unchanged.
   */
  readonly presetDate = input<string | null>(null);
  /** Restore the draft saved before «Открыть справочник» (`?draft=operation-form` of the return URL), create or edit. */
  readonly restoreDraft = input(false);

  readonly save = output<CreateOperationRequest | UpdateOperationRequest>();
  readonly cancel = output<void>();
  /** A new operation type was created from the "+ добавить новый" row — the caller adds it to `operationTypes`. */
  readonly operationTypeCreated = output<CreatedOperationType>();
  /**
   * Корректировка → «Итоговый баланс»: the user wants to enter the resulting balance instead of the difference.
   * The caller switches to the «Указать баланс» form (ADR-0003 §6) for the chosen wallet and the account in the chosen currency.
   */
  readonly statedBalanceRequested = output<{ walletId: string | null; accountId: string | null }>();

  /** Why «Итоговый баланс» cannot be opened for the chosen wallet and currency (no account in it); null when it can. */
  readonly statedBalanceBlocked = signal<string | null>(null);

  /** The "+ добавить новый" dialog of the operation-type dropdown is open (ADR-0009 §7). */
  readonly isCreatingOperationType = signal(false);

  readonly isEditMode = computed(() => this.editingOperation() !== null);

  protected readonly kindOptions = OPERATION_KINDS;
  /** Selected segment of the create form. */
  readonly kind = signal<OperationFormKind>('Expense');
  /**
   * Types offered in the dropdown: all of them while editing (the type of an existing operation stays
   * selectable as before); in create mode only the selected segment's types (the behavior comes with the type).
   */
  readonly visibleOperationTypes = computed<OperationTypeOption[]>(() => {
    const types = this.operationTypes();
    if (this.isEditMode()) {
      return types;
    }
    const kind = this.kind();
    return types.filter((type) => type.behaviorKindCode === kind);
  });
  /**
   * Income and expense types are chosen in the tree selector (ADR-0018 §3); a manual adjustment keeps its flat list.
   * While editing, the selector offers both directions (the type may change the kind, UC-13) unless the operation is
   * an adjustment.
   */
  readonly usesTreePicker = computed(() =>
    this.isEditMode() ? this.selectedBehaviorKindCode() !== 'DeltaAdjustment' : this.kind() !== 'DeltaAdjustment',
  );
  readonly pickerDirections = computed<readonly OperationTypeDirection[]>(() => {
    if (this.isEditMode()) {
      return ['Expense', 'Income'];
    }
    const kind = this.kind();
    return kind === 'Income' ? ['Income'] : ['Expense'];
  });
  private presetWalletApplied = false;
  private draftRestored = false;
  /**
   * Issue #136: the wallet, type and currency of the expense created within the last hour, offered to a new expense.
   * `undefined` — not decided yet (decided on the first run, once the inputs are set); null — nothing to offer.
   */
  private rememberedExpense: LastExpenseChoice | null | undefined = undefined;
  /** Each remembered field is tried once, when its reference list has arrived (see {@link applyRememberedExpense}). */
  private rememberedWalletPending = true;
  private rememberedCurrencyPending = false;
  private rememberedTypePending = true;
  readonly selectedBehaviorKindCode = signal<OperationTypeOption['behaviorKindCode'] | null>(null);
  readonly isAdjustment = computed(() => this.selectedBehaviorKindCode() === 'DeltaAdjustment');
  readonly isExpense = computed(() => this.selectedBehaviorKindCode() === 'Expense');

  readonly selectedWalletId = signal<string | null>(null);
  readonly selectedCurrencyId = signal<string | null>(null);
  private readonly selectedWallet = computed(() => this.wallets().find((wallet) => wallet.id === this.selectedWalletId()) ?? null);
  readonly selectedAccounts = computed<OperationAccountOption[]>(() => this.selectedWallet()?.accounts ?? []);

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
    currencyId: ['', Validators.required],
    amount: ['', [Validators.required, amountValidator]],
    operationDate: [this.lastOperationDate.recent() ?? this.today(), Validators.required],
    /** Issue #130: free text, ≤ 255 characters after trimming; income and expense only. */
    description: ['', descriptionLengthValidator],
  });

  // ---- Description (issue #130) ----

  /**
   * The «Описание» field is shown for an income or an expense — the behavior of the chosen type, or the create-form
   * segment while no type is chosen yet; never for a delta adjustment.
   */
  readonly showDescription = computed(() =>
    kindHasDescription(this.selectedBehaviorKindCode() ?? (this.isEditMode() ? null : this.kind())),
  );
  /** Descriptions already used in the chosen category (GET /operations/description-suggestions). */
  readonly descriptionSuggestions = signal<string[]>([]);
  /** Suggestions are asked for only once the user reaches the field (no request for a form that never uses it). */
  private descriptionEngaged = false;
  private readonly suggestionRequests = new Subject<{ typeId: string; text: string }>();

  // ---- Expense split preview (ADR-0012 §2, М7; UC-12) ----

  /** The amount text, for the preview (it asks the server once the amount is positive). */
  readonly amountValue = signal('');
  /** The operation date, for the preview (accounts whose accounting starts later are not proposed). */
  readonly operationDateValue = signal(this.form.controls.operationDate.value);
  /** Explicit parts from the preview; null — the server splits by itself. */
  private readonly splitParts = signal<OperationPartRequest[] | null>(null);
  /** The form values the preview's parts were computed for. */
  private splitPartsKey: SplitKey | null = null;
  /** False while a rate in the preview is invalid or a required rate is missing (R1, UC-12). */
  readonly splitValid = signal(true);

  /** The preview is asked for an expense only. */
  readonly showSplitPreview = computed(() => this.isExpense());
  readonly isSplitBlocking = computed(() => this.isExpense() && !this.splitValid());

  constructor() {
    this.form.controls.operationTypeId.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((typeId) => {
        this.updateSelectedBehaviorKind(typeId);
        this.onDescriptionCategoryChanged(typeId);
      });

    // The suggestions follow the category and the typed text; a newer request cancels an older one (switchMap), so a
    // late answer for another category never shows up. Typing is debounced, a category change is asked at once.
    merge(
      this.suggestionRequests.pipe(map((request) => ({ ...request, immediate: true }))),
      this.form.controls.description.valueChanges.pipe(
        debounceTime(200),
        map((text) => ({ typeId: this.form.controls.operationTypeId.value, text: text ?? '', immediate: false })),
      ),
    )
      .pipe(
        switchMap(({ typeId, text }) =>
          this.descriptionEngaged && typeId && this.showDescription()
            ? this.operationsApi.descriptionSuggestions(typeId, text).pipe(catchError(() => of<string[]>([])))
            : of<string[]>([]),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((suggestions) => this.descriptionSuggestions.set(suggestions));

    this.form.controls.walletId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((walletId) => {
      this.selectedWalletId.set(walletId || null);
      this.statedBalanceBlocked.set(null);
      this.applyDefaultCurrency();
    });

    this.form.controls.currencyId.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((currencyId) => {
        this.selectedCurrencyId.set(currencyId || null);
        this.statedBalanceBlocked.set(null);
      });

    this.form.controls.amount.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((amount) => this.amountValue.set(amount ?? ''));

    this.form.controls.operationDate.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((date) => this.operationDateValue.set(date ?? ''));

    effect(() => {
      const kind = this.presetKind();
      if (kind) {
        untracked(() => this.kind.set(kind));
      }
    });

    effect(() => {
      if (this.restoreDraft() && !this.draftRestored && !untracked(() => this.isEditMode())) {
        this.draftRestored = true;
        untracked(() => this.applyDraft());
      }
    });

    // The store may load after the value is set (a reload): resolve the behavior of the selected type then.
    effect(() => {
      this.typesStore.index();
      untracked(() => {
        if (!this.selectedBehaviorKindCode()) {
          this.updateSelectedBehaviorKind(this.form.controls.operationTypeId.value || null);
        }
      });
    });

    effect(() => {
      const date = this.presetDate();
      if (date && /^\d{4}-\d{2}-\d{2}$/.test(date) && !untracked(() => this.isEditMode())) {
        untracked(() => this.form.controls.operationDate.setValue(date));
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

    // Issue #136: the choice of the last created expense fills a new expense once the reference lists arrive.
    effect(() => {
      this.wallets();
      this.operationTypes();
      this.currencies();
      this.presetWalletId();
      this.presetKind();
      // A list that arrived while the segment showed another kind is applied once the user is back on «Расход».
      this.kind();
      this.editingOperation();
      this.restoreDraft();
      untracked(() => this.applyRememberedExpense());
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
          description: operation.description ?? '',
        });
        this.amountValue.set(operation.amount.amount);
        this.operationDateValue.set(operation.operationDate);
        this.updateSelectedBehaviorKind(operation.operationTypeId);
        this.selectedWalletId.set(operation.walletId);
        this.selectedCurrencyId.set(operation.amount.currencyId);
        // Back from the reference editor: the values the user had entered replace the operation's own.
        if (untracked(() => this.restoreDraft()) && !this.draftRestored) {
          this.draftRestored = true;
          untracked(() => this.applyDraft());
        }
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
    if (this.form.invalid || this.isSubmitting() || this.isSplitBlocking()) {
      return;
    }

    const value = this.form.getRawValue();
    const adjustment = this.isAdjustment() ? { adjustmentMode: 'Delta' as const } : {};
    const parts = this.partsForSubmit(value);
    const partsField = parts !== undefined ? { parts } : {};

    // Issue #130: trimmed, empty → null; only an income or an expense carries one.
    const description = this.showDescription() ? normalizeDescription(value.description) : null;

    const editing = this.editingOperation();
    if (editing) {
      // Omitted currency keeps the operation's currency (openapi OperationUpdateRequest); on a move to another wallet
      // the selected one is sent explicitly.
      const walletChanged = value.walletId !== editing.walletId;
      const currency =
        value.currencyId && (walletChanged || value.currencyId !== editing.amount.currencyId)
          ? { currencyId: value.currencyId }
          : {};
      const request: UpdateOperationRequest = {
        walletId: value.walletId,
        operationTypeId: value.operationTypeId,
        amount: value.amount,
        operationDate: value.operationDate,
        ...currency,
        ...partsField,
        ...adjustment,
        // Always sent on an edit: null clears the description (an absent field would keep it, openapi).
        description,
      };
      this.save.emit(request);
      return;
    }

    const request: CreateOperationRequest = {
      walletId: value.walletId,
      operationTypeId: value.operationTypeId,
      amount: value.amount,
      operationDate: value.operationDate,
      currencyId: value.currencyId,
      ...partsField,
      ...adjustment,
      ...(description ? { description } : {}),
    };
    this.save.emit(request);
  }

  onSplitPartsChange(parts: OperationPartRequest[] | null): void {
    const value = this.form.getRawValue();
    this.splitParts.set(parts);
    this.splitPartsKey = {
      walletId: value.walletId,
      currencyId: value.currencyId,
      amount: value.amount.trim(),
      operationDate: value.operationDate,
    };
  }

  onSplitValidChange(valid: boolean): void {
    this.splitValid.set(valid);
  }

  /** Switches the create-form segment; a selected type of another kind is cleared (it is no longer offered). */
  selectKind(kind: OperationFormKind): void {
    if (this.kind() === kind || this.isSubmitting()) {
      return;
    }
    this.kind.set(kind);
    const typeId = this.form.controls.operationTypeId.value;
    if (typeId && !this.visibleOperationTypes().some((type) => type.id === typeId)) {
      this.form.controls.operationTypeId.setValue('');
      this.form.controls.operationTypeId.markAsUntouched();
    }
    if (!this.showDescription() && this.form.controls.description.value) {
      this.form.controls.description.setValue('');
    }
  }

  /** Корректировка → «Итоговый баланс»: hands the chosen wallet and the account of the chosen currency to the caller. */
  requestStatedBalance(): void {
    if (this.isSubmitting()) {
      return;
    }
    const walletId = this.selectedWalletId();
    const currencyId = this.selectedCurrencyId();
    const account = this.selectedWallet()?.accounts?.find((item) => item.currencyId === currencyId) ?? null;
    // A stated balance belongs to an existing account: a currency the wallet has no account in is not swapped
    // for another account silently — the user is told and stays in the form.
    if (walletId && currencyId && !account) {
      this.statedBalanceBlocked.set(
        `В кошельке нет счёта в ${this.selectedCurrencyCode() ?? 'этой валюте'}: итоговый баланс указывается по существующему счёту`,
      );
      return;
    }
    this.statedBalanceBlocked.set(null);
    this.statedBalanceRequested.emit({ walletId, accountId: account?.id ?? null });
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
  }

  onCancel(): void {
    this.cancel.emit();
  }

  currencyError(): string | null {
    return fieldError(this.form.controls.currencyId, 'Выберите валюту');
  }

  walletError(): string | null {
    return fieldError(this.form.controls.walletId, 'Выберите кошелек');
  }

  operationTypeError(): string | null {
    return fieldError(this.form.controls.operationTypeId, 'Выберите тип операции');
  }

  /** Too long is shown at once (no silent cut, issue #130), not only after the field is left. */
  descriptionError(): string | null {
    const error = this.form.controls.description.errors?.['descriptionLength'] as { actual: number } | undefined;
    return error ? `Не длиннее ${OPERATION_DESCRIPTION_MAX_LENGTH} символов — сейчас ${error.actual}` : null;
  }

  /** The description field got focus: from now on the suggestions of the category are kept up to date. */
  onDescriptionFocused(): void {
    if (!this.descriptionEngaged) {
      this.descriptionEngaged = true;
    }
    this.requestSuggestions(this.form.controls.operationTypeId.value);
  }

  /** A new category: the old suggestions go at once and the new category's ones are asked for. */
  private onDescriptionCategoryChanged(typeId: string | null): void {
    this.descriptionSuggestions.set([]);
    if (!this.showDescription()) {
      // A delta adjustment has no description: a text left in the hidden field would block or be sent.
      if (this.form.controls.description.value) {
        this.form.controls.description.setValue('', { emitEvent: false });
        this.form.controls.description.updateValueAndValidity({ emitEvent: false });
      }
      return;
    }
    if (this.descriptionEngaged) {
      this.requestSuggestions(typeId);
    }
  }

  private requestSuggestions(typeId: string | null): void {
    this.suggestionRequests.next({ typeId: typeId ?? '', text: this.form.controls.description.value ?? '' });
  }

  operationDateError(): string | null {
    return fieldError(this.form.controls.operationDate, 'Укажите дату');
  }

  amountError(): string | null {
    return fieldError(this.form.controls.amount, {
      required: 'Укажите сумму',
      amount: 'Сумма — число или выражение, например 1234.56 или 100+50',
    });
  }

  /**
   * Hint under the amount of an adjustment (the label is "Изменение на сумму (+/−)"): the sign carries the direction
   * of the change, and the way to state the actual balance for a date is the separate "Указать баланс" action
   * (ADR-0003 §6, p.9; the hint is plain text, as a link would have to close this dialog and open the other one).
   */
  readonly amountHint = computed(() =>
    this.isAdjustment()
      ? 'Плюс увеличивает баланс, минус уменьшает. Чтобы ввести итоговую сумму, выберите «Итоговый баланс»'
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

  /** Explicit parts only for an expense whose preview still matches the form (otherwise the server splits). */
  private partsForSubmit(value: {
    walletId: string;
    currencyId: string;
    amount: string;
    operationDate: string;
  }): OperationPartRequest[] | undefined {
    const parts = this.splitParts();
    const key = this.splitPartsKey;
    if (!this.isExpense() || !parts || !key) {
      return undefined;
    }
    const matches =
      key.walletId === value.walletId &&
      key.currencyId === value.currencyId &&
      key.amount === value.amount.trim() &&
      key.operationDate === value.operationDate;
    return matches ? parts : undefined;
  }

  private updateSelectedBehaviorKind(typeId: string | null): void {
    const type = this.operationTypes().find((candidate) => candidate.id === typeId);
    this.selectedBehaviorKindCode.set(type?.behaviorKindCode ?? this.typesStore.byId(typeId)?.behaviorKind ?? null);
  }

  /**
   * «Открыть справочник» in the selector (issue #65 §6): the form draft is saved (with the edited operation in edit
   * mode), the editor opens on the direction's tab and offers «Вернуться к операции», which reopens this form — create
   * or the same edit — with the draft.
   */
  openTypesEditor(direction: OperationTypePickerDirection): void {
    const value = this.form.getRawValue();
    const editing = this.editingOperation();
    const draft: OperationFormDraft = { kind: this.kind(), editing, ...value };
    this.editorReturn.open(OPERATION_FORM_DRAFT_KEY, draft, {
      kind: direction,
      typeId: value.operationTypeId || null,
      reopen: editing ? {} : { create: 'operation', kind: this.kind() },
    });
  }

  private applyDraft(): void {
    const value = this.editorReturn.take<OperationFormDraft>(OPERATION_FORM_DRAFT_KEY);
    if (!value) {
      return;
    }
    if (OPERATION_KINDS.some((option) => option.value === value.kind)) {
      this.kind.set(value.kind);
    }
    this.presetWalletApplied = true;
    this.form.patchValue({
      walletId: value.walletId ?? '',
      operationTypeId: value.operationTypeId ?? '',
      amount: value.amount ?? '',
      operationDate: value.operationDate || this.today(),
      description: value.description ?? '',
    });
    if (value.currencyId) {
      this.form.controls.currencyId.setValue(value.currencyId);
    }
    this.updateSelectedBehaviorKind(value.operationTypeId ?? null);
  }

  /**
   * Issue #136: a new expense opens with the wallet, «Тип» and operation currency of the expense created within the last
   * hour. Each field waits for its reference list and is tried once: a value entered by hand meanwhile, the draft of
   * «Открыть справочник», an explicit wallet of the opening (a wallet, the journal filter) and the edit mode win; an
   * income or an adjustment gets nothing. An unavailable value (an archived or deleted wallet, an inactive type or
   * currency) leaves the usual default of that field and keeps the other ones. The remembered currency follows the
   * remembered wallet only — another wallet gets its own default currency.
   */
  private applyRememberedExpense(): void {
    if (this.isEditMode() || this.restoreDraft()) {
      this.rememberedExpense = null;
    }
    if (this.rememberedExpense === undefined) {
      this.rememberedExpense = (this.presetKind() ?? 'Expense') === 'Expense' ? this.lastOperationDate.recentExpense() : null;
    }
    const choice = this.rememberedExpense;
    if (!choice || this.kind() !== 'Expense') {
      return;
    }
    const controls = this.form.controls;

    const wallets = this.wallets();
    if (this.rememberedWalletPending && wallets.length > 0) {
      this.rememberedWalletPending = false;
      const wallet = wallets.find((candidate) => candidate.id === choice.walletId && !candidate.isArchived);
      if (wallet && !this.presetWalletId() && !controls.walletId.value && !controls.walletId.dirty) {
        // Setting the wallet resets the currency to the wallet's default: a currency picked by hand meanwhile is kept.
        const manualCurrencyId = controls.currencyId.dirty ? controls.currencyId.value : null;
        controls.walletId.setValue(wallet.id);
        if (manualCurrencyId !== null) {
          controls.currencyId.setValue(manualCurrencyId);
        }
        this.rememberedCurrencyPending = true;
      }
    }

    const currencies = this.currencies();
    if (this.rememberedCurrencyPending && currencies.length > 0) {
      this.rememberedCurrencyPending = false;
      if (
        controls.walletId.value === choice.walletId &&
        !controls.currencyId.dirty &&
        currencies.some((currency) => currency.id === choice.currencyId)
      ) {
        controls.currencyId.setValue(choice.currencyId);
      }
    }

    const types = this.operationTypes();
    if (this.rememberedTypePending && types.length > 0) {
      this.rememberedTypePending = false;
      const type = types.find((candidate) => candidate.id === choice.operationTypeId && candidate.behaviorKindCode === 'Expense');
      if (type && !controls.operationTypeId.value && !controls.operationTypeId.dirty) {
        controls.operationTypeId.setValue(type.id);
      }
    }
  }

  private today(): string {
    return todayIsoDate();
  }
}
