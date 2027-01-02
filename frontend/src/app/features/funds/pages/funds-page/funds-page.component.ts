import { safeReturnUrl } from '@shared/operation-types/operation-types-editor-link';
import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable, forkJoin } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { Loan } from '../../../../data-access/debts/debts-api.models';
import { DebtsApiService } from '../../../../data-access/debts/debts-api.service';
import {
  AccountReservation,
  Fund,
  FundAllocation,
  FundAllocationRequest,
  FundKind,
  FundSpending,
  FundSpendingRequest,
  FundWriteRequest,
  WalletReservation,
} from '../../../../data-access/funds/funds-api.models';
import { FundsApiService } from '../../../../data-access/funds/funds-api.service';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { Money, addAmounts, formatMoney, isZeroAmount, ratioToPercent } from '@shared/money/money';
import { formatRate } from '@shared/money/rate-math';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { appendPage } from '@shared/pagination/cursor-page';
import {
  AllocationCurrencyOption,
  AllocationFormComponent,
  AllocationPositionOption,
  AllocationWalletOption,
} from '../../components/allocation-form/allocation-form.component';
import { FUND_KIND_LABELS, FundFormComponent } from '../../components/fund-form/fund-form.component';
import { SPENDING_FORM_DRAFT_KEY, SPENDING_FORM_DRAFT_PARAM, SpendingFormComponent } from '../../components/spending-form/spending-form.component';
import { SPENDING_NOT_COUNTED_HINT, SpendingWalletOption, fundSaveErrorMessage, spendingStateLabel } from '../../funds.models';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { CheckboxComponent } from '@shared/ui/checkbox/checkbox.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { TabDefinition, TabsComponent } from '@shared/ui/tabs/tabs.component';
import { ToastComponent } from '@shared/ui/toast/toast.component';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { MotionEventsService, isGoalReachedTransition } from '../../../../core/motion/motion-events.service';
import { FundsListComponent } from '../../components/funds-list/funds-list.component';
import { FundCardViewModel, FundsListIntent, FundsListViewModel } from '../../view-models/funds-list.view-model';
import { ReservePositionViewModel } from '@shared/ui/reserve-positions/reserve-positions.component';
import { FundDetailComponent } from '../../components/fund-detail/fund-detail.component';
import {
  FundDetailIntent,
  FundDetailPlanningViewModel,
  FundDetailViewModel,
} from '../../view-models/funds-detail.view-model';
import { FORM_DRAFT_QUERY_PARAM, OperationTypesEditorReturn } from '@shared/operation-types/operation-types-editor-return';
import { RecentOperationTypes } from '../../../../data-access/reference-data/recent-operation-types';

/** spent + reserved of the same fund currency (for a response without `covered`). */
const addMoney = (left: Money, right: Money): Money => ({ amount: addAmounts(left.amount, right.amount), currencyId: left.currencyId });

/** #139: the «Взносы» tab is gone — an old `?tab=contributions` link opens «Фонды». */
type FundsTab = 'funds' | 'wallets';
const FUNDS_TABS: readonly FundsTab[] = ['funds', 'wallets'];
type RowAction = 'reserve' | 'release' | 'spend' | 'details' | 'edit' | 'close' | 'delete';

/**
 * Funds (#7, ADR-0010 §4, В13–В16, #13): a fund is a goal or a debt — money reserved from wallets for it and spent
 * against it. Cards show what is reserved and what is still to reserve, the coverage percent ((spent + reserved) /
 * target), spent and what is left of the goal (target − spent) once something was spent, «Достигнут» and the
 * reserve-coverage deficit («дефицит обеспечения резерва», В7); create/edit/close/delete with an optional free-text
 * creditor, start date and loan link (В9); reserve/release per account of any currency showing the account's free
 * funds and the amount converted into the fund currency (ADR-0012 М3, question 9); «Расход в счёт фонда» (a regular
 * expense in any currency with an optional manual rate, М8, that releases the reserve on the accounts it touches) with
 * the history of expenses; and the per-wallet overview with its accounts (balance, reserved, free, deficit). Amounts of
 * other currencies count in the fund currency at the current rate — its date is shown next to them, and currencies
 * without a rate are named. A reserve never changes a balance.
 */
