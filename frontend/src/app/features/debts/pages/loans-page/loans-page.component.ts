import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable, forkJoin } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { Creditor, Loan, LoanScheduleItem, PaymentCreateRequest } from '../../../../data-access/debts/debts-api.models';
import { DebtsApiService } from '../../../../data-access/debts/debts-api.service';
import { DebtsSummaryReport } from '../../../../data-access/reporting/reporting-api.models';
import { ReportingApiService } from '../../../../data-access/reporting/reporting-api.service';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { Money, addAmounts, compareAmounts, formatMoney, isZeroAmount } from '@shared/money/money';
import { appendPage } from '@shared/pagination/cursor-page';
import {
  OBLIGATION_STATUS_LABELS,
  OBLIGATION_STATUS_TONES,
  ObligationFormValue,
  PaymentWalletOption,
  SCHEDULE_STATUS_LABELS,
  SCHEDULE_STATUS_TONES,
  scheduleItemStatusLabel,
  paymentStateLabel,
} from '../../debts.models';
import { meterWidth, percentOf } from '@shared/money/percent';
import { CreditorCreateDialogComponent } from '../../components/creditor-create-dialog/creditor-create-dialog.component';
import { LoanPaymentAmountDialogComponent } from '../../components/loan-payment-amount-dialog/loan-payment-amount-dialog.component';
import { LoanScheduleEditorComponent } from '../../components/loan-schedule-editor/loan-schedule-editor.component';
import { ObligationFormComponent } from '../../components/obligation-form/obligation-form.component';
import { PAYMENT_FORM_DRAFT_KEY, PaymentFormComponent } from '../../components/payment-form/payment-form.component';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { ToastComponent } from '@shared/ui/toast/toast.component';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { LoansListComponent } from '../../components/loans-list/loans-list.component';
import { LoanRowViewModel, LoansListIntent, LoansListViewModel } from '../../view-models/loans-list.view-model';
import { FORM_DRAFT_QUERY_PARAM, OperationTypesEditorReturn } from '@shared/operation-types/operation-types-editor-return';
import { RecentOperationTypes } from '../../../../data-access/reference-data/recent-operation-types';

type RowAction = 'pay' | 'details' | 'edit' | 'schedule' | 'cancel' | 'delete';

/**
 * Loans (#8, #13, #121, ADR-0026): the list with remaining amount, next payment and status; create in one step from the
 * monthly payment and the term (the total is the schedule sum); edit of the details; «Изменить сумму платежа» of a
 * schedule row (also opened from the planning calendar by `?loanId=&action=change-amount&position=N`); the explicit
 * schedule structure editor; a payment by a regular expense from a wallet in the loan currency (В4). Interest is not
 * modelled (В5). A legacy loan (ADR-0026 §7) is shown as is until it is reconciled explicitly.
 */
