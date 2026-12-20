import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subscription } from 'rxjs';
import { AbstractControl, FormBuilder, ReactiveFormsModule, ValidationErrors, ValidatorFn } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { appendPage } from '@shared/pagination/cursor-page';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { Money, formatAmount, formatMoney, isZeroAmount } from '@shared/money/money';
import { formatRate } from '@shared/money/rate-math';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import { OperationTypePickerComponent } from '@shared/operation-types/operation-type-picker/operation-type-picker.component';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { CreateOperationRequest, Operation, OperationKind, StatedBalanceResult, UpdateOperationRequest } from '../../../../data-access/operations/operations-api.models';
import { OperationsApiService } from '../../../../data-access/operations/operations-api.service';
import { OPERATION_FORM_DRAFT_KEY, OperationFormComponent, OperationFormDraft, WalletOption } from '../../components/operation-form/operation-form.component';
import { StatedBalanceFormComponent, StatedBalanceFormValue } from '../../components/stated-balance-form/stated-balance-form.component';
import { OperationCurrencyOption, OperationFormKind, OperationTypeOption, kindHasDescription, normalizeDescription, parseOperationKind } from '../../operations.models';
import { OperationRow, TransferSide, toOperationRows, transferAmountText, transferFeeText, transferRouteText } from '@shared/transfers/transfer-rows';
import { BadgeTone } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { CardComponent } from '@shared/ui/card/card.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { ToastComponent } from '@shared/ui/toast/toast.component';
import { MotionEventsService, operationChangeKind } from '../../../../core/motion/motion-events.service';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { OperationsJournalComponent } from '../../components/operations-journal/operations-journal.component';
import {
  OperationJournalRowViewModel,
  OperationsJournalIntent,
  OperationsJournalState,
  OperationsJournalViewModel,
} from '../../view-models/operations-journal.view-model';
import { OperationTypesEditorReturn } from '@shared/operation-types/operation-types-editor-return';
import { RecentOperationTypes } from '../../../../data-access/reference-data/recent-operation-types';
import { LastOperationDate } from '../../last-operation-date';

/**
 * UC-11 (income), UC-12 (expense), UC-13 (edit), UC-14 (delete), UC-15 (list),
 * UC-24 (adjustment by a signed delta, Q3; "Указать баланс" states the balance at the end
 * of a day). ADR-0014: the list holds transactions of every kind (`kind`). A transfer (UC-16, UC-17) is one
 * transaction — shown as one row «A → B» with both amounts (or per side, see `TRANSFER_ROW_MODE` in
 * shared/transfers/transfer-rows); it is not edited here and is managed from the "Transfers" screen.
 *
 * ADR-0003 §6: a correction amount (`kind = StatedBalanceCorrection`) is a system record reconciling the
 * operations with a stated balance. It is titled by its sign, marked with the "Система"
 * badge, and offers only the change history — it cannot be edited, deleted or restored.
 *
 * UI v2 (docs/design/v2/03 §3.2): applied filters live in the URL (`walletId`, `operationTypeId`,
 * `dateFrom`, `dateTo`) so a wallet can link to its operations and a reload keeps the list;
 * `?create=operation&kind=…` / `?create=stated-balance` open the forms prefilled with the filtered
 * wallet. Transfers are created on their own tab («Переводы»).
 *
 * Stage 2 (ADR-0012): amounts are shown in the operation's own currency (`amount.currencyId`), an expense taken from
 * several accounts lists its postings; the forms get the wallets' accounts (operation currency, stated balance per
 * account; `?create=stated-balance&accountId=` preselects the account).
 *
 * ADR-0002 §3/§5: deletion is soft and allowed for any date. A deleted operation
 * stays in the list (row class `is-deleted` + "Удалена" badge), cannot be edited
 * and can be restored without confirmation (the action is reversible).
 */