@Component({
  selector: 'app-funds',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    RouterLink,
    AllocationFormComponent,
    FundFormComponent,
    SpendingFormComponent,
    ButtonComponent,
    CheckboxComponent,
    SelectComponent,
    SelectOptionDirective,
    DialogComponent,
    EmptyStateComponent,
    ErrorStateComponent,
    IconComponent,
    LoadingStateComponent,
    SkeletonComponent,
    TabsComponent,
    ToastComponent,
    ThemeSlotComponent,
  ],
  templateUrl: './funds-page.component.html',
  styleUrl: './funds-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FundsComponent implements OnInit {
  private readonly fundsService = inject(FundsApiService);
  private readonly debtsService = inject(DebtsApiService);
  private readonly walletsService = inject(WalletsApiService);
  private readonly referenceDataService = inject(ReferenceDataApiService);
  private readonly operationTypesStore = inject(OperationTypesStore);
  private readonly formBuilder = inject(FormBuilder);
  private readonly motionEvents = inject(MotionEventsService);

  /** Default renderer of slot `funds.list` (ADR-0015 §4). */
  readonly fundsListRenderer = FundsListComponent;
  /** Default renderer of slot `funds.detail` (ADR-0015 §4). */
  readonly fundDetailRenderer = FundDetailComponent;

  readonly tabs: TabDefinition[] = [
    { id: 'funds', label: 'Фонды' },
    { id: 'wallets', label: 'Резервы по кошелькам и счетам' },
  ];
  readonly activeTab = signal<FundsTab>('funds');

  readonly currencies = signal<Currency[]>([]);
  readonly wallets = signal<Wallet[]>([]);
  readonly expenseTypes = signal<OperationType[]>([]);
  readonly loans = signal<Loan[]>([]);
  readonly reservations = signal<WalletReservation[]>([]);
  readonly reservationsError = signal<string | null>(null);
  readonly lookupsError = signal<string | null>(null);

  readonly funds = signal<Fund[]>([]);

  /** View model of slot `funds.list`: the loaded funds as display data (amounts formatted, flags from the server). */
  readonly fundsListVm = computed<FundsListViewModel>(() => ({ funds: this.funds().map((fund) => this.fundCard(fund)) }));
  readonly nextCursor = signal<string | null>(null);
  readonly hasMore = signal(false);
  readonly isLoading = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly filterForm = this.formBuilder.nonNullable.group({ includeClosed: [false], kind: ['' as FundKind | ''] });

  /** #125: the list by type (server filter `kind`). */
  readonly kindFilters: ReadonlyArray<{ value: FundKind | ''; label: string }> = [
    { value: '', label: 'Все типы' },
    { value: 'Goal', label: 'Накопления' },
    { value: 'Debt', label: 'Долги' },
    { value: 'Unclassified', label: 'Тип не выбран' },
  ];

  readonly successMessage = signal<string | null>(null);

  readonly formState = signal<{ fund: Fund | null; kind?: 'Goal' | 'Debt' | null; returnTo?: string | null } | null>(null);
  readonly allocationState = signal<{ mode: 'reserve' | 'release'; fund: Fund } | null>(null);
  readonly spendingFund = signal<Fund | null>(null);
  /** The spending form reopened from the reference editor restores its draft (issue #65 §6). */
  readonly restoreSpendingDraft = signal(false);
  readonly detailsFund = signal<Fund | null>(null);
  /** View model of slot `funds.detail` (the open fund detail), null when it is closed. */
  readonly fundDetailVm = computed<FundDetailViewModel | null>(() => {
    const fund = this.detailsFund();
    return fund ? this.fundDetail(fund) : null;
  });
  readonly confirmState = signal<{ action: 'close' | 'delete'; fund: Fund } | null>(null);

  readonly isSubmitting = signal(false);
  readonly submitError = signal<string | null>(null);

  readonly rowActionsFund = signal<Fund | null>(null);
  private nextRowAction: { action: RowAction; fund: Fund } | null = null;

  /** Non-archived wallets of any currency (ADR-0012 М8), with their accounts and the fund's reserve on each in the fund currency. */
  readonly spendingWallets = computed<SpendingWalletOption[]>(() => {
    const fund = this.spendingFund();
    if (!fund) {
      return [];
    }
    const reserved = new Map<string, string>();
    for (const allocation of fund.allocations) {
      if (allocation.convertedAmount) {
        reserved.set(allocation.walletId, addAmounts(reserved.get(allocation.walletId) ?? '0', allocation.convertedAmount.amount));
      }
    }
    return this.wallets()
      .filter((wallet) => !wallet.isArchived)
      .map((wallet) => ({
        id: wallet.id,
        name: wallet.name,
        accountingStartDate: wallet.accountingStartDate,
        accounts: wallet.accounts.map((account) => ({
          id: account.id,
          currencyId: account.currencyId,
          accountingStartDate: account.accountingStartDate,
          isArchived: account.isArchived,
        })),
        reserved: reserved.get(wallet.id) ?? '0',
      }));
  });

  protected readonly spendingStateLabel = spendingStateLabel;
  protected readonly spendingNotCountedHint = SPENDING_NOT_COUNTED_HINT;
  protected readonly formatDate = formatDateText;

  /**
   * Wallets for a reserve (ADR-0032 §2, #161): not archived wallets with their not archived accounts (any currency) and
   * their free funds — the account's and the wallet's (in the wallet currency = the primary account's, ADR-0032 §1).
   */
  readonly allocationWallets = computed<AllocationWalletOption[]>(() => {
    if (this.allocationState()?.mode !== 'reserve') {
      return [];
    }
    const accountFree = new Map<string, string>();
    const walletFree = new Map<string, Money>();
    for (const reservation of this.reservations()) {
      walletFree.set(reservation.walletId, reservation.free);
      for (const account of reservation.accounts ?? []) {
        accountFree.set(account.accountId, account.free.amount);
      }
    }
    return this.wallets()
      .filter((wallet) => !wallet.isArchived)
      .map((wallet) => {
        const primary = wallet.accounts.find((account) => account.id === wallet.primaryAccountId);
        const primaryCurrencyId = primary?.currencyId ?? wallet.displayCurrencyId;
        const free = walletFree.get(wallet.id);
        return {
          id: wallet.id,
          label: wallet.name,
          primaryCurrencyId,
          free: free && free.currencyId === primaryCurrencyId ? free.amount : null,
          accounts: wallet.accounts
            .filter((account) => !account.isArchived)
            .map((account) => ({
              id: account.id,
              walletId: wallet.id,
              label: this.currencyCode(account.currencyId),
              currencyId: account.currencyId,
              currencyCode: this.currencyCode(account.currencyId),
              available: accountFree.get(account.id) ?? account.currentBalance.amount,
            })),
        };
      });
  });

  /** Currencies a reserve may be in (ADR-0032 §2: no account of it is needed). */
  readonly allocationCurrencies = computed<AllocationCurrencyOption[]>(() =>
    this.currencies().map((currency) => ({ id: currency.id, code: currency.code })),
  );

  /** The fund's positions for a release by id (ADR-0032 §4, #161), each in its currency. */
  readonly allocationPositions = computed<AllocationPositionOption[]>(() => {
    const state = this.allocationState();
    if (state?.mode !== 'release') {
      return [];
    }
    return state.fund.allocations.map((allocation) => {
      const currencyCode = allocation.amount.currencyCode ?? this.currencyCode(allocation.amount.currencyId);
      return {
        id: allocation.id,
        label: `${this.positionLabel(allocation)} · ${currencyCode}`,
        currencyId: allocation.amount.currencyId,
        currencyCode,
        available: allocation.amount.amount,
      };
    });
  });

  /** Non-archived wallets, plus archived ones that still show a reserve (never expected, but not hidden if it happens). */
  readonly visibleReservations = computed(() =>
    this.reservations().filter((item) => {
      const wallet = this.wallets().find((candidate) => candidate.id === item.walletId);
      return !wallet?.isArchived || !isZeroAmount(item.reserved.amount);
    }),
  );

  constructor() {
    this.filterForm.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.loadFunds());
  }

  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly recentTypes = inject(RecentOperationTypes);
  private readonly editorReturn = inject(OperationTypesEditorReturn);
  readonly actionError = signal<string | null>(null);

  ngOnInit(): void {
    this.loadLookups();
    this.loadFunds();
    this.loadReservations();
    // Cross-link `?fundId=` (the audit, an old `/debts?debtId=` link — a migrated fund keeps the debt's id) opens the
    // fund detail, also for a fund outside the first page. A debt merged into an existing fund kept the fund's id, so
    // an old debt link (`from=debt`) may not find it — the message then points to the list instead of «deleted».
    const query = this.route.snapshot.queryParamMap;
    const tab = query.get('tab') as FundsTab | null;
    if (tab && FUNDS_TABS.includes(tab)) {
      this.activeTab.set(tab);
    }
    this.reopenSpendingFromDraft();
    this.openCreateFromLink();
    const fundId = query.get('fundId');
    if (fundId) {
      const fromDebt = query.get('from') === 'debt';
      this.fundsService.get(fundId).subscribe({
        next: (fund) => this.openDetails(fund),
        error: (error: unknown) =>
          this.actionError.set(
            fromDebt && error instanceof HttpErrorResponse && error.status === 404
              ? 'Долг перенесён в фонды — найдите его в списке фондов по названию.'
              : extractErrorMessage(error, 'Фонд не найден — возможно, он удалён.'),
          ),
      });
    }
  }

  /**
   * #127: `?create=Goal|Debt&returnTo=<in-app path>` (the plan editor's «Создать цель») opens the create form with the type
   * preselected; after the fund is created the user goes back to `returnTo`. The query is dropped so a reload does not reopen it.
   */
  private openCreateFromLink(): void {
    const query = this.route.snapshot.queryParamMap;
    const create = query.get('create');
    if (create !== 'Goal' && create !== 'Debt') {
      return;
    }
    this.submitError.set(null);
    this.formState.set({ fund: null, kind: create, returnTo: safeReturnUrl(query.get('returnTo')) });
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { create: null, returnTo: null },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  /** Back from the reference editor (`?draft=fund-spending&spendFundId=<id>`): the fund's spending form with the draft. */
  private reopenSpendingFromDraft(): void {
    const query = this.route.snapshot.queryParamMap;
    const fundId = query.get(SPENDING_FORM_DRAFT_PARAM);
    if (!this.editorReturn.isRequested(query, SPENDING_FORM_DRAFT_KEY) || !fundId) {
      return;
    }
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { [FORM_DRAFT_QUERY_PARAM]: null, [SPENDING_FORM_DRAFT_PARAM]: null },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
    this.fundsService.get(fundId).subscribe({
      next: (fund) => {
        this.submitError.set(null);
        this.restoreSpendingDraft.set(true);
        this.spendingFund.set(fund);
      },
      error: (error: unknown) => this.actionError.set(extractErrorMessage(error, 'Фонд не найден — возможно, он удалён.')),
    });
  }

  /** Opens the fund detail. */
  openDetails(fund: Fund): void {
    this.detailsFund.set(fund);
  }

  closeDetails(): void {
    this.detailsFund.set(null);
    if (this.route.snapshot.queryParamMap.has('fundId')) {
      void this.router.navigate([], { relativeTo: this.route, queryParams: { fundId: null, from: null }, queryParamsHandling: 'merge', replaceUrl: true });
    }
  }

  /** CTA of the fund detail: the detail closes and the chosen flow opens (same as the row actions). */
  chooseDetailAction(action: Exclude<RowAction, 'details'>, fund: Fund): void {
    this.closeDetails();
    this.nextRowAction = { action, fund };
    this.onRowActionsClosed();
  }

  /** «···» of the fund detail on a phone: the detail closes and the fund's action list opens (secondary actions). */
  openMoreFromDetail(fund: Fund): void {
    this.closeDetails();
    this.rowActionsFund.set(fund);
  }

  selectTab(id: string): void {
    this.activeTab.set(id as FundsTab);
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { tab: id === 'funds' ? null : id },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  loadLookups(): void {
    this.lookupsError.set(null);
    forkJoin({
      currencies: this.referenceDataService.listCurrencies({ limit: 100 }),
      wallets: this.walletsService.list({ includeArchived: true, limit: 100 }),
      loans: this.debtsService.listLoans({ limit: 100 }),
      types: this.operationTypesStore.page(),
    }).subscribe({
      next: ({ currencies, wallets, loans, types }) => {
        this.currencies.set(currencies.data);
        this.wallets.set(wallets.data);
        this.loans.set(loans.data);
        this.expenseTypes.set(types.data.filter((type) => type.isActive && type.behaviorKind === 'Expense'));
      },
      error: (error: unknown) =>
        this.lookupsError.set(extractErrorMessage(error, 'Не удалось загрузить кошельки, валюты, кредиты и типы расходов.')),
    });
  }

  private listFilter(): { includeClosed: boolean; kind: FundKind | null } {
    const { includeClosed, kind } = this.filterForm.getRawValue();
    return { includeClosed, kind: kind || null };
  }

  loadFunds(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.fundsService.list(this.listFilter()).subscribe({
      next: (page) => {
        this.funds.set(page.data);
        this.nextCursor.set(page.pagination.nextCursor);
        this.hasMore.set(page.pagination.hasMore);
        this.isLoading.set(false);
      },
      error: (error: unknown) => {
        this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить фонды.'));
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
    this.fundsService.list({ ...this.listFilter(), cursor }).subscribe({
      next: (page) => {
        const result = appendPage(this.funds(), page);
        this.funds.set(result.items);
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

  loadReservations(): void {
    this.reservationsError.set(null);
    this.fundsService.listWalletReservations().subscribe({
      next: (items) => this.reservations.set(items),
      error: (error: unknown) => this.reservationsError.set(extractErrorMessage(error, 'Не удалось загрузить резервы по кошелькам.')),
    });
  }

  openCreateForm(): void {
    this.submitError.set(null);
    this.formState.set({ fund: null });
  }

  closeForm(): void {
    if (!this.isSubmitting()) {
      this.formState.set(null);
      this.submitError.set(null);
    }
  }

  onDismissRequested(event: Event): void {
    if (this.isSubmitting()) {
      event.preventDefault();
    }
  }

  saveFund(request: FundWriteRequest): void {
    const state = this.formState();
    if (!state) {
      return;
    }
    const request$ = state.fund ? this.fundsService.update(state.fund.id, request) : this.fundsService.create(request);
    this.submit(
      request$,
      'Не удалось сохранить фонд.',
      (saved) => {
        this.formState.set(null);
        if (!state.fund && state.returnTo) {
          void this.router.navigateByUrl(state.returnTo);
          return;
        }
        this.successMessage.set(state.fund ? 'Фонд сохранён' : 'Фонд создан');
        // A lowered target can make the goal reached by the expenses already made (ADR-0015 §5 milestone).
        this.publishGoalReached(state.fund, saved as Fund | null);
      },
      (error) => fundSaveErrorMessage(error),
    );
  }

  openRowActions(fund: Fund): void {
    this.rowActionsFund.set(fund);
  }

  closeRowActions(): void {
    this.nextRowAction = null;
    this.rowActionsFund.set(null);
  }

  chooseRowAction(action: RowAction, fund: Fund): void {
    this.nextRowAction = { action, fund };
    this.rowActionsFund.set(null);
  }

  onRowActionsClosed(): void {
    const next = this.nextRowAction;
    this.nextRowAction = null;
    if (!next) {
      return;
    }
    this.submitError.set(null);
    switch (next.action) {
      case 'reserve':
      case 'release':
        this.loadReservations();
        this.allocationState.set({ mode: next.action, fund: next.fund });
        break;
      case 'spend':
        this.restoreSpendingDraft.set(false);
        this.spendingFund.set(next.fund);
        break;
      case 'details':
        this.openDetails(next.fund);
        break;
      case 'edit':
        this.formState.set({ fund: next.fund });
        break;
      case 'close':
      case 'delete':
        this.confirmState.set({ action: next.action, fund: next.fund });
        break;
    }
  }

  closeAllocation(): void {
    if (!this.isSubmitting()) {
      this.allocationState.set(null);
      this.submitError.set(null);
    }
  }

  saveAllocation(request: FundAllocationRequest): void {
    const state = this.allocationState();
    if (!state) {
      return;
    }
    const request$ = state.mode === 'reserve' ? this.fundsService.reserve(state.fund.id, request) : this.fundsService.release(state.fund.id, request);
    this.submit(request$, state.mode === 'reserve' ? 'Не удалось зарезервировать.' : 'Не удалось снять резерв.', () => {
      this.motionEvents.publishDataChange({ kind: state.mode, entityId: state.fund.id });
      this.allocationState.set(null);
      this.successMessage.set(state.mode === 'reserve' ? 'Деньги зарезервированы' : 'Резерв снят');
    });
  }

  closeSpending(): void {
    if (!this.isSubmitting()) {
      this.spendingFund.set(null);
      this.submitError.set(null);
    }
  }

  saveSpending(request: FundSpendingRequest): void {
    const fund = this.spendingFund();
    if (!fund) {
      return;
    }
    this.submit(this.fundsService.recordSpending(fund.id, request), 'Не удалось учесть расход.', (updated) => {
      this.recentTypes.recordUsed(request.operationTypeId);
      this.motionEvents.publishDataChange({ kind: 'fund-spending', entityId: fund.id });
      // `fund` is the state on screen before this write; `updated` is the server's answer to it.
      this.publishGoalReached(fund, updated as Fund | null);
      this.spendingFund.set(null);
      this.successMessage.set((updated as Fund | null)?.isReached ? 'Расход учтён, цель достигнута' : 'Расход учтён');
      // The expense changed a wallet balance — free funds and the reserve hints depend on it.
      this.reloadWallets();
    });
  }

  closeConfirm(): void {
    if (!this.isSubmitting()) {
      this.confirmState.set(null);
      this.submitError.set(null);
    }
  }

  confirm(): void {
    const state = this.confirmState();
    if (!state) {
      return;
    }
    const request$: Observable<unknown> = state.action === 'close' ? this.fundsService.close(state.fund.id) : this.fundsService.delete(state.fund.id);
    this.submit(request$, state.action === 'close' ? 'Не удалось закрыть фонд.' : 'Не удалось удалить фонд: по нему уже были резервы или расходы, его можно только закрыть.', () => {
      this.confirmState.set(null);
      this.successMessage.set(state.action === 'close' ? 'Фонд закрыт, резервы сняты' : 'Фонд удалён');
    });
  }

  onFundsListAction(intent: FundsListIntent): void {
    const fund = this.funds().find((item) => item.id === intent.fundId);
    if (!fund) {
      return;
    }
    switch (intent.type) {
      case 'details':
        this.openDetails(fund);
        break;
      case 'spend':
      case 'reserve':
        this.chooseDetailAction(intent.type, fund);
        break;
      case 'more':
        this.openRowActions(fund);
        break;
    }
  }

  /** Intents of slot `funds.detail` and of the detail dialog footer. */
  onFundDetailAction(intent: FundDetailIntent): void {
    const fund = this.detailsFund();
    if (intent.type === 'dismiss' || !fund) {
      this.closeDetails();
      return;
    }
    switch (intent.type) {
      case 'more':
        this.openMoreFromDetail(fund);
        return;
      default:
        this.chooseDetailAction(intent.type, fund);
    }
  }

  /** Milestone only for a transition seen in this session: on screen not reached → the server says reached. */
  private publishGoalReached(before: Fund | null, after: Fund | null): void {
    if (before && after && isGoalReachedTransition(before, after)) {
      this.motionEvents.publishMilestone({ kind: 'fund-goal-reached', fundId: after.id });
    }
  }

  private fundCard(fund: Fund): FundCardViewModel {
    const linkLabel = this.linkLabel(fund);
    const linkTarget = this.linkTarget(fund);
    const missingRates = this.missingRatesNote(fund);
    const rates = missingRates ?? this.ratesNote(fund);
    return {
      id: fund.id,
      name: fund.name,
      kind: fund.kind ?? 'Unclassified',
      kindLabel: FUND_KIND_LABELS[fund.kind ?? 'Unclassified'],
      overdue: fund.isOverdue === true,
      active: fund.status === 'Active',
      reached: this.isGoalReached(fund),
      creditorName: fund.creditorName || null,
      link: linkLabel && linkTarget ? { label: linkLabel, target: linkTarget } : null,
      reservedText: this.money(fund.reserved),
      toReserveText: this.money(fund.toReserve),
      percentText: this.percent(fund),
      progress: this.progressValue(fund),
      targetText: this.money(fund.targetAmount),
      spending: this.hasSpent(fund) ? { spentText: this.money(fund.spent), remainingText: this.money(fund.remaining) } : null,
      deficitText: this.hasDeficit(fund.deficit) ? this.money(fund.deficit) : null,
      ratesNote: rates ? { text: rates, missing: missingRates !== null } : null,
      positions: fund.allocations.map((allocation) => this.positionView(fund, allocation)),
      canSpend: this.canSpend(fund),
      canReserve: this.canReserve(fund),
      loanPayment: this.loanPaymentTarget(fund),
    };
  }

  private fundDetail(fund: Fund): FundDetailViewModel {
    const linkLabel = this.linkLabel(fund);
    const linkTarget = this.linkTarget(fund);
    const missingRates = this.missingRatesNote(fund);
    const rates = missingRates ?? this.ratesNote(fund);
    const active = fund.status === 'Active';
    return {
      id: fund.id,
      name: fund.name,
      active,
      reached: this.isGoalReached(fund),
      percentText: this.percent(fund),
      progress: this.progressValue(fund),
      creditorName: fund.creditorName || null,
      kindLabel: FUND_KIND_LABELS[fund.kind ?? 'Unclassified'],
      isDebt: fund.kind === 'Debt',
      overdue: fund.isOverdue === true,
      startDateText: fund.startDate ? this.formatDate(fund.startDate) : null,
      targetText: this.money(fund.targetAmount),
      spentText: this.money(fund.spent),
      remainingText: this.money(fund.remaining),
      reservedText: this.money(fund.reserved),
      toReserveText: this.money(fund.toReserve),
      deficitText: this.hasDeficit(fund.deficit) ? this.money(fund.deficit) : null,
      link: linkLabel && linkTarget ? { label: linkLabel, target: linkTarget } : null,
      ratesNote: rates ? { text: rates, missing: missingRates !== null } : null,
      showConverted: this.hasOtherCurrencies(fund),
      allocations: fund.allocations.map((allocation) => this.positionView(fund, allocation)),
      spendings: fund.spendings.map((spending) => ({
        operationId: spending.operationId,
        dateText: this.formatDate(spending.spendingDate),
        walletName: this.walletName(spending.walletId),
        amountText: this.money(spending.amount),
        convertedText: this.spendingConverted(fund, spending),
        counted: spending.isCounted,
        stateText: this.spendingStateLabel(spending),
        hint: spending.isCounted ? null : this.spendingNotCountedHint,
      })),
      fullyCovered: active && !this.canReserve(fund),
      planning: this.planningVm(fund),
      actions: {
        canEdit: active,
        canRelease: active && fund.allocations.length > 0,
        canSpend: this.canSpend(fund),
        canReserve: this.canReserve(fund),
        loanPayment: this.loanPaymentTarget(fund),
        audit: { path: '/settings/audit', query: { entityType: 'Fund', entityId: fund.id } },
      },
    };
  }

  /** Deadline and priority of the fund (#139: no contribution schedule). */
  private planningVm(fund: Fund): FundDetailPlanningViewModel {
    return {
      coveredText: this.money(fund.covered ?? addMoney(fund.spent, fund.reserved)),
      targetDateText: fund.targetDate ? this.formatDate(fund.targetDate) : null,
      priorityText: String(fund.priority ?? 0),
    };
  }

  // ---- display helpers ----

  percent(fund: Fund): string {
    return ratioToPercent(fund.progress);
  }

  /** «Достигнут» comes from the server (`isReached`: spent ≥ target); the fund stays active until closed manually. */
  isGoalReached(fund: Fund): boolean {
    return fund.isReached;
  }

  /**
   * An expense against the fund is possible for an active fund with something left (amount ≤ remaining). Not offered
   * for a fund linked to a loan: such an expense would not pay the loan — a loan payment releases the fund's reserve
   * itself (В9), so the fund offers «Внести платёж по кредиту» instead (loanPaymentTarget). The server does not forbid it.
   */
  canSpend(fund: Fund): boolean {
    return fund.status === 'Active' && !fund.linkedLoanId && !isZeroAmount(fund.remaining.amount);
  }

  /** «Внести платёж по кредиту» of an active fund linked to a loan: the loan's payment form on «Кредиты». */
  loanPaymentTarget(fund: Fund): { path: string; query: Record<string, string> } | null {
    return fund.status === 'Active' && fund.linkedLoanId
      ? { path: '/obligations/loans', query: { loanId: fund.linkedLoanId, action: 'pay' } }
      : null;
  }

  /** Reserving more is offered while the goal is not covered by expenses and reserve (toReserve > 0). */
  canReserve(fund: Fund): boolean {
    return fund.status === 'Active' && !isZeroAmount(fund.toReserve.amount);
  }

  /** «Потрачено» and «Осталось до цели» are shown on the card only once something was spent against the fund. */
  hasSpent(fund: Fund): boolean {
    return !isZeroAmount(fund.spent.amount);
  }

  /** A fund with reserve history or expenses against the goal can only be closed. */
  canDelete(fund: Fund): boolean {
    return !fund.hasAllocationHistory && !fund.hasSpendings;
  }

  /** Router link of the loan the fund is linked to (its detail opens on the «Кредиты» page). */
  linkTarget(fund: Fund): { path: string; query: Record<string, string> } | null {
    return fund.linkedLoanId ? { path: '/obligations/loans', query: { loanId: fund.linkedLoanId } } : null;
  }

  progressValue(fund: Fund): number {
    const value = ratioToPercent(fund.progress);
    return value.length > 3 || Number(value) > 100 ? 100 : Number(value);
  }

  hasDeficit(money: Money): boolean {
    return !isZeroAmount(money.amount);
  }

  /** «Наличные · USD» — an account by its wallet and currency. */
  /** «Карта · весь кошелёк» (ADR-0032 §2) or «Карта · USD» — the wallet and the account (its currency) of a position. */
  positionLabel(allocation: FundAllocation): string {
    if (allocation.accountId === null) {
      return `${this.walletName(allocation.walletId)} · весь кошелёк`;
    }
    const account = this.wallets()
      .find((wallet) => wallet.id === allocation.walletId)
      ?.accounts.find((candidate) => candidate.id === allocation.accountId);
    return this.accountLabel(allocation.walletId, account?.currencyId ?? allocation.amount.currencyId);
  }

  accountLabel(walletId: string, currencyId: string): string {
    const code = this.currencyCode(currencyId);
    return code ? `${this.walletName(walletId)} · ${code}` : this.walletName(walletId);
  }

  /** «по курсу на 01.12.2026» next to amounts converted into the fund currency (risk «курс меняется без операций»). */
  ratesNote(fund: Fund): string | null {
    return fund.ratesAsOfDate ? `Суммы в других валютах — по курсу на ${formatDateText(fund.ratesAsOfDate)}` : null;
  }

  /** «Нет курса к EUR: USD, GBP — эти суммы не вошли в итоги фонда». */
  missingRatesNote(fund: Fund): string | null {
    const ids = fund.missingRateCurrencyIds ?? [];
    if (ids.length === 0) {
      return null;
    }
    return `Нет курса к ${this.currencyCode(fund.currencyId)}: ${ids.map((id) => this.currencyCode(id) || id).join(', ')} — эти суммы не вошли в итоги фонда`;
  }

  /**
   * A reserve position as the server gives it (#161, ADR-0032 §2–§3): the nominal in its currency; the equivalent in the fund
   * currency (`convertedAmount`) when the currency differs; the current coverage by account in the account currencies (listed,
   * never added; a part in another currency than the position also shows its value in the position currency); the
   * shortfall (`deficit`); the pairs without a rate (`missingRates`, plus position → fund currency when `convertedAmount` is
   * null) instead of a zero. Nothing is recomputed on the client.
   */
  positionView(fund: Fund, allocation: FundAllocation): ReservePositionViewModel {
    const currencyId = allocation.amount.currencyId;
    const otherCurrency = currencyId !== fund.currencyId;
    const missingRates = (allocation.missingRates ?? []).map((pair) => ({
      pairText: `${this.currencyCode(pair.fromCurrencyId) || pair.fromCurrencyId} → ${this.currencyCode(pair.toCurrencyId) || pair.toCurrencyId}`,
      amountText: this.money(pair.amount),
    }));
    if (otherCurrency && !allocation.convertedAmount) {
      const pairText = `${this.currencyCode(currencyId) || currencyId} → ${this.currencyCode(fund.currencyId) || fund.currencyId}`;
      if (!missingRates.some((missing) => missing.pairText === pairText)) {
        missingRates.push({ pairText, amountText: this.money(allocation.amount) });
      }
    }
    const coverage = allocation.coverage ?? [];
    return {
      id: allocation.id,
      label: this.positionLabel(allocation),
      nominalText: this.money(allocation.amount),
      equivalentText: otherCurrency && allocation.convertedAmount ? this.money(allocation.convertedAmount) : null,
      coveredText:
        coverage.length > 0
          ? coverage
              .map((part) =>
                part.amount.currencyId === currencyId ? this.money(part.amount) : `${this.money(part.amount)} (${this.money(part.positionAmount)})`,
              )
              .join(' + ')
          : null,
      deficitText: this.hasDeficit(allocation.deficit) ? this.money(allocation.deficit) : null,
      missingRates,
    };
  }

  /** The expense in the fund currency and the rate it was counted by. */
  spendingConverted(fund: Fund, spending: FundSpending): string {
    if (spending.amount.currencyId === fund.currencyId) {
      return '—';
    }
    if (!spending.convertedAmount) {
      return 'нет курса';
    }
    const rate = spending.manualRate ? ` (курс вручную ${formatRate(spending.manualRate)})` : ' (по текущему курсу)';
    return `${this.money(spending.convertedAmount)}${rate}`;
  }

  /** A fund holds or spent money in other currencies — the detail shows the converted column. */
  hasOtherCurrencies(fund: Fund): boolean {
    return (
      fund.allocations.some((allocation) => allocation.amount.currencyId !== fund.currencyId) ||
      fund.spendings.some((spending) => spending.amount.currencyId !== fund.currencyId)
    );
  }

  /** Accounts of a wallet in the reservations overview, shown under it when there is more than one. */
  reservationAccounts(item: WalletReservation): AccountReservation[] {
    const accounts = item.accounts ?? [];
    return accounts.length > 1 ? accounts.filter((account) => !account.isArchived || !isZeroAmount(account.balance.amount)) : [];
  }

  linkLabel(fund: Fund): string | null {
    return fund.linkedLoanId ? `Кредит: ${this.loans().find((loan) => loan.id === fund.linkedLoanId)?.name ?? 'недоступен'}` : null;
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

  private reloadWallets(): void {
    this.walletsService.list({ includeArchived: true, limit: 100 }).subscribe({ next: (page) => this.wallets.set(page.data), error: () => undefined });
  }

  private submit(
    request$: Observable<unknown>,
    fallback: string,
    onSuccess: (result: unknown) => void,
    mapError: (error: unknown) => string = (error) => extractErrorMessage(error, fallback),
  ): void {
    if (this.isSubmitting()) {
      return;
    }
    this.isSubmitting.set(true);
    this.submitError.set(null);
    request$.subscribe({
      next: (result) => {
        this.isSubmitting.set(false);
        onSuccess(result);
        this.loadFunds();
        this.loadReservations();
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.submitError.set(mapError(error));
        if (error instanceof HttpErrorResponse && error.status === 409) {
          // Free funds may have changed since the form opened (an expense, another fund) — refresh the hints.
          this.loadReservations();
        }
      },
    });
  }
}