@Component({
  selector: 'app-loans',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    RouterLink,
    CreditorCreateDialogComponent,
    LoanPaymentAmountDialogComponent,
    LoanScheduleEditorComponent,
    ObligationFormComponent,
    PaymentFormComponent,
    BadgeComponent,
    ButtonComponent,
    DialogComponent,
    ErrorStateComponent,
    FieldComponent,
    IconComponent,
    SelectComponent,
    SelectOptionDirective,
    ToastComponent,
    ThemeSlotComponent,
  ],
  templateUrl: './loans-page.component.html',
  styleUrl: './loans-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LoansComponent implements OnInit {
  private readonly debtsService = inject(DebtsApiService);
  private readonly walletsService = inject(WalletsApiService);
  private readonly referenceDataService = inject(ReferenceDataApiService);
  private readonly operationTypesStore = inject(OperationTypesStore);
  private readonly formBuilder = inject(FormBuilder);

  protected readonly statusLabels = OBLIGATION_STATUS_LABELS;
  protected readonly statusTones = OBLIGATION_STATUS_TONES;
  protected readonly scheduleLabels = SCHEDULE_STATUS_LABELS;
  protected readonly scheduleTones = SCHEDULE_STATUS_TONES;
  protected readonly scheduleItemStatusLabel = scheduleItemStatusLabel;
  protected readonly isZeroAmount = isZeroAmount;
  protected readonly paymentStateLabel = paymentStateLabel;
  protected readonly percentOf = percentOf;
  protected readonly meterWidth = meterWidth;
  protected readonly formatDate = formatDateText;
  private readonly reportingService = inject(ReportingApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly recentTypes = inject(RecentOperationTypes);
  private readonly editorReturn = inject(OperationTypesEditorReturn);

  /** Loans total in the primary wallet currency (GET /reporting/debts-summary); null without a primary wallet. */
  readonly primarySummary = signal<DebtsSummaryReport | null>(null);
  readonly primarySummaryError = signal<string | null>(null);
  readonly actionError = signal<string | null>(null);

  private readonly obligationFormRef = viewChild(ObligationFormComponent);
  private readonly amountDialogRef = viewChild(LoanPaymentAmountDialogComponent);
  private readonly scheduleEditorRef = viewChild(LoanScheduleEditorComponent);

  readonly creditors = signal<Creditor[]>([]);
  readonly currencies = signal<Currency[]>([]);
  readonly wallets = signal<Wallet[]>([]);
  readonly expenseTypes = signal<OperationType[]>([]);
  readonly lookupsError = signal<string | null>(null);

  readonly loans = signal<Loan[]>([]);
  /** Default renderer of slot `loans.list` (ADR-0015 §4). */
  readonly loansListRenderer = LoansListComponent;
  readonly nextCursor = signal<string | null>(null);
  readonly hasMore = signal(false);
  readonly isLoading = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly hasActiveFilter = signal(false);
  readonly filterForm = this.formBuilder.nonNullable.group({ creditorId: [''] });

  /** View model of slot `loans.list`: the list state and the loaded loans as display data. */
  readonly loansListVm = computed<LoansListViewModel>(() => {
    const loans = this.loans();
    const status =
      this.isLoading() && loans.length === 0
        ? 'loading'
        : this.loadError()
          ? 'error'
          : loans.length === 0
            ? this.hasActiveFilter()
              ? 'empty-filtered'
              : 'empty'
            : 'success';
    return {
      status,
      error: this.loadError(),
      loans: loans.map((loan) => this.loanRow(loan)),
      hasMore: this.hasMore(),
      loading: this.isLoading(),
    };
  });

  readonly successMessage = signal<string | null>(null);

  readonly formState = signal<{ loan: Loan | null } | null>(null);
  readonly isSubmitting = signal(false);
  readonly submitError = signal<string | null>(null);
  readonly creditorDialogOpen = signal(false);

  readonly rowActionsLoan = signal<Loan | null>(null);
  private nextRowAction: { action: RowAction; loan: Loan } | null = null;
  /** The next dialog to open once the current form dialog has actually closed (never two dialogs switching at once). */
  private afterClose: (() => void) | null = null;

  readonly paymentLoan = signal<Loan | null>(null);
  /** The payment form reopened from the reference editor restores its draft (issue #65 §6). */
  readonly restorePaymentDraft = signal(false);
  readonly detailsLoan = signal<Loan | null>(null);
  readonly scheduleLoan = signal<Loan | null>(null);
  /** «Изменить сумму платежа»: the loan and the item's position (ADR-0026 §4 — never a date or an index). */
  readonly amountChange = signal<{ loan: Loan; position: number } | null>(null);
  readonly confirmState = signal<{ action: 'cancel' | 'delete'; loan: Loan } | null>(null);
  readonly isConfirming = signal(false);
  readonly confirmError = signal<string | null>(null);

  readonly formInitial = computed<ObligationFormValue | null>(() => {
    const loan = this.formState()?.loan;
    return loan
      ? {
          creditorId: loan.creditorId,
          name: loan.name,
          currencyId: loan.currencyId,
          startDate: loan.startDate,
          defaultWalletId: loan.defaultWalletId ?? '',
          expenseOperationTypeId: loan.expenseOperationTypeId ?? '',
          terms: null,
        }
      : null;
  });

  readonly paymentWallets = computed<PaymentWalletOption[]>(() => {
    const loan = this.paymentLoan();
    if (!loan) {
      return [];
    }
    // Any not archived wallet (К9): the expense is in the loan currency on the wallet's account of it.
    return this.wallets()
      .filter((wallet) => !wallet.isArchived)
      .map((wallet) => ({
        id: wallet.id,
        name: wallet.name,
        currencyId: wallet.displayCurrencyId,
        accountingStartDate: wallet.accountingStartDate,
        accounts: wallet.accounts.map((account) => ({
          id: account.id,
          currencyId: account.currencyId,
          accountingStartDate: account.accountingStartDate,
          isArchived: account.isArchived,
        })),
      }));
  });

  /** The next payment's outstanding amount, capped by the remaining amount — the prefilled payment amount. */
  readonly paymentDefaultAmount = computed<string | null>(() => {
    const loan = this.paymentLoan();
    const next = loan?.nextPayment?.outstandingAmount.amount;
    if (!loan || !next) {
      return null;
    }
    return compareAmounts(next, loan.remainingAmount.amount) > 0 ? loan.remainingAmount.amount : next;
  });

  ngOnInit(): void {
    // Cross-links: `?creditorId=` filters the list; `?loanId=` opens the loan detail, with `&action=pay` its payment
    // form (calendar «Внести платёж» — a loan payment opens the loan's form, not a plan form, 03 §3.3), with
    // `&action=change-amount&position=N` the «Изменить сумму платежа» dialog of that item (calendar, #121).
    const query = this.route.snapshot.queryParamMap;
    const creditorId = query.get('creditorId');
    if (creditorId) {
      this.filterForm.setValue({ creditorId });
    }
    this.loadLookups();
    this.loadLoans();
    this.loadPrimarySummary();
    const loanId = query.get('loanId');
    if (loanId) {
      // Back from the reference editor: `&draft=loan-payment` restores the payment form's draft.
      this.restorePaymentDraft.set(this.editorReturn.isRequested(query, PAYMENT_FORM_DRAFT_KEY));
      const action = query.get('action');
      const position = Number(query.get('position'));
      if (action === 'change-amount' && query.get('position') !== null && Number.isInteger(position)) {
        this.openById(loanId, 'change-amount', position);
      } else {
        this.openById(loanId, action === 'pay' ? 'pay' : 'details');
      }
    }
  }

  openById(id: string, action: 'pay' | 'details' | 'change-amount', position?: number): void {
    this.debtsService.getLoan(id).subscribe({
      next: (loan) => {
        const item = position === undefined ? undefined : loan.schedule.find((entry) => entry.position === position);
        if (action === 'pay' && loan.status === 'Active') {
          this.submitError.set(null);
          this.paymentLoan.set(loan);
        } else if (action === 'change-amount' && item) {
          this.amountChange.set({ loan, position: item.position });
        } else {
          this.detailsLoan.set(loan);
        }
        this.clearLinkParams();
      },
      error: (error: unknown) => {
        this.actionError.set(extractErrorMessage(error, 'Кредит не найден — возможно, он удалён.'));
        this.clearLinkParams();
      },
    });
  }

  loadPrimarySummary(): void {
    this.primarySummaryError.set(null);
    this.reportingService.getDebtsSummary().subscribe({
      next: (report) => this.primarySummary.set(report),
      error: (error: unknown) => {
        this.primarySummary.set(null);
        if (error instanceof HttpErrorResponse && error.status === 404) {
          return;
        }
        this.primarySummaryError.set(extractErrorMessage(error, 'Не удалось посчитать остаток по кредитам в основной валюте.'));
      },
    });
  }

  /** CTA of the loan detail: the detail closes and the chosen flow opens (same as the row actions). */
  chooseDetailAction(action: Exclude<RowAction, 'details'>, loan: Loan): void {
    this.detailsLoan.set(null);
    this.nextRowAction = { action, loan };
    this.onRowActionsClosed();
  }

  private clearLinkParams(): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { loanId: null, action: null, position: null, [FORM_DRAFT_QUERY_PARAM]: null },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  loadLookups(): void {
    this.lookupsError.set(null);
    forkJoin({
      creditors: this.debtsService.listCreditors({ includeInactive: true, limit: 100 }),
      currencies: this.referenceDataService.listCurrencies({ limit: 100 }),
      wallets: this.walletsService.list({ includeArchived: true, limit: 100 }),
      types: this.operationTypesStore.page(),
    }).subscribe({
      next: ({ creditors, currencies, wallets, types }) => {
        this.creditors.set(creditors.data);
        this.currencies.set(currencies.data);
        this.wallets.set(wallets.data);
        this.expenseTypes.set(types.data.filter((type) => type.isActive && type.behaviorKind === 'Expense'));
      },
      error: (error: unknown) => this.lookupsError.set(extractErrorMessage(error, 'Не удалось загрузить кредиторов, кошельки и справочники.')),
    });
  }

  loadLoans(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    const creditorId = this.filterForm.getRawValue().creditorId;
    this.hasActiveFilter.set(!!creditorId);
    this.debtsService.listLoans({ creditorId: creditorId || undefined }).subscribe({
      next: (page) => {
        this.loans.set(page.data);
        this.nextCursor.set(page.pagination.nextCursor);
        this.hasMore.set(page.pagination.hasMore);
        this.isLoading.set(false);
      },
      error: (error: unknown) => {
        this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить кредиты.'));
        this.isLoading.set(false);
      },
    });
  }

  loadMore(): void {
    const cursor = this.nextCursor();
    if (!cursor || this.isLoading()) {
      return;
    }
    this.isLoading.set(true);
    const creditorId = this.filterForm.getRawValue().creditorId;
    this.debtsService.listLoans({ creditorId: creditorId || undefined, cursor }).subscribe({
      next: (page) => {
        const result = appendPage(this.loans(), page);
        this.loans.set(result.items);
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
    this.loadLoans();
  }

  openCreateForm(): void {
    this.submitError.set(null);
    this.formState.set({ loan: null });
  }

  closeForm(): void {
    if (!this.isSubmitting()) {
      this.formState.set(null);
      this.submitError.set(null);
      this.runAfterClose();
    }
  }

  onDismissRequested(event: Event): void {
    if (this.isSubmitting()) {
      event.preventDefault();
    }
  }

  saveLoan(value: ObligationFormValue): void {
    const state = this.formState();
    if (!state || this.isSubmitting()) {
      return;
    }
    const terms = value.terms;
    const request$ = state.loan
      ? this.debtsService.updateLoan(state.loan.id, {
          creditorId: value.creditorId,
          name: value.name,
          startDate: value.startDate || null,
          defaultWalletId: value.defaultWalletId || null,
          expenseOperationTypeId: value.expenseOperationTypeId || null,
        })
      : terms
        ? this.debtsService.createLoan({
            creditorId: value.creditorId,
            name: value.name,
            currencyId: value.currencyId,
            ...terms,
            defaultWalletId: value.defaultWalletId || null,
            expenseOperationTypeId: value.expenseOperationTypeId || null,
          })
        : null;
    if (!request$) {
      return;
    }
    this.submit(request$, 'Не удалось сохранить кредит.', () => {
      this.formState.set(null);
      // A new loan is created with its schedule — no second dialog (#121).
      this.successMessage.set(state.loan ? 'Кредит сохранён' : 'Кредит добавлен');
    });
  }

  onCreditorCreated(creditor: Creditor): void {
    this.creditors.update((list) => [...list, creditor].sort((a, b) => a.name.localeCompare(b.name, 'ru')));
    this.creditorDialogOpen.set(false);
    this.obligationFormRef()?.selectCreditor(creditor.id);
  }

  openRowActions(loan: Loan): void {
    this.rowActionsLoan.set(loan);
  }

  closeRowActions(): void {
    this.nextRowAction = null;
    this.rowActionsLoan.set(null);
  }

  chooseRowAction(action: RowAction, loan: Loan): void {
    this.nextRowAction = { action, loan };
    this.rowActionsLoan.set(null);
  }

  onRowActionsClosed(): void {
    const next = this.nextRowAction;
    this.nextRowAction = null;
    if (!next) {
      return;
    }
    this.submitError.set(null);
    switch (next.action) {
      case 'pay':
        this.restorePaymentDraft.set(false);
        this.paymentLoan.set(next.loan);
        break;
      case 'details':
        this.detailsLoan.set(next.loan);
        break;
      case 'edit':
        this.formState.set({ loan: next.loan });
        break;
      case 'schedule':
        this.scheduleLoan.set(next.loan);
        break;
      case 'cancel':
      case 'delete':
        this.confirmError.set(null);
        this.confirmState.set({ action: next.action, loan: next.loan });
        break;
    }
  }

  /** Intents of slot `loans.list`. */
  onLoansListAction(intent: LoansListIntent): void {
    if (intent.type === 'retry') {
      this.loadLoans();
      return;
    }
    if (intent.type === 'load-more') {
      this.loadMore();
      return;
    }
    const loan = this.loans().find((item) => item.id === intent.loanId);
    if (!loan) {
      return;
    }
    switch (intent.type) {
      case 'details':
        this.detailsLoan.set(loan);
        break;
      case 'pay':
        this.chooseDetailAction('pay', loan);
        break;
      case 'more':
        this.openRowActions(loan);
        break;
    }
  }

  private loanRow(loan: Loan): LoanRowViewModel {
    const percent = this.settledPercent(loan);
    const next = loan.nextPayment;
    return {
      id: loan.id,
      name: loan.name,
      creditorName: this.creditorName(loan.creditorId),
      paid: percent ? { percentText: percent, progress: meterWidth(percent) } : null,
      amountToRepayText: this.money(loan.amountToRepay),
      remainingText: this.money(loan.remainingAmount),
      nextPayment: next
        ? {
            dueDateText: this.formatDate(next.dueDate),
            outstandingText: this.money(next.outstandingAmount),
            status: { value: next.status, label: scheduleItemStatusLabel(next), tone: this.scheduleTones[next.status] },
            highlight: next.status === 'Overdue' || next.status === 'Partial',
          }
        : null,
      noSchedule: loan.status === 'Active' && loan.schedule.length === 0,
      schedule: loan.schedule.map((item) => ({
        dueDateText: this.formatDate(item.dueDate),
        amountText: this.money(item.amount),
        paidText: this.money(item.paidAmount),
        outstandingText: this.money(item.outstandingAmount),
        status: { value: item.status, label: scheduleItemStatusLabel(item), tone: this.scheduleTones[item.status] },
      })),
      status: { value: loan.status, label: this.statusLabels[loan.status], tone: this.statusTones[loan.status] },
      canPay: loan.status === 'Active',
    };
  }

  canDelete(loan: Loan): boolean {
    return loan.payments.length === 0;
  }

  closePayment(): void {
    if (!this.isSubmitting()) {
      this.paymentLoan.set(null);
      this.submitError.set(null);
    }
  }

  savePayment(request: PaymentCreateRequest): void {
    const loan = this.paymentLoan();
    if (!loan) {
      return;
    }
    this.submit(this.debtsService.recordLoanPayment(loan.id, request), 'Не удалось зафиксировать платёж.', (updated) => {
      this.recentTypes.recordUsed(request.operationTypeId);
      this.paymentLoan.set(null);
      this.successMessage.set(updated.status === 'Repaid' ? 'Кредит погашен полностью' : 'Платёж учтён');
      this.walletsService.list({ includeArchived: true, limit: 100 }).subscribe({ next: (page) => this.wallets.set(page.data), error: () => undefined });
    });
  }

  closeSchedule(): void {
    if (!this.isSubmitting()) {
      this.scheduleLoan.set(null);
      this.submitError.set(null);
      this.runAfterClose();
    }
  }

  /** The structure editor wrote the schedule (preview → confirm inside the editor). */
  onScheduleSaved(updated: Loan): void {
    this.scheduleLoan.set(null);
    this.successMessage.set('График сохранён');
    this.afterClose = () => this.detailsLoan.set(updated);
    this.loadLoans();
    this.loadPrimarySummary();
  }

  onScheduleDismissRequested(event: Event): void {
    if (this.scheduleEditorRef()?.busy()) {
      event.preventDefault();
    }
  }

  /** «Изменить сумму платежа» of a schedule row of the loan detail. */
  openAmountChange(loan: Loan, item: LoanScheduleItem): void {
    if (!item.canChangeAmount) {
      return;
    }
    this.detailsLoan.set(null);
    this.amountChange.set({ loan, position: item.position });
  }

  /** «Погашено N%»: (paid + executed) / to repay — executed items (ADR-0026 §10) are settled as well as paid ones. */
  settledPercent(loan: Loan): string | null {
    const settled = loan.executedAmount ? addAmounts(loan.paidAmount.amount, loan.executedAmount.amount) : loan.paidAmount.amount;
    return percentOf(settled, loan.amountToRepay.amount);
  }

  onAmountDismissRequested(event: Event): void {
    if (this.amountDialogRef()?.busy()) {
      event.preventDefault();
    }
  }

  closeAmountChange(): void {
    if (this.amountDialogRef()?.busy()) {
      return;
    }
    this.amountChange.set(null);
    this.runAfterClose();
  }

  onAmountChanged(updated: Loan): void {
    this.amountChange.set(null);
    this.successMessage.set('Сумма платежа изменена');
    this.afterClose = () => this.detailsLoan.set(updated);
    this.loadLoans();
    this.loadPrimarySummary();
  }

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
      state.action === 'cancel' ? this.debtsService.cancelLoan(state.loan.id) : this.debtsService.deleteLoan(state.loan.id);
    request$.subscribe({
      next: () => {
        this.isConfirming.set(false);
        this.confirmState.set(null);
        this.successMessage.set(state.action === 'cancel' ? 'Кредит отменён' : 'Кредит удалён');
        this.loadLoans();
        this.loadPrimarySummary();
      },
      error: (error: unknown) => {
        this.isConfirming.set(false);
        this.confirmError.set(
          extractErrorMessage(error, state.action === 'cancel' ? 'Не удалось отменить кредит.' : 'Не удалось удалить кредит: возможно, по нему уже есть платежи.'),
        );
        if (error instanceof HttpErrorResponse && error.status === 409) {
          this.loadLoans();
        }
      },
    });
  }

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

  private runAfterClose(): void {
    const next = this.afterClose;
    this.afterClose = null;
    next?.();
  }

  private submit(request$: Observable<Loan>, fallback: string, onSuccess: (loan: Loan) => void): void {
    if (this.isSubmitting()) {
      return;
    }
    this.isSubmitting.set(true);
    this.submitError.set(null);
    request$.subscribe({
      next: (loan) => {
        this.isSubmitting.set(false);
        onSuccess(loan);
        this.loadLoans();
        this.loadPrimarySummary();
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.submitError.set(extractErrorMessage(error, fallback));
      },
    });
  }
}
