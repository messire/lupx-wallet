import { safeReturnUrl } from '@shared/operation-types/operation-types-editor-link';
import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable, Subject, catchError, forkJoin, map, of, switchMap } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { Loan } from '../../../../data-access/debts/debts-api.models';
import { DebtsApiService } from '../../../../data-access/debts/debts-api.service';
import {
  AccountReservation,
  Fund,
  FundAllocation,
  FundAllocationRequest,
  FundKind,
  FundReservePlan,
  FundReservePlanRequest,
  FundSpending,
  FundSpendingRequest,
  FundWriteRequest,
  WalletReservation,
} from '../../../../data-access/funds/funds-api.models';
import { ReportingApiService } from '../../../../data-access/reporting/reporting-api.service';
import {
  FundPlanBudgetMonth,
  planBudgetMonthLabel,
  planBudgetMonthOf,
} from '../../../../data-access/reporting/fund-contributions.models';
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
import { AllocationAccountOption, AllocationFormComponent } from '../../components/allocation-form/allocation-form.component';
import { FUND_KIND_LABELS, FUND_STRATEGY_LABELS, FundContributionAccountOption, FundFormComponent } from '../../components/fund-form/fund-form.component';
import { FundContributionsComponent } from '../../components/fund-contributions/fund-contributions.component';
import { SPENDING_FORM_DRAFT_KEY, SPENDING_FORM_DRAFT_PARAM, SpendingFormComponent } from '../../components/spending-form/spending-form.component';
import { ReservePlanAccountOption, ReservePlanFormComponent } from '../../components/reserve-plan-form/reserve-plan-form.component';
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
import { FundDetailComponent } from '../../components/fund-detail/fund-detail.component';
import {
  FundDetailIntent,
  FundDetailPlanningViewModel,
  FundDetailReservePlansViewModel,
  FundDetailViewModel,
} from '../../view-models/funds-detail.view-model';
import { FORM_DRAFT_QUERY_PARAM, OperationTypesEditorReturn } from '@shared/operation-types/operation-types-editor-return';
import { RecentOperationTypes } from '../../../../data-access/reference-data/recent-operation-types';

/** spent + reserved of the same fund currency (for a response without `covered`). */
const addMoney = (left: Money, right: Money): Money => ({ amount: addAmounts(left.amount, right.amount), currencyId: left.currencyId });

