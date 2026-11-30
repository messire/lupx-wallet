import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { EMPTY, Observable, expand, forkJoin, reduce, take } from 'rxjs';
import { Fund } from '../../../../data-access/funds/funds-api.models';
import { FundsApiService } from '../../../../data-access/funds/funds-api.service';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { Creditor, Debt, DebtSummary, PaymentCreateRequest } from '../../../../data-access/debts/debts-api.models';
import { AppliedRate, DebtsSummaryReport } from '../../../../data-access/reporting/reporting-api.models';
import { ReportingApiService } from '../../../../data-access/reporting/reporting-api.service';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { DebtsApiService } from '../../../../data-access/debts/debts-api.service';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { Money, formatMoney } from '@shared/money/money';
import { appendPage } from '@shared/pagination/cursor-page';
import { fieldError } from '@shared/forms/field-error';
import {
  OBLIGATION_STATUS_LABELS,
  OBLIGATION_STATUS_TONES,
  ObligationFormValue,
  PaymentWalletOption,
  paymentStateLabel,
} from '../../debts.models';
import { meterWidth, percentOf } from '@shared/money/percent';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { CreditorCreateDialogComponent } from '../../components/creditor-create-dialog/creditor-create-dialog.component';
import { ObligationFormComponent } from '../../components/obligation-form/obligation-form.component';
import { PaymentFormComponent } from '../../components/payment-form/payment-form.component';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { TabDefinition, TabsComponent } from '@shared/ui/tabs/tabs.component';
import { ToastComponent } from '@shared/ui/toast/toast.component';

type DebtsTab = 'debts' | 'creditors';
type RowAction = 'repay' | 'details' | 'edit' | 'cancel' | 'delete';

/**
 * Debts (#6, ADR-0010 §3, #13): the debt list with remaining amount and status, the summary by currency and creditor,
 * create/edit/cancel/delete, repayment by a regular expense from a wallet in the debt currency (В4) and the repayment
 * history. The second tab manages the creditor dictionary shared with loans (rename, deactivate, delete if unused).
 */