@Component({
  selector: 'app-operations',
  standalone: true,
  imports: [
    SelectComponent,
    SelectOptionDirective,
    DateInputComponent,
    ReactiveFormsModule,
    RouterLink,
    OperationFormComponent,
    StatedBalanceFormComponent,
    ButtonComponent,
    CardComponent,
    DialogComponent,
    FieldComponent,
    FieldControlDirective,
    ToastComponent,
    ThemeSlotComponent,
    OperationTypePickerComponent,
  ],
  templateUrl: './operations-page.component.html',
  styleUrl: './operations-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OperationsComponent implements OnInit {
  private readonly operationsService = inject(OperationsApiService);
  private readonly motionEvents = inject(MotionEventsService);
  private readonly walletsService = inject(WalletsApiService);
  private readonly referenceDataService = inject(ReferenceDataApiService);
  private readonly formBuilder = inject(FormBuilder);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly recentTypes = inject(RecentOperationTypes);
  private readonly lastOperationDate = inject(LastOperationDate);
  private readonly editorReturn = inject(OperationTypesEditorReturn);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly formatMoney = formatMoney;

  readonly wallets = signal<Wallet[]>([]);
  readonly currencies = signal<Currency[]>([]);
  private readonly typesStore = inject(OperationTypesStore);
  /** Every operation type, archived included (the shared store). */
  readonly operationTypesRaw = computed<OperationType[]>(() => [...this.typesStore.all()]);
  /** The form restores the draft saved before «Открыть справочник» (`?draft=operation-form`). */
  readonly restoreDraft = signal(false);
  /** The type filter's value — shows the «Только этот тип / Вся ветка» switch. */
  readonly filterTypeId = signal('');

  readonly operations = signal<Operation[]>([]);
  readonly nextCursor = signal<string | null>(null);
  readonly hasMore = signal(false);

  readonly isLoading = signal(false);
  readonly loadError = signal<string | null>(null);

  readonly isFormOpen = signal(false);
  readonly isSubmitting = signal(false);
  readonly submitError = signal<string | null>(null);
  readonly successMessage = signal<string | null>(null);
  readonly editingOperation = signal<Operation | null>(null);

  /** "Указать баланс" dialog (ADR-0003 §6): separate state from the operation form. */
  readonly isStatedBalanceFormOpen = signal(false);
  readonly isStatedBalanceSubmitting = signal(false);
  readonly statedBalanceError = signal<string | null>(null);

  /** Error of the last delete attempt — shown inside the confirmation dialog. */
  readonly deleteError = signal<string | null>(null);
  readonly isDeleting = signal(false);
  /** Error of the last restore attempt — shown as an error toast (restore has no confirm dialog). */
  readonly restoreError = signal<string | null>(null);
  readonly isRestoring = signal(false);
  /** UC-14: deletion is soft (the record stays in the list and can be restored), but it still changes
   *  balances — require confirmation (mirrors Wallets' archive/delete confirm). */
  readonly pendingDeleteOperation = signal<Operation | null>(null);
  /** screen-spec.md "Операции": действия строки находятся под «···». */
  readonly pendingRowActionsOperation = signal<Operation | null>(null);

  readonly filterForm = this.formBuilder.nonNullable.group(
    {
      walletId: [''],
      operationTypeId: [''],
      /** «Вся ветка» of the chosen type (ADR-0018 §2); false — «Только этот тип». */
      includeTypeDescendants: [false],
      dateFrom: [''],
      dateTo: [''],
      /** Issue #130: a substring of the description (case-insensitive, the server searches before pagination). */
      search: [''],
    },
    { validators: reverseDateRangeValidator },
  );

  /** screen-spec.md "Операции": пустой результат фильтра предлагает сброс, а не
   *  общий пустой список — отдельно от `operations().length === 0`, т.к. само по
   *  себе оно не говорит, применены ли сейчас фильтры. Снимок на момент последней
   *  успешно применённой загрузки, а не текущее (возможно, ещё не отправленное)
   *  состояние `filterForm`. */
  readonly hasActiveFilters = signal(false);
  /** Number of filters of the last applied load — the mobile «Фильтры · N» toggle. */
  readonly activeFilterCount = signal(0);
  /** Filters of the last applied load (the list shows them; the form may hold an unapplied draft). */
  private readonly appliedFilters = signal({
    walletId: '',
    operationTypeId: '',
    includeTypeDescendants: false,
    dateFrom: '',
    dateTo: '',
    search: '',
  });
  /** The first URL emission always loads, even with no filters in it. */
  private filtersInitialized = false;
  /** The in-flight list request (first page or «Загрузить ещё»): a newer filter load cancels it, so a late response can't overwrite the list. */
  private operationsRequest?: Subscription;
  /** Mobile only: the filter panel is collapsed behind a toggle (05 «Фильтры и периоды»); desktop always shows it. */
  readonly filtersExpanded = signal(false);

  /** Prefill of the create forms: the applied wallet filter, or the wallet the page was opened from. */
  readonly presetWalletId = signal<string | null>(null);
  readonly presetKind = signal<OperationFormKind | null>(null);
  /** Date of the create form opened with `?date=` (a calendar day, issue #65 §3); null — today. */
  readonly presetDate = signal<string | null>(null);
  /** Account of «Указать баланс» opened from an account row of the wallet detail. */
  readonly presetAccountId = signal<string | null>(null);

  /** Rows of the list: a transfer is one row or one row per side (`TRANSFER_ROW_MODE`). */
  readonly rows = computed<OperationRow[]>(() => toOperationRows(this.operations()));

  /** Keys of rows that start a new date — the mobile list groups rows by date under a date heading. */
  readonly dateGroupStarts = computed(() => {
    const starts = new Set<string>();
    let previousDate: string | null = null;
    for (const row of this.rows()) {
      if (row.operation.operationDate !== previousDate) {
        starts.add(row.key);
        previousDate = row.operation.operationDate;
      }
    }
    return starts;
  });

  /** Default renderer of slot `operations.journal` (ADR-0015 §4). */
  readonly journalRenderer = OperationsJournalComponent;

  /** View model of slot `operations.journal`: the list state and ready-to-display rows. */
  readonly journalVm = computed<OperationsJournalViewModel>(() => {
    const rows = this.rows();
    const starts = this.dateGroupStarts();
    return {
      state: this.journalState(),
      errorMessage: this.loadError(),
      rows: rows.map((row) => this.journalRow(row, starts.has(row.key))),
      hasMore: this.hasMore(),
      loadingMore: this.isLoading(),
    };
  });

  /** Wallets for the form/filter dropdowns, with their accounts (ADR-0012 §1). */
  readonly walletOptions = computed<WalletOption[]>(() => {
    const currencies = new Map(this.currencies().map((currency) => [currency.id, currency.code]));
    return this.wallets().map((wallet) => ({
      id: wallet.id,
      name: wallet.name,
      currencyCode: currencies.get(wallet.displayCurrencyId) ?? '',
      accountingStartDate: wallet.accountingStartDate,
      displayCurrencyId: wallet.displayCurrencyId,
      isArchived: wallet.isArchived,
      accounts: (wallet.accounts ?? []).map((account) => ({
        id: account.id,
        currencyId: account.currencyId,
        currencyCode: currencies.get(account.currencyId) ?? '',
        accountingStartDate: account.accountingStartDate,
        isArchived: account.isArchived,
      })),
    }));
  });

  /** Active currencies — the operation currency is any of them (a missing account is created, К1). */
  readonly currencyOptions = computed<OperationCurrencyOption[]>(() =>
    this.currencies().map((currency) => ({ id: currency.id, code: currency.code, name: currency.name })),
  );

  /** All active operation types with their behavior — for the filter. */
  readonly allOperationTypeOptions = computed<OperationTypeOption[]>(() =>
    this.operationTypesRaw().map((type) => ({ id: type.id, name: type.name, behaviorKindCode: type.behaviorKind })),
  );

  /**
   * Types allowed for creation via /operations: active ones, never a former «Transfer» type (deactivated, ADR-0014
   * §2); an edited operation keeps its current (possibly archived) type.
   */
  readonly creatableOperationTypeOptions = computed<OperationTypeOption[]>(() => {
    const currentId = this.editingOperation()?.operationTypeId ?? null;
    return this.operationTypesRaw()
      .filter((type) => type.behaviorKind !== 'Transfer' && (type.isActive || type.id === currentId))
      .map((type) => ({ id: type.id, name: this.typesStore.path(type.id), behaviorKindCode: type.behaviorKind }));
  });

  constructor() {
    this.filterForm.controls.operationTypeId.valueChanges
      .pipe(takeUntilDestroyed())
      .subscribe((typeId) => this.filterTypeId.set(typeId ?? ''));
  }

  ngOnInit(): void {
    // Applied filters come from the URL (a wallet's «Все операции» link, reload, bookmark). The route is
    // reused while the user stays on /operations, so a later URL change (the sidebar «Операции» link
    // without parameters, browser back) re-applies the filters from it, not only the first visit.
    // Global «Добавить» (shell header, docs/design/v2/01 «Сквозные сценарии») and a wallet's quick
    // actions open a form here via `?create=` (`&kind=` picks the segment of the operation form).
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const urlFilters = {
        walletId: params.get('walletId') ?? '',
        operationTypeId: params.get('operationTypeId') ?? '',
        includeTypeDescendants: params.get('includeTypeDescendants') === 'true',
        dateFrom: params.get('dateFrom') ?? '',
        dateTo: params.get('dateTo') ?? '',
        search: params.get('search') ?? '',
      };
      const applied = this.appliedFilters();
      const changed =
        !this.filtersInitialized ||
        urlFilters.walletId !== applied.walletId ||
        urlFilters.operationTypeId !== applied.operationTypeId ||
        urlFilters.includeTypeDescendants !== applied.includeTypeDescendants ||
        urlFilters.dateFrom !== applied.dateFrom ||
        urlFilters.dateTo !== applied.dateTo ||
        urlFilters.search !== applied.search;
      if (changed) {
        this.filtersInitialized = true;
        this.filterForm.reset(urlFilters);
        this.loadOperations();
      }

      const intent = params.get('create');
      // Back from the reference editor (`draft=operation-form`): the same form — create, or the edit of the saved
      // operation — reopens with the draft (issue #65 §6).
      const fromDraft = this.editorReturn.isRequested(params, OPERATION_FORM_DRAFT_KEY);
      const draftEditing = fromDraft ? (this.editorReturn.peek<OperationFormDraft>(OPERATION_FORM_DRAFT_KEY)?.editing ?? null) : null;
      if (draftEditing) {
        this.openEditForm(draftEditing, true);
      } else if (intent === 'operation') {
        this.openCreateForm(parseOperationKind(params.get('kind')), params.get('walletId'), params.get('date'), fromDraft);
      } else if (intent === 'stated-balance') {
        this.openStatedBalanceForm(params.get('walletId'), params.get('accountId'));
      } else if (!fromDraft) {
        return;
      }
      this.router.navigate([], {
        relativeTo: this.route,
        queryParams: params.has('accountId')
          ? { create: null, kind: null, date: null, draft: null, accountId: null }
          : { create: null, kind: null, date: null, draft: null },
        queryParamsHandling: 'merge',
        replaceUrl: true,
      });
    });
    this.loadWallets();
    this.loadCurrencies();
    this.loadOperationTypes();
  }

  loadWallets(): void {
    this.walletsService.list({ includeArchived: true, limit: 100 }).subscribe((page) => this.wallets.set(page.data));
  }

  loadCurrencies(): void {
    this.referenceDataService.listCurrencies({ limit: 100 }).subscribe((page) => this.currencies.set(page.data));
  }

  /** The full tree from the shared store (ADR-0018: no 100 limit); archived types name old operations. */
  loadOperationTypes(): void {
    this.typesStore.ensureLoaded();
  }

  /** "+ добавить новый" in the operation form (ADR-0009 §7): the store already holds it and re-reads the tree. */
  onOperationTypeCreated(operationType: OperationType): void {
    this.typesStore.upsert([operationType]);
  }

  /** «Только этот тип» / «Вся ветка» of the type filter. */
  setTypeScope(includeDescendants: boolean): void {
    this.filterForm.controls.includeTypeDescendants.setValue(includeDescendants);
  }

  loadOperations(): void {
    if (this.filterForm.invalid) {
      // screen-spec.md "Операции": обратный диапазон дат показывает ошибку, а не запрос.
      return;
    }

    this.isLoading.set(true);
    this.loadError.set(null);

    const filters = this.filterForm.getRawValue();
    filters.search = filters.search.trim();
    this.appliedFilters.set(filters);
    const count = [filters.walletId, filters.operationTypeId, filters.dateFrom, filters.dateTo, filters.search].filter(Boolean).length;
    this.hasActiveFilters.set(count > 0);
    this.activeFilterCount.set(count);
    this.operationsRequest?.unsubscribe();
    this.operationsRequest = this.operationsService
      .list({
        walletId: filters.walletId || undefined,
        operationTypeId: filters.operationTypeId || undefined,
        includeTypeDescendants: (filters.operationTypeId && filters.includeTypeDescendants) || undefined,
        dateFrom: filters.dateFrom || undefined,
        dateTo: filters.dateTo || undefined,
        search: filters.search || undefined,
      })
      .subscribe({
        next: (page) => {
          this.operations.set(page.data);
          this.nextCursor.set(page.pagination.nextCursor);
          this.hasMore.set(page.pagination.hasMore);
          this.isLoading.set(false);
        },
        error: (error: unknown) => {
          this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить список операций.'));
          this.isLoading.set(false);
        },
      });
  }

  applyFilters(): void {
    this.loadOperations();
    this.syncFiltersToUrl();
  }

  resetFilters(): void {
    this.filterForm.reset({ walletId: '', operationTypeId: '', includeTypeDescendants: false, dateFrom: '', dateTo: '', search: '' });
    this.loadOperations();
    this.syncFiltersToUrl();
  }

  toggleFilters(): void {
    this.filtersExpanded.update((expanded) => !expanded);
  }

  /** The URL holds the applied filters, not a draft (05 «Фильтры и периоды»); replaces the entry, no reload. */
  private syncFiltersToUrl(): void {
    if (this.filterForm.invalid) {
      return;
    }
    const filters = this.filterForm.getRawValue();
    this.router.navigate([], {
      relativeTo: this.route,
      queryParams: {
        walletId: filters.walletId || null,
        operationTypeId: filters.operationTypeId || null,
        includeTypeDescendants: filters.operationTypeId && filters.includeTypeDescendants ? 'true' : null,
        dateFrom: filters.dateFrom || null,
        dateTo: filters.dateTo || null,
        search: filters.search.trim() || null,
      },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  /** The wallet of the applied filter — the default wallet of a new operation or stated balance. */
  private filteredWalletId(): string | null {
    return this.appliedFilters().walletId || null;
  }

  loadMore(): void {
    const cursor = this.nextCursor();
    if (!cursor || this.isLoading()) {
      return;
    }

    this.isLoading.set(true);
    // The next page continues the applied filters, not an unapplied draft of the filter form.
    const filters = this.appliedFilters();
    // Shares the list request slot: a filter load started meanwhile cancels this page, so it can't append to the new list.
    this.operationsRequest = this.operationsService
      .list({
        walletId: filters.walletId || undefined,
        operationTypeId: filters.operationTypeId || undefined,
        includeTypeDescendants: (filters.operationTypeId && filters.includeTypeDescendants) || undefined,
        dateFrom: filters.dateFrom || undefined,
        dateTo: filters.dateTo || undefined,
        search: filters.search || undefined,
        cursor,
      })
      .subscribe({
        next: (page) => {
          const result = appendPage(this.operations(), page);
          this.operations.set(result.items);
          this.nextCursor.set(result.nextCursor);
          this.hasMore.set(result.hasMore);
          this.isLoading.set(false);
        },
        error: (error: unknown) => {
          this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить следующую страницу.'));
          this.isLoading.set(false);
        },
      });
  }

  openCreateForm(kind: OperationFormKind | null = null, walletId: string | null = null, date: string | null = null, fromDraft = false): void {
    this.restoreDraft.set(fromDraft);
    this.presetKind.set(kind);
    this.presetDate.set(date);
    this.presetWalletId.set(walletId ?? this.filteredWalletId());
    this.editingOperation.set(null);
    this.submitError.set(null);
    this.isFormOpen.set(true);
  }

  openStatedBalanceForm(walletId: string | null = null, accountId: string | null = null): void {
    this.presetWalletId.set(walletId ?? this.filteredWalletId());
    this.presetAccountId.set(accountId);
    this.statedBalanceError.set(null);
    this.isStatedBalanceFormOpen.set(true);
  }

  /** Closing is refused while the PUT is in flight (like the delete confirmation): the result or an error needs a place to show. */
  cancelStatedBalanceForm(): void {
    if (this.isStatedBalanceSubmitting()) {
      return;
    }
    this.isStatedBalanceFormOpen.set(false);
    this.statedBalanceError.set(null);
  }

  /** Escape/backdrop of the "Указать баланс" dialog (native `cancel` event): prevented while the PUT is in flight. */
  onStatedBalanceDismissRequested(event: Event): void {
    if (this.isStatedBalanceSubmitting()) {
      event.preventDefault();
      return;
    }
    this.cancelStatedBalanceForm();
  }

  /**
   * ADR-0003 §6, p.8: a repeated input for the same date replaces the previous value — the toast
   * tells which of the two happened (201 = stated for the first time, 200 = replaced).
   */
  saveStatedBalance(value: StatedBalanceFormValue): void {
    if (this.isStatedBalanceSubmitting()) {
      return;
    }
    this.isStatedBalanceSubmitting.set(true);
    this.statedBalanceError.set(null);

    this.operationsService.setStatedBalance(value.walletId, value.accountId, value.date, value.amount).subscribe({
      next: (result) => {
        if (result?.correction) {
          this.motionEvents.publishDataChange({
            kind: 'adjustment',
            entityId: result.correction.id,
            amount: result.correction.amount,
            walletIds: [result.correction.walletId],
          });
        }
        this.isStatedBalanceSubmitting.set(false);
        this.cancelStatedBalanceForm();
        this.loadOperations();
        this.successMessage.set(this.statedBalanceToast(value.date, result));
      },
      error: (error: unknown) => {
        this.isStatedBalanceSubmitting.set(false);
        this.statedBalanceError.set(this.statedBalanceErrorMessage(error));
        if (error instanceof HttpErrorResponse && error.status === 404) {
          // The wallet is gone (deleted elsewhere): the dropdown on screen is stale.
          this.loadWallets();
        }
        this.reloadOnConflict(error);
      },
    });
  }

  /** Toast of a stated balance: 201 = "указан", 200 = "заменён"; a zero correction means the operations already match it. */
  private statedBalanceToast(date: string, result: StatedBalanceResult): string {
    const action = result.created ? 'указан' : 'заменён';
    if (isZeroAmount(result.correction.amount.amount)) {
      return `Баланс на ${date} ${action}: совпадает с операциями`;
    }
    return result.created ? `Баланс на ${date} указан` : `Баланс на ${date} заменён: прежнее значение обновлено`;
  }

  /** 404 always gets the fixed text (the server sends an empty body); 400/409 prefer the server detail. */
  private statedBalanceErrorMessage(error: unknown): string {
    if (error instanceof HttpErrorResponse && error.status === 404) {
      return 'Кошелек или счёт не найден — возможно, удалён. Обновите страницу.';
    }
    return extractErrorMessage(error, this.statedBalanceFallbackError(error));
  }

  private statedBalanceFallbackError(error: unknown): string {
    if (error instanceof HttpErrorResponse) {
      if (error.status === 400) {
        return 'Проверьте данные: дата должна быть от начала учёта счёта до сегодняшнего дня, баланс — числом.';
      }
      if (error.status === 409) {
        return 'Запись изменена параллельно — обновите список и повторите действие.';
      }
    }
    return 'Не удалось указать баланс.';
  }

  openEditForm(operation: Operation, fromDraft = false): void {
    if (!isEditableKind(operation.kind) || operation.isDeleted) {
      // A transfer is not edited (409, ADR-0014 §3) — it is managed from the "Transfers" screen;
      // a deleted operation must be restored first (ADR-0002 §3); a correction amount is
      // calculated by the system and replaced only by stating the balance again (ADR-0003 §6).
      return;
    }
    this.restoreDraft.set(fromDraft);
    this.editingOperation.set(operation);
    this.submitError.set(null);
    this.isFormOpen.set(true);
  }

  /**
   * Корректировка → «Итоговый баланс» in the operation form: the user enters the resulting balance instead of the
   * difference. The operation form closes and «Указать баланс» opens for the same wallet and account (ADR-0003 §6).
   */
  switchToStatedBalance(preset: { walletId: string | null; accountId: string | null }): void {
    if (this.isSubmitting()) {
      return;
    }
    this.cancelForm();
    this.openStatedBalanceForm(preset.walletId, preset.accountId);
  }

  cancelForm(): void {
    this.isFormOpen.set(false);
    this.editingOperation.set(null);
    this.submitError.set(null);
  }

  /**
   * "Изменить"/"Удалить" inside the row-actions dialog must open the *next* dialog
   * only after this one has actually finished closing (`onRowActionsDialogClosed`,
   * wired to `app-dialog`'s `(closed)`) — not synchronously here. Both dialogs are
   * independent `DialogComponent` instances, each reacting to its own `[open]`
   * input via its own `effect()`; opening one while the other is still mid-close
   * in the same tick makes their effects' relative flush order (unspecified)
   * decide whether focus lands in the new dialog or gets stolen back to the
   * "···" button by the closing one's focus-restore.
   */
  private nextRowAction: { type: 'edit' | 'delete' | 'restore'; operation: Operation } | null = null;

  openRowActions(operation: Operation): void {
    if (!isEditableKind(operation.kind)) {
      // A correction amount and a transfer have no "···" button (only the history link) and nothing to offer in the menu.
      return;
    }
    this.pendingRowActionsOperation.set(operation);
  }

  closeRowActions(): void {
    this.nextRowAction = null;
    this.pendingRowActionsOperation.set(null);
  }

  editFromRowActions(operation: Operation): void {
    this.nextRowAction = { type: 'edit', operation };
    this.pendingRowActionsOperation.set(null);
  }

  deleteFromRowActions(operation: Operation): void {
    this.nextRowAction = { type: 'delete', operation };
    this.pendingRowActionsOperation.set(null);
  }

  restoreFromRowActions(operation: Operation): void {
    this.nextRowAction = { type: 'restore', operation };
    this.pendingRowActionsOperation.set(null);
  }

  onRowActionsDialogClosed(): void {
    const next = this.nextRowAction;
    this.nextRowAction = null;
    if (next?.type === 'edit') {
      this.openEditForm(next.operation);
    } else if (next?.type === 'delete') {
      this.requestDeleteConfirm(next.operation);
    } else if (next?.type === 'restore') {
      this.restoreOperation(next.operation);
    }
  }

  saveOperation(request: CreateOperationRequest | UpdateOperationRequest): void {
    if (this.isSubmitting()) {
      return;
    }
    this.isSubmitting.set(true);
    this.submitError.set(null);

    const editing = this.editingOperation();
    const request$ = editing
      ? this.operationsService.update(editing.id, request as UpdateOperationRequest)
      : this.operationsService.create(request as CreateOperationRequest);

    request$.subscribe({
      next: (saved) => {
        // ADR-0015 §5: a confirmed write of the user — the only source of a data animation.
        if (!editing) {
          this.rememberCreated(request as CreateOperationRequest, saved);
        }
        if (saved) {
          // «Недавние» of the type selector: the type of a saved operation, not of a mere choice (issue #65 §5).
          this.recentTypes.recordUsed(saved.operationTypeId);
          this.motionEvents.publishDataChange({ kind: operationChangeKind(saved.kind), entityId: saved.id, amount: saved.amount, walletIds: [saved.walletId] });
        }
        this.isSubmitting.set(false);
        this.cancelForm();
        this.loadOperations();
        this.successMessage.set(editing ? 'Операция изменена' : 'Операция создана');
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.submitError.set(
          extractErrorMessage(error, editing ? 'Не удалось изменить операцию.' : 'Не удалось создать операцию.'),
        );
      },
    });
  }

  /**
   * The next new operation opens with this date for an hour (UC-11/UC-12: a history of past-day expenses); a created
   * expense also leaves its wallet, «Тип» and currency for the next expense (issue #136). Only a confirmed creation
   * gets here: a cancel, an error or an edit keeps what was remembered before.
   */
  private rememberCreated(request: CreateOperationRequest, saved: Operation | null | undefined): void {
    const operationDate = saved?.operationDate ?? request.operationDate;
    const operationTypeId = saved?.operationTypeId ?? request.operationTypeId;
    const kind =
      saved?.kind ?? this.creatableOperationTypeOptions().find((type) => type.id === operationTypeId)?.behaviorKindCode ?? null;
    const expense =
      kind === 'Expense' && operationTypeId
        ? {
            walletId: saved?.walletId ?? request.walletId,
            operationTypeId,
            currencyId: saved?.amount?.currencyId ?? request.currencyId,
          }
        : undefined;
    this.lastOperationDate.remember(operationDate, expense);
  }

  requestDeleteConfirm(operation: Operation): void {
    if (!isEditableKind(operation.kind) || operation.isDeleted) {
      return;
    }
    this.deleteError.set(null);
    this.restoreError.set(null);
    this.pendingDeleteOperation.set(operation);
  }

  cancelDeleteConfirm(): void {
    if (this.isDeleting()) {
      return;
    }
    this.pendingDeleteOperation.set(null);
    this.deleteError.set(null);
  }

  /** Escape/backdrop on the delete-confirm dialog (native `cancel` event): while a DELETE request is
   *  in flight the native close must be prevented, otherwise an error would have no visible place to render. */
  onDeleteDismissRequested(event: Event): void {
    if (this.isDeleting()) {
      event.preventDefault();
      return;
    }
    this.pendingDeleteOperation.set(null);
    this.deleteError.set(null);
  }

  confirmDeleteOperation(): void {
    const operation = this.pendingDeleteOperation();
    if (!operation || this.isDeleting()) {
      return;
    }
    this.isDeleting.set(true);
    this.deleteError.set(null);

    this.operationsService.delete(operation.id).subscribe({
      next: () => {
        this.isDeleting.set(false);
        this.pendingDeleteOperation.set(null);
        this.loadOperations();
        this.successMessage.set('Операция удалена');
      },
      error: (error: unknown) => {
        this.isDeleting.set(false);
        this.deleteError.set(extractErrorMessage(error, 'Не удалось удалить операцию.'));
        this.reloadOnConflict(error);
      },
    });
  }

  /** ADR-0002 §3: restore is reversible, so it runs without a confirmation dialog. */
  restoreOperation(operation: Operation): void {
    if (!isEditableKind(operation.kind) || !operation.isDeleted || this.isRestoring()) {
      return;
    }
    this.isRestoring.set(true);
    this.deleteError.set(null);
    this.restoreError.set(null);

    this.operationsService.restore(operation.id).subscribe({
      next: () => {
        this.isRestoring.set(false);
        this.loadOperations();
        this.successMessage.set('Операция восстановлена');
      },
      error: (error: unknown) => {
        this.isRestoring.set(false);
        this.restoreError.set(extractErrorMessage(error, 'Не удалось восстановить операцию.'));
        this.reloadOnConflict(error);
      },
    });
  }

  /** The record was changed from another tab (409: already deleted / not deleted / modified
   *  concurrently) — the list on screen is stale, so refresh it. */
  private reloadOnConflict(error: unknown): void {
    if (error instanceof HttpErrorResponse && error.status === 409) {
      this.loadOperations();
    }
  }

  onJournalAction(intent: OperationsJournalIntent): void {
    if (!('operationId' in intent)) {
      if (intent.type === 'retry') {
        this.loadOperations();
      } else {
        this.loadMore();
      }
      return;
    }
    const operation = this.operations().find((item) => item.id === intent.operationId);
    if (!operation) {
      return;
    }
    switch (intent.type) {
      case 'actions':
        this.openRowActions(operation);
        break;
      case 'edit':
        this.openEditForm(operation);
        break;
      case 'delete':
        this.requestDeleteConfirm(operation);
        break;
      case 'restore':
        this.restoreOperation(operation);
        break;
    }
  }

  /** Same precedence as before the slot: first-page loading, error, filtered empty, empty, list. */
  private journalState(): OperationsJournalState {
    const empty = this.operations().length === 0;
    if (this.isLoading() && empty) {
      return 'loading';
    }
    if (this.loadError()) {
      return 'error';
    }
    if (empty) {
      return this.hasActiveFilters() ? 'empty-filtered' : 'empty';
    }
    return 'list';
  }

  private journalRow(row: OperationRow, groupStart: boolean): OperationJournalRowViewModel {
    const operation = row.operation;
    const deleted = operation.isDeleted ? { title: this.deletedBadgeTitle(operation) } : null;
    const base = {
      key: row.key,
      operationId: operation.id,
      date: operation.operationDate,
      groupStart,
      note: this.adjustmentText(operation) || null,
      // Issue #130: an income/expense only; a blank value never makes an empty line.
      description: kindHasDescription(operation.kind) ? normalizeDescription(operation.description) : null,
      deleted,
    };
    if (operation.kind === 'StatedBalanceCorrection') {
      const negative = this.isNegativeAmount(operation);
      return {
        ...base,
        kind: 'correction',
        typeLabel: this.correctionTitle(operation),
        typeTone: negative ? 'danger' : 'success',
        walletText: this.walletName(operation.walletId),
        amountText: this.correctionAmountText(operation),
        amountDirection: negative ? 'expense' : 'income',
        amountCategory: null,
        partsText: null,
        system: { title: 'Рассчитано системой по указанному балансу' },
        actionsLabel: null,
        canEdit: false,
        canDelete: false,
        canRestore: false,
        transferLink: null,
        historyLink: {
          path: '/settings/audit',
          query: { entityType: 'Operation', entityId: operation.id },
          ariaLabel: this.correctionHistoryLabel(operation),
        },
      };
    }
    if (operation.kind === 'Transfer') {
      return {
        ...base,
        // Issue #120: the fee is a note of the transfer row (every theme renders `note`), never a row of its own.
        note: transferFeeText(operation, this.transferLookups),
        kind: 'transfer',
        typeLabel: 'Перевод',
        typeTone: 'neutral',
        walletText: this.transferRoute(operation),
        amountText: this.transferAmount(operation, row.side),
        amountDirection: row.side === 'target' ? 'income' : row.side === 'source' ? 'expense' : 'neutral',
        amountCategory: null,
        partsText: null,
        system: null,
        actionsLabel: null,
        canEdit: false,
        canDelete: false,
        canRestore: false,
        transferLink: { path: '/operations/transfers', query: { walletId: operation.walletId } },
        historyLink: { path: '/settings/audit', query: { entityType: 'Transfer', entityId: operation.id }, ariaLabel: null },
      };
    }
    const editable = isEditableKind(operation.kind);
    return {
      ...base,
      kind: 'operation',
      typeLabel: this.operationTypeName(operation.operationTypeId),
      typeTone: this.operationTone(operation.kind),
      walletText: this.walletName(operation.walletId),
      amountText: this.amountSign(operation.kind) + this.money(operation.amount),
      amountDirection: operation.kind === 'Income' ? 'income' : operation.kind === 'Expense' ? 'expense' : 'neutral',
      amountCategory: this.amountCategoryLabel(operation.kind) || null,
      partsText: this.partsText(operation) || null,
      system: null,
      actionsLabel: this.rowActionsLabel(operation),
      canEdit: editable && !operation.isDeleted,
      canDelete: editable && !operation.isDeleted,
      canRestore: editable && operation.isDeleted,
      transferLink: null,
      historyLink: null,
    };
  }

  /** Tooltip for the "Удалена" badge: the local deletion date. */
  deletedBadgeTitle(operation: Operation): string {
    return operation.deletedAt ? `Удалена ${new Date(operation.deletedAt).toLocaleDateString('ru-RU')}` : 'Удалена';
  }

  /** Accessible name of the row-actions button: date, type and amount identify the row for screen readers. */
  rowActionsLabel(operation: Operation): string {
    const amount = this.amountSign(operation.kind) + this.money(operation.amount);
    return `Действия с операцией: ${operation.operationDate}, ${this.operationTypeName(operation.operationTypeId)}, ${amount}`;
  }

  /** Accessible name of the history link of a correction row: the title and the date identify the row. */
  correctionHistoryLabel(operation: Operation): string {
    return `История изменений: ${this.correctionTitle(operation)}, ${operation.operationDate}`;
  }

  /** The correction amount is negative: the stated balance is lower than the operations give. */
  isNegativeAmount(operation: Operation): boolean {
    return operation.amount.amount.startsWith('-');
  }

  /** Title of a correction amount by its sign (the server sends no title): "Неизвестные траты" / "Неизвестные доходы". */
  correctionTitle(operation: Operation): string {
    return this.isNegativeAmount(operation) ? 'Неизвестные траты' : 'Неизвестные доходы';
  }

  /** Signed amount of a correction row with an explicit currency: "+50 USD" / "−50 USD" (ui-kit §5). */
  correctionAmountText(operation: Operation): string {
    const text = this.money(operation.amount);
    return this.isNegativeAmount(operation) ? `−${text.slice(1)}` : `+${text}`;
  }

  /** "Корректировка" column: the stated balance of a correction row, the delta mode of an adjustment, otherwise empty. */
  adjustmentText(operation: Operation): string {
    if (operation.kind === 'StatedBalanceCorrection' && operation.statedBalance) {
      return `Баланс на конец дня: ${this.money(operation.statedBalance)}`;
    }
    return operation.adjustmentMode === 'Delta' ? 'Изменение на сумму' : '';
  }

  walletName(walletId: string): string {
    return this.wallets().find((wallet) => wallet.id === walletId)?.name ?? walletId;
  }

  /** Currency code by id — for showing an amount with its currency explicitly (ui-kit §5). */
  currencyCode(currencyId: string): string | undefined {
    return this.currencies().find((currency) => currency.id === currencyId)?.code;
  }

  /** An amount with the code of its own currency (the operation currency, ADR-0012 §2 — not the wallet's). */
  money(value: Money): string {
    return formatMoney(value, value.currencyCode ?? this.currencyCode(value.currencyId));
  }

  /**
   * Postings of an expense taken from several accounts (ADR-0012 §2, ADR-0014 §1): "списано 100 EUR + 55.20 USD
   * (курс 1.104, вручную)". Empty when only the operation's own account was affected (no `Spill` postings).
   */
  partsText(operation: Operation): string {
    const postings = operation.postings.filter((posting) => posting.role === 'Main' || posting.role === 'Spill');
    if (!postings.some((posting) => posting.role === 'Spill')) {
      return '';
    }
    const items = postings.map((posting) => {
      const code = this.currencyCode(posting.amount.currencyId) ?? '';
      const amount = `${formatAmount(posting.amount.amount.replace(/^-/, ''), code)} ${code}`.trim();
      return posting.role === 'Main' || !posting.rate
        ? amount
        : `${amount} (курс ${formatRate(posting.rate)}${posting.isManualRate ? ', вручную' : ''})`;
    });
    return `Списано: ${items.join(' + ')}`;
  }

  /** «Кошелёк A (EUR) → Кошелёк B (USD)» of a transfer row. */
  transferRoute(operation: Operation): string {
    return transferRouteText(operation, this.transferLookups);
  }

  /** The amount of a transfer row: both amounts in one row, or the signed amount of one side. */
  transferAmount(operation: Operation, side: TransferSide | null): string {
    return transferAmountText(operation, side ?? 'both', this.transferLookups);
  }

  private readonly transferLookups = {
    walletName: (walletId: string) => this.walletName(walletId),
    currencyCode: (currencyId: string) => this.currencyCode(currencyId),
    money: (value: Money) => this.money(value),
  };

  /** Type name; "—" when there is no type (a transfer and a correction amount have none). */
  operationTypeName(operationTypeId: string | null): string {
    if (operationTypeId === null) {
      return '—';
    }
    return this.typesStore.path(operationTypeId);
  }

  /** Badge tone by the transaction kind: color is not the only cue — the operation type's text label also serves as one. */
  operationTone(kind: OperationKind): BadgeTone {
    if (kind === 'Income') {
      return 'success';
    }
    if (kind === 'Expense') {
      return 'danger';
    }
    return 'neutral';
  }

  /** Amount sign: "+" for income, "−" for expense (ui-kit §5) — not shown for other types (e.g. adjustment). */
  amountSign(kind: OperationKind): '+' | '−' | '' {
    if (kind === 'Income') {
      return '+';
    }
    if (kind === 'Expense') {
      return '−';
    }
    return '';
  }

  /**
   * Text label for the amount's direction (ui-kit §2 "Color does not replace text"
   * and §5: "income: '+' sign and label; expense: '−' sign and label"). The specific
   * operation type name (badge) stays separate — this label just duplicates the
   * direction as a word next to the sign, without replacing the type-specific name.
   */
  amountCategoryLabel(kind: OperationKind): string {
    if (kind === 'Income') {
      return 'доход';
    }
    if (kind === 'Expense') {
      return 'расход';
    }
    return '';
  }
}

/** Only an income, expense and delta adjustment are edited, deleted and restored from this list (row «···»). */
function isEditableKind(kind: OperationKind): boolean {
  return kind === 'Income' || kind === 'Expense' || kind === 'DeltaAdjustment';
}

/** screen-spec.md "Операции": обратный диапазон дат показывает ошибку. */
const reverseDateRangeValidator: ValidatorFn = (group: AbstractControl): ValidationErrors | null => {
  const dateFrom = group.get('dateFrom')?.value;
  const dateTo = group.get('dateTo')?.value;
  return dateFrom && dateTo && dateFrom > dateTo ? { reverseDateRange: true } : null;
};