type FundsTab = 'funds' | 'contributions' | 'wallets';
const FUNDS_TABS: readonly FundsTab[] = ['funds', 'contributions', 'wallets'];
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
    FundContributionsComponent,
    SpendingFormComponent,
    ReservePlanFormComponent,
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
  private readonly reportingService = inject(ReportingApiService);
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
    { id: 'contributions', label: 'Взносы' },
    { id: 'wallets', label: 'Резервы по кошелькам и счетам' },
  ];
  readonly activeTab = signal<FundsTab>('funds');
  /** Bumped after fund writes outside the «Взносы» tab — the tab reloads its projection (R3). */
  readonly contributionsRefresh = signal(0);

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
  /** Critic M7: the months of the open fund governed by a plan item (its own next occurrence there is superseded). */
  readonly detailsBudgetMonths = signal<FundPlanBudgetMonth[]>([]);
  /** View model of slot `funds.detail` (the open fund detail), null when it is closed. */
  readonly fundDetailVm = computed<FundDetailViewModel | null>(() => {
    const fund = this.detailsFund();
    return fund ? this.fundDetail(fund) : null;
  });
  readonly confirmState = signal<{ action: 'close' | 'delete'; fund: Fund } | null>(null);

  /** Reserve plans of the open fund detail (ADR-0017 §14), loaded when the detail opens. */
  readonly reservePlans = signal<FundReservePlan[]>([]);
  readonly reservePlansStatus = signal<'loading' | 'error' | 'ready'>('loading');
  readonly reservePlansError = signal<string | null>(null);
  /** The plan form over the detail: `plan` null — a new plan. */
  readonly reservePlanForm = signal<{ fund: Fund; plan: FundReservePlan | null } | null>(null);
  /** The plan whose deletion is being confirmed. */
  readonly reservePlanToDelete = signal<{ fund: Fund; plan: FundReservePlan } | null>(null);

  /**
   * Accounts a plan can use: not archived accounts of not archived wallets (any currency, ADR-0012 М3), plus the edited
   * plan's own account if it is archived now (the server answers 409 — its text is shown).
   */
  readonly reservePlanAccounts = computed<ReservePlanAccountOption[]>(() => {
    const current = this.reservePlanForm()?.plan?.accountId ?? null;
    return this.wallets().flatMap((wallet) =>
      wallet.accounts
        .filter((account) => (!wallet.isArchived && !account.isArchived) || account.id === current)
        .map((account) => ({
          id: account.id,
          label: this.accountLabel(wallet.id, account.currencyId),
          currencyCode: this.currencyCode(account.currencyId),
        })),
    );
  });
  readonly isSubmitting = signal(false);
  readonly submitError = signal<string | null>(null);

  readonly rowActionsFund = signal<Fund | null>(null);
  private nextRowAction: { action: RowAction; fund: Fund } | null = null;

  /**
   * R3: accounts for automatic contributions — wallet + currency pairs of not archived accounts of not archived wallets,
   * plus the edited fund's own pair (the server answers 409 for an archived one — its text is shown).
   */
  readonly contributionAccounts = computed<FundContributionAccountOption[]>(() => {
    const own = this.formState()?.fund?.contribution ?? null;
    return this.wallets().flatMap((wallet) =>
      wallet.accounts
        .filter(
          (account) =>
            (!wallet.isArchived && !account.isArchived) || (own !== null && own.walletId === wallet.id && own.currencyId === account.currencyId),
        )
        .map((account) => ({ walletId: wallet.id, currencyId: account.currencyId, label: this.accountLabel(wallet.id, account.currencyId) })),
    );
  });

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
   * Accounts for a reserve (any currency, ADR-0012 М3: not archived accounts of not archived wallets, with their free
   * funds) or a release (the fund's allocations).
   */
  readonly allocationAccounts = computed<AllocationAccountOption[]>(() => {
    const state = this.allocationState();
    if (!state) {
      return [];
    }
    if (state.mode === 'release') {
      return state.fund.allocations.map((allocation) => ({
        id: allocation.accountId,
        walletId: allocation.walletId,
        label: this.accountLabel(allocation.walletId, allocation.amount.currencyId),
        currencyId: allocation.amount.currencyId,
        currencyCode: allocation.amount.currencyCode ?? this.currencyCode(allocation.amount.currencyId),
        available: allocation.amount.amount,
      }));
    }
    const free = new Map<string, string>();
    for (const reservation of this.reservations()) {
      for (const account of reservation.accounts ?? []) {
        free.set(account.accountId, account.free.amount);
      }
    }
    return this.wallets()
      .filter((wallet) => !wallet.isArchived)
      .flatMap((wallet) =>
        wallet.accounts
          .filter((account) => !account.isArchived)
          .map((account) => ({
            id: account.id,
            walletId: wallet.id,
            label: this.accountLabel(wallet.id, account.currencyId),
            currencyId: account.currencyId,
            currencyCode: this.currencyCode(account.currencyId),
            available: free.get(account.id) ?? account.currentBalance.amount,
          })),
      );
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
    this.subscribeReservePlanLoads();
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

  /** Opens the fund detail and loads the fund's reserve plans. */
  openDetails(fund: Fund): void {
    this.detailsFund.set(fund);
    this.detailsBudgetMonths.set([]);
    this.loadReservePlans(fund.id);
    // Critic M7: a plan item («Погашение долгов» / «Накопление на цель») may govern the month of the next occurrence of a debt or a goal.
    if (fund.nextContribution && (fund.kind === 'Debt' || fund.kind === 'Goal')) {
      this.reportingService.getFundContributions({ fundId: fund.id }).subscribe({
        next: (model) => {
          if (this.detailsFund()?.id === fund.id) {
            this.detailsBudgetMonths.set(model.planBudgetMonths ?? []);
          }
        },
        error: () => undefined,
      });
    }
  }

  /**
   * Loads of the reserve plans of the open fund: a newer load cancels the one in flight (switchMap), so a late answer
   * for an earlier fund or an earlier state (A → B → A, a reload after a save) never overwrites the newer one (R5).
   */
  private readonly reservePlansLoad$ = new Subject<string>();

  loadReservePlans(fundId: string): void {
    this.reservePlans.set([]);
    this.reservePlansStatus.set('loading');
    this.reservePlansError.set(null);
    this.reservePlansLoad$.next(fundId);
  }

  private subscribeReservePlanLoads(): void {
    this.reservePlansLoad$
      .pipe(
        switchMap((fundId) =>
          this.fundsService.listReservePlans(fundId).pipe(
            map((plans) => ({ fundId, plans, error: null as unknown })),
            catchError((error: unknown) => of({ fundId, plans: null, error })),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe(({ fundId, plans, error }) => {
        if (this.detailsFund()?.id !== fundId) {
          return;
        }
        if (plans) {
          this.reservePlans.set(plans);
          this.reservePlansStatus.set('ready');
        } else {
          this.reservePlansError.set(extractErrorMessage(error, 'Не удалось загрузить планы пополнения.'));
          this.reservePlansStatus.set('error');
        }
      });
  }

  closeReservePlanForm(): void {
    if (!this.isSubmitting()) {
      this.reservePlanForm.set(null);
      this.submitError.set(null);
    }
  }

  closeReservePlanDelete(): void {
    if (!this.isSubmitting()) {
      this.reservePlanToDelete.set(null);
      this.submitError.set(null);
    }
  }

  saveReservePlan(request: FundReservePlanRequest): void {
    const state = this.reservePlanForm();
    if (!state) {
      return;
    }
    const request$ = state.plan
      ? this.fundsService.updateReservePlan(state.fund.id, state.plan.id, request)
      : this.fundsService.createReservePlan(state.fund.id, request);
    this.submitReservePlan(request$, state.fund.id, 'Не удалось сохранить план пополнения.', () => {
      this.reservePlanForm.set(null);
      this.successMessage.set(state.plan ? 'План пополнения сохранён' : 'План пополнения добавлен');
    });
  }

  deleteReservePlan(): void {
    const state = this.reservePlanToDelete();
    if (!state) {
      return;
    }
    this.submitReservePlan(this.fundsService.deleteReservePlan(state.fund.id, state.plan.id), state.fund.id, 'Не удалось удалить план пополнения.', () => {
      this.reservePlanToDelete.set(null);
      this.successMessage.set('План пополнения удалён');
    });
  }

  /**
   * A plan write: the plans are reloaded after success, and after 404 (the plan or the fund is gone) or 409 (the fund
   * was closed or changed meanwhile); the server's text is shown in the open form.
   */
  private submitReservePlan(request$: Observable<unknown>, fundId: string, fallback: string, onSuccess: () => void): void {
    if (this.isSubmitting()) {
      return;
    }
    this.isSubmitting.set(true);
    this.submitError.set(null);
    request$.subscribe({
      next: () => {
        this.isSubmitting.set(false);
        onSuccess();
        this.loadReservePlans(fundId);
        this.contributionsRefresh.update((value) => value + 1);
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.submitError.set(extractErrorMessage(error, fallback));
        if (error instanceof HttpErrorResponse && (error.status === 404 || error.status === 409)) {
          this.loadReservePlans(fundId);
        }
      },
    });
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

  /** A contribution was executed, changed or cancelled on the «Взносы» tab: reserves and free money changed. */
  onContributionChanged(fundId: string): void {
    this.motionEvents.publishDataChange({ kind: 'reserve', entityId: fundId });
    this.successMessage.set('Взнос сохранён');
    this.loadFunds();
    this.loadReservations();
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
      case 'plan-retry':
        this.loadReservePlans(fund.id);
        return;
      case 'plan-create':
        if (fund.status === 'Active') {
          this.submitError.set(null);
          this.reservePlanForm.set({ fund, plan: null });
        }
        return;
      case 'plan-edit':
      case 'plan-delete': {
        const plan = this.reservePlans().find((item) => item.id === intent.planId);
        if (!plan) {
          return;
        }
        this.submitError.set(null);
        if (intent.type === 'plan-delete') {
          this.reservePlanToDelete.set({ fund, plan });
        } else if (fund.status === 'Active') {
          this.reservePlanForm.set({ fund, plan });
        }
        return;
      }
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
      allocations: fund.allocations.map((allocation) => ({
        accountId: allocation.accountId,
        label: this.accountLabel(allocation.walletId, allocation.amount.currencyId),
        amountText: this.money(allocation.amount),
        convertedText: this.allocationConverted(fund, allocation),
        deficitText: this.hasDeficit(allocation.deficit) ? this.money(allocation.deficit) : null,
      })),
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
      reservePlans: this.reservePlansVm(active),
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

  /** R3: deadline, strategy and the nearest contribution as the server computed them. */
  private planningVm(fund: Fund): FundDetailPlanningViewModel {
    const contribution = fund.contribution;
    const next = fund.nextContribution;
    const nextStatus = next?.status === 'PartiallyExecuted' ? ' · исполнен частично' : next?.status === 'NeedsReconciliation' ? ' · требует сверки' : '';
    return {
      coveredText: this.money(fund.covered ?? addMoney(fund.spent, fund.reserved)),
      targetDateText: fund.targetDate ? this.formatDate(fund.targetDate) : null,
      strategyText: FUND_STRATEGY_LABELS[fund.strategy ?? 'Manual'],
      scheduleText: contribution
        ? [
            `${this.accountLabel(contribution.walletId, contribution.currencyId)}${contribution.accountId ? '' : ' · счёт недоступен'}`,
            `${contribution.day}-го числа`,
            contribution.amount ? `по ${this.money(contribution.amount)}` : null,
            `с ${this.formatDate(contribution.effectiveFrom)}`,
          ]
            .filter((part) => part !== null)
            .join(', ')
        : null,
      priorityText: String(fund.priority ?? 0),
      nextContributionText: next
        ? `${this.formatDate(next.date)}${next.amount ? ` · ${this.money(next.amount)}` : ''}${nextStatus}${this.supersededText(fund.id, next.originalDate)}`
        : null,
      scheduleDeficitText: fund.scheduleDeficit && !isZeroAmount(fund.scheduleDeficit.amount) ? this.money(fund.scheduleDeficit) : null,
    };
  }

  /** Critic M7: « · по статье «Погашение долгов» плана «X»» when a plan item governs the month of the occurrence. */
  private supersededText(fundId: string, originalDate: string): string {
    const month = planBudgetMonthOf(this.detailsBudgetMonths(), fundId, originalDate);
    return month ? ` · ${planBudgetMonthLabel(month)}` : '';
  }

  private reservePlansVm(active: boolean): FundDetailReservePlansViewModel {
    return {
      status: this.reservePlansStatus(),
      errorText: this.reservePlansError(),
      canCreate: active,
      items: this.reservePlans().map((plan) => ({
        id: plan.id,
        amountText: this.money(plan.amount),
        accountLabel: this.reservePlanAccountLabel(plan),
        startDateText: this.formatDate(plan.startDate),
        frequencyText: plan.frequency === 'Monthly' ? 'ежемесячно' : 'один раз',
        endText: plan.frequency === 'Monthly' ? (plan.endDate ? `до ${this.formatDate(plan.endDate)}` : 'бессрочно') : null,
        canEdit: active,
      })),
    };
  }

  /** «Наличные · USD», « · в архиве» for an archived wallet or account; «Счёт удалён» when the account is gone. */
  reservePlanAccountLabel(plan: FundReservePlan): string {
    if (!plan.walletId) {
      return 'Счёт удалён';
    }
    const wallet = this.wallets().find((item) => item.id === plan.walletId);
    const account = wallet?.accounts.find((item) => item.id === plan.accountId);
    const label = this.accountLabel(plan.walletId, plan.amount.currencyId);
    return wallet?.isArchived || account?.isArchived ? `${label} · в архиве` : label;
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

  /** The reserve of an allocation in the fund currency, or why it is not counted. */
  allocationConverted(fund: Fund, allocation: FundAllocation): string {
    if (allocation.amount.currencyId === fund.currencyId) {
      return '—';
    }
    return allocation.convertedAmount ? this.money(allocation.convertedAmount) : 'нет курса';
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
        this.contributionsRefresh.update((value) => value + 1);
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