@Component({
  selector: 'app-debts',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    RouterLink,
    CreditorCreateDialogComponent,
    ObligationFormComponent,
    PaymentFormComponent,
    BadgeComponent,
    ButtonComponent,
    DialogComponent,
    EmptyStateComponent,
    ErrorStateComponent,
    FieldComponent,
    FieldControlDirective,
    IconComponent,
    LoadingStateComponent,
    SelectComponent,
    SelectOptionDirective,
    SkeletonComponent,
    TabsComponent,
    ToastComponent,
  ],
  templateUrl: './debts-page.component.html',
  styleUrl: './debts-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DebtsComponent implements OnInit {
  private readonly debtsService = inject(DebtsApiService);
  private readonly walletsService = inject(WalletsApiService);
  private readonly referenceDataService = inject(ReferenceDataApiService);
  private readonly formBuilder = inject(FormBuilder);

  protected readonly statusLabels = OBLIGATION_STATUS_LABELS;
  protected readonly statusTones = OBLIGATION_STATUS_TONES;
  protected readonly paymentStateLabel = paymentStateLabel;
  protected readonly percentOf = percentOf;
  protected readonly meterWidth = meterWidth;
  private readonly fundsService = inject(FundsApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  /** Active funds (every page) — to show the fund linked to a debt in its detail. */
  readonly funds = signal<Fund[]>([]);
  readonly fundsError = signal<string | null>(null);

  readonly tabs: TabDefinition[] = [
    { id: 'debts', label: 'Долги' },
    { id: 'creditors', label: 'Кредиторы' },
  ];
  readonly activeTab = signal<DebtsTab>('debts');

  private readonly obligationFormRef = viewChild(ObligationFormComponent);

  readonly creditors = signal<Creditor[]>([]);
  readonly currencies = signal<Currency[]>([]);
  readonly wallets = signal<Wallet[]>([]);
  readonly expenseTypes = signal<OperationType[]>([]);
  readonly lookupsError = signal<string | null>(null);

  readonly debts = signal<Debt[]>([]);
  readonly summary = signal<DebtSummary | null>(null);
  /** Totals converted to the primary wallet currency (GET /reporting/debts-summary); null — not available. */
  readonly primarySummary = signal<DebtsSummaryReport | null>(null);
  readonly primarySummaryError = signal<string | null>(null);
  protected readonly formatDate = formatDateText;
  private readonly reportingService = inject(ReportingApiService);
  readonly nextCursor = signal<string | null>(null);
  readonly hasMore = signal(false);
  readonly isLoading = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly hasActiveFilter = signal(false);

  readonly filterForm = this.formBuilder.nonNullable.group({ creditorId: [''] });

  readonly successMessage = signal<string | null>(null);
  readonly actionError = signal<string | null>(null);

  /** Create (`null` debt) or edit form. */
  readonly formState = signal<{ debt: Debt | null } | null>(null);
  readonly isSubmitting = signal(false);
  readonly submitError = signal<string | null>(null);
  readonly creditorDialogOpen = signal(false);

  readonly rowActionsDebt = signal<Debt | null>(null);
  private nextRowAction: { action: RowAction; debt: Debt } | null = null;

  readonly paymentDebt = signal<Debt | null>(null);
  readonly detailsDebt = signal<Debt | null>(null);
  readonly confirmState = signal<{ action: 'cancel' | 'delete'; debt: Debt } | null>(null);
  readonly isConfirming = signal(false);
  readonly confirmError = signal<string | null>(null);

  // Creditors tab
  readonly creditorForm = this.formBuilder.nonNullable.group({
    name: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(200)]],
  });
  readonly isAddingCreditor = signal(false);
  readonly renameCreditor = signal<Creditor | null>(null);
  readonly renameForm = this.formBuilder.nonNullable.group({
    name: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(200)]],
  });
  readonly isRenaming = signal(false);
  readonly renameError = signal<string | null>(null);
  readonly deleteCreditorTarget = signal<Creditor | null>(null);
  readonly isDeletingCreditor = signal(false);
  readonly deleteCreditorError = signal<string | null>(null);

  readonly formInitial = computed<ObligationFormValue | null>(() => {
    const debt = this.formState()?.debt;
    return debt
      ? {
          creditorId: debt.creditorId,
          name: debt.name,
          currencyId: debt.currencyId,
          amount: debt.originalAmount.amount,
          startDate: debt.startDate,
        }
      : null;
  });

  readonly paymentWallets = computed<PaymentWalletOption[]>(() => {
    const debt = this.paymentDebt();
    return debt ? this.walletsInCurrency(debt.currencyId) : [];
  });

  ngOnInit(): void {
    // Cross-links: `?creditorId=` filters the list, `?debtId=` opens the debt detail (e.g. from a linked fund).
    const query = this.route.snapshot.queryParamMap;
    const creditorId = query.get('creditorId');
    if (creditorId) {
      this.filterForm.setValue({ creditorId });
    }
    this.loadLookups();
    this.loadDebts();
    this.loadFunds();
    const debtId = query.get('debtId');
    if (debtId) {
      this.openDetailsById(debtId);
    }
  }

  /** Opens the detail of a debt that may be outside the loaded page (GET /debts/{id}). */
  openDetailsById(id: string): void {
    this.debtsService.getDebt(id).subscribe({
      next: (debt) => this.detailsDebt.set(debt),
      error: (error: unknown) => this.actionError.set(extractErrorMessage(error, 'Долг не найден — возможно, он удалён.')),
    });
  }

  closeDetails(): void {
    this.detailsDebt.set(null);
    if (this.route.snapshot.queryParamMap.has('debtId')) {
      void this.router.navigate([], { relativeTo: this.route, queryParams: { debtId: null }, queryParamsHandling: 'merge', replaceUrl: true });
    }
  }

  /** CTA of the debt detail: the detail closes and the chosen flow opens (same as the row actions). */
  chooseDetailAction(action: Exclude<RowAction, 'details'>, debt: Debt): void {
    this.closeDetails();
    this.nextRowAction = { action, debt };
    this.onRowActionsClosed();
  }

  /** Quick jump from the creditor dictionary to the debt list filtered by this creditor. */
  showCreditorDebts(creditor: Creditor): void {
    this.filterForm.setValue({ creditorId: creditor.id });
    this.activeTab.set('debts');
    this.loadDebts();
  }

  loadFunds(): void {
    this.fundsError.set(null);
    const page$ = (cursor?: string) => this.fundsService.list({ limit: 100, cursor });
    page$()
      .pipe(
        expand((page) => (page.pagination.hasMore && page.pagination.nextCursor ? page$(page.pagination.nextCursor) : EMPTY)),
        take(50),
        reduce((all, page) => [...all, ...page.data], [] as Fund[]),
      )
      .subscribe({
        next: (funds) => this.funds.set(funds),
        error: (error: unknown) => this.fundsError.set(extractErrorMessage(error, 'Не удалось проверить связанные фонды.')),
      });
  }

  linkedFunds(debt: Debt): Fund[] {
    return this.funds().filter((fund) => fund.linkedDebtId === debt.id);
  }

  selectTab(id: string): void {
    this.activeTab.set(id as DebtsTab);
  }

  loadLookups(): void {
    this.lookupsError.set(null);
    forkJoin({
      creditors: this.debtsService.listCreditors({ includeInactive: true, limit: 100 }),
      currencies: this.referenceDataService.listCurrencies({ limit: 100 }),
      wallets: this.walletsService.list({ includeArchived: true, limit: 100 }),
      types: this.referenceDataService.listOperationTypes({ limit: 100 }),
      kinds: this.referenceDataService.listOperationBehaviorKinds(),
    }).subscribe({
      next: ({ creditors, currencies, wallets, types, kinds }) => {
        const expenseKindIds = new Set(kinds.filter((kind) => kind.code === 'Expense').map((kind) => kind.id));
        this.creditors.set(creditors.data);
        this.currencies.set(currencies.data);
        this.wallets.set(wallets.data);
        this.expenseTypes.set(types.data.filter((type) => type.isActive && expenseKindIds.has(type.behaviorKindId)));
      },
      error: (error: unknown) => this.lookupsError.set(extractErrorMessage(error, 'Не удалось загрузить кредиторов, кошельки и справочники.')),
    });
  }

  loadDebts(): void {
    // Repayments, cancellations and new debts change the converted total as well.
    this.loadPrimarySummary();
    this.isLoading.set(true);
    this.loadError.set(null);
    const creditorId = this.filterForm.getRawValue().creditorId;
    this.hasActiveFilter.set(!!creditorId);
    forkJoin({
      page: this.debtsService.listDebts({ creditorId: creditorId || undefined }),
      summary: this.debtsService.getDebtSummary(),
    }).subscribe({
      next: ({ page, summary }) => {
        this.debts.set(page.data);
        this.nextCursor.set(page.pagination.nextCursor);
        this.hasMore.set(page.pagination.hasMore);
        this.summary.set(summary);
        this.isLoading.set(false);
      },
      error: (error: unknown) => {
        this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить долги.'));
        this.isLoading.set(false);
      },
    });
  }

  /**
   * The converted total is loaded separately: without a primary wallet (404) the page still shows the per-currency
   * summary, and a failure of the report must not hide the debt list.
   */
  loadPrimarySummary(): void {
    this.primarySummaryError.set(null);
    this.reportingService.getDebtsSummary().subscribe({
      next: (report) => this.primarySummary.set(report),
      error: (error: unknown) => {
        this.primarySummary.set(null);
        if (error instanceof HttpErrorResponse && error.status === 404) {
          return;
        }
        this.primarySummaryError.set(extractErrorMessage(error, 'Не удалось посчитать общий долг в основной валюте.'));
      },
    });
  }

  rateText(rate: AppliedRate): string {
    return `1 ${this.currencyCode(rate.fromCurrencyId)} = ${rate.rate} ${this.currencyCode(rate.toCurrencyId)} · курс от ${formatDateText(rate.rateDate)}, ${rate.source}`;
  }

  loadMore(): void {
    const cursor = this.nextCursor();
    if (!cursor || this.isLoading()) {
      return;
    }
    this.isLoading.set(true);
    const creditorId = this.filterForm.getRawValue().creditorId;
    this.debtsService.listDebts({ creditorId: creditorId || undefined, cursor }).subscribe({
      next: (page) => {
        const result = appendPage(this.debts(), page);
        this.debts.set(result.items);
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

  resetFilter(): void {
    this.filterForm.reset({ creditorId: '' });
    this.loadDebts();
  }

  // ---- create / edit ----

  openCreateForm(): void {
    this.submitError.set(null);
    this.formState.set({ debt: null });
  }

  closeForm(): void {
    if (this.isSubmitting()) {
      return;
    }
    this.formState.set(null);
    this.submitError.set(null);
  }

  onFormDismissRequested(event: Event): void {
    if (this.isSubmitting()) {
      event.preventDefault();
    }
  }

  saveDebt(value: ObligationFormValue): void {
    const state = this.formState();
    if (!state || this.isSubmitting()) {
      return;
    }
    this.isSubmitting.set(true);
    this.submitError.set(null);
    const request$ = state.debt
      ? this.debtsService.updateDebt(state.debt.id, {
          creditorId: value.creditorId,
          name: value.name,
          originalAmount: value.amount,
          startDate: value.startDate,
        })
      : this.debtsService.createDebt({
          creditorId: value.creditorId,
          name: value.name,
          currencyId: value.currencyId,
          originalAmount: value.amount,
          startDate: value.startDate,
        });
    request$.subscribe({
      next: () => {
        this.isSubmitting.set(false);
        this.formState.set(null);
        this.successMessage.set(state.debt ? 'Долг сохранён' : 'Долг добавлен');
        this.loadDebts();
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.submitError.set(extractErrorMessage(error, 'Не удалось сохранить долг.'));
      },
    });
  }

  onCreditorCreated(creditor: Creditor): void {
    this.creditors.update((list) => [...list, creditor].sort((a, b) => a.name.localeCompare(b.name, 'ru')));
    this.creditorDialogOpen.set(false);
    this.obligationFormRef()?.selectCreditor(creditor.id);
  }

  // ---- row actions ----

  openRowActions(debt: Debt): void {
    this.rowActionsDebt.set(debt);
  }

  closeRowActions(): void {
    this.nextRowAction = null;
    this.rowActionsDebt.set(null);
  }

  chooseRowAction(action: RowAction, debt: Debt): void {
    this.nextRowAction = { action, debt };
    this.rowActionsDebt.set(null);
  }

  /** Opens the chosen dialog only after the row-actions dialog has finished closing (Transfers/Operations pattern). */
  onRowActionsClosed(): void {
    const next = this.nextRowAction;
    this.nextRowAction = null;
    if (!next) {
      return;
    }
    this.actionError.set(null);
    switch (next.action) {
      case 'repay':
        this.submitError.set(null);
        this.paymentDebt.set(next.debt);
        break;
      case 'details':
        this.detailsDebt.set(next.debt);
        break;
      case 'edit':
        this.submitError.set(null);
        this.formState.set({ debt: next.debt });
        break;
      case 'cancel':
      case 'delete':
        this.confirmError.set(null);
        this.confirmState.set({ action: next.action, debt: next.debt });
        break;
    }
  }

  canDelete(debt: Debt): boolean {
    return debt.repayments.length === 0;
  }

  // ---- repayment ----

  closePayment(): void {
    if (!this.isSubmitting()) {
      this.paymentDebt.set(null);
      this.submitError.set(null);
    }
  }

  savePayment(request: PaymentCreateRequest): void {
    const debt = this.paymentDebt();
    if (!debt || this.isSubmitting()) {
      return;
    }
    this.isSubmitting.set(true);
    this.submitError.set(null);
    this.debtsService.recordRepayment(debt.id, request).subscribe({
      next: (updated) => {
        this.isSubmitting.set(false);
        this.paymentDebt.set(null);
        this.successMessage.set(updated.status === 'Repaid' ? 'Долг погашен полностью' : 'Погашение учтено');
        this.loadDebts();
        // A repayment may release the reserve of a linked fund (ADR-0010 §4) — the server decides, the page reloads.
        this.loadFunds();
        this.reloadWallets();
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.submitError.set(extractErrorMessage(error, 'Не удалось зафиксировать погашение.'));
      },
    });
  }

  // ---- cancel / delete ----

  closeConfirm(): void {
    if (!this.isConfirming()) {
      this.confirmState.set(null);
      this.confirmError.set(null);
    }
  }

  onConfirmDismissRequested(event: Event): void {
    if (this.isConfirming()) {
      event.preventDefault();
    }
  }

  confirm(): void {
    const state = this.confirmState();
    if (!state || this.isConfirming()) {
      return;
    }
    this.isConfirming.set(true);
    this.confirmError.set(null);
    const request$: Observable<unknown> =
      state.action === 'cancel' ? this.debtsService.cancelDebt(state.debt.id) : this.debtsService.deleteDebt(state.debt.id);
    request$.subscribe({
      next: () => {
        this.isConfirming.set(false);
        this.confirmState.set(null);
        this.successMessage.set(state.action === 'cancel' ? 'Долг отменён' : 'Долг удалён');
        this.loadDebts();
      },
      error: (error: unknown) => {
        this.isConfirming.set(false);
        this.confirmError.set(
          extractErrorMessage(error, state.action === 'cancel' ? 'Не удалось отменить долг.' : 'Не удалось удалить долг: возможно, по нему уже есть погашения.'),
        );
        if (error instanceof HttpErrorResponse && error.status === 409) {
          this.loadDebts();
        }
      },
    });
  }

  // ---- creditors tab ----

  creditorNameError(): string | null {
    return fieldError(this.creditorForm.controls.name, 'Укажите название');
  }

  addCreditor(): void {
    if (this.isAddingCreditor()) {
      return;
    }
    if (this.creditorForm.invalid) {
      this.creditorForm.markAllAsTouched();
      return;
    }
    this.isAddingCreditor.set(true);
    this.actionError.set(null);
    this.debtsService.createCreditor(this.creditorForm.getRawValue().name.trim()).subscribe({
      next: (creditor) => {
        this.isAddingCreditor.set(false);
        this.creditorForm.reset({ name: '' });
        this.creditors.update((list) => [...list, creditor].sort((a, b) => a.name.localeCompare(b.name, 'ru')));
        this.successMessage.set('Кредитор добавлен');
      },
      error: (error: unknown) => {
        this.isAddingCreditor.set(false);
        this.actionError.set(extractErrorMessage(error, 'Не удалось добавить кредитора.'));
      },
    });
  }

  openRename(creditor: Creditor): void {
    this.renameError.set(null);
    this.renameForm.reset({ name: creditor.name });
    this.renameCreditor.set(creditor);
  }

  closeRename(): void {
    if (!this.isRenaming()) {
      this.renameCreditor.set(null);
    }
  }

  submitRename(): void {
    const creditor = this.renameCreditor();
    if (!creditor || this.isRenaming()) {
      return;
    }
    if (this.renameForm.invalid) {
      this.renameForm.markAllAsTouched();
      return;
    }
    this.isRenaming.set(true);
    this.debtsService.renameCreditor(creditor.id, this.renameForm.getRawValue().name.trim()).subscribe({
      next: (updated) => {
        this.isRenaming.set(false);
        this.renameCreditor.set(null);
        this.creditors.update((list) => list.map((item) => (item.id === updated.id ? updated : item)));
        this.successMessage.set('Кредитор переименован');
        this.loadDebts();
      },
      error: (error: unknown) => {
        this.isRenaming.set(false);
        this.renameError.set(extractErrorMessage(error, 'Не удалось переименовать кредитора.'));
      },
    });
  }

  renameNameError(): string | null {
    return fieldError(this.renameForm.controls.name, 'Укажите название');
  }

  deactivateCreditor(creditor: Creditor): void {
    this.actionError.set(null);
    this.debtsService.deactivateCreditor(creditor.id).subscribe({
      next: (updated) => {
        this.creditors.update((list) => list.map((item) => (item.id === updated.id ? updated : item)));
        this.successMessage.set('Кредитор деактивирован');
      },
      error: (error: unknown) => this.actionError.set(extractErrorMessage(error, 'Не удалось деактивировать кредитора.')),
    });
  }

  requestDeleteCreditor(creditor: Creditor): void {
    this.deleteCreditorError.set(null);
    this.deleteCreditorTarget.set(creditor);
  }

  closeDeleteCreditor(): void {
    if (!this.isDeletingCreditor()) {
      this.deleteCreditorTarget.set(null);
    }
  }

  confirmDeleteCreditor(): void {
    const creditor = this.deleteCreditorTarget();
    if (!creditor || this.isDeletingCreditor()) {
      return;
    }
    this.isDeletingCreditor.set(true);
    this.debtsService.deleteCreditor(creditor.id).subscribe({
      next: () => {
        this.isDeletingCreditor.set(false);
        this.deleteCreditorTarget.set(null);
        this.creditors.update((list) => list.filter((item) => item.id !== creditor.id));
        this.successMessage.set('Кредитор удалён');
      },
      error: (error: unknown) => {
        this.isDeletingCreditor.set(false);
        this.deleteCreditorError.set(
          extractErrorMessage(error, 'Не удалось удалить кредитора: он используется в долге или кредите. Его можно деактивировать.'),
        );
      },
    });
  }

  // ---- display helpers ----

  creditorName(id: string): string {
    return this.creditors().find((creditor) => creditor.id === id)?.name ?? '—';
  }

  currencyCode(id: string): string {
    return this.currencies().find((currency) => currency.id === id)?.code ?? '';
  }

  walletName(id: string): string {
    return this.wallets().find((wallet) => wallet.id === id)?.name ?? 'Кошелёк недоступен';
  }

  money(value: Money): string {
    return formatMoney(value, value.currencyCode ?? this.currencyCode(value.currencyId));
  }

  private walletsInCurrency(currencyId: string): PaymentWalletOption[] {
    return this.wallets()
      .filter((wallet) => !wallet.isArchived && wallet.currencyId === currencyId)
      .map((wallet) => ({ id: wallet.id, name: wallet.name, currencyId: wallet.currencyId, accountingStartDate: wallet.accountingStartDate }));
  }

  private reloadWallets(): void {
    this.walletsService.list({ includeArchived: true, limit: 100 }).subscribe({ next: (page) => this.wallets.set(page.data), error: () => undefined });
  }
}
