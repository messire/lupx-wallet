import { OperationTypesStore } from '../../data-access/reference-data/operation-types.store';
import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { EMPTY, Observable, catchError, expand, map, of, reduce, shareReplay, switchMap } from 'rxjs';
import { Budget, BudgetExecution } from '../../data-access/budgeting/budgeting-api.models';
import { BudgetingApiService } from '../../data-access/budgeting/budgeting-api.service';
import { FundPage } from '../../data-access/funds/funds-api.models';
import { FundsApiService } from '../../data-access/funds/funds-api.service';
import { Operation } from '../../data-access/operations/operations-api.models';
import { OperationsApiService } from '../../data-access/operations/operations-api.service';
import { Currency, OperationType } from '../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../data-access/reference-data/reference-data-api.service';
import { FinancialPlan } from '../../data-access/reporting/financial-plan.models';
import {
  DebtsSummaryReport,
  FreeFunds,
  UpcomingPayments,
} from '../../data-access/reporting/reporting-api.models';
import { ReportingApiService } from '../../data-access/reporting/reporting-api.service';
import { SpendingPlansReport } from '../../data-access/spending-plans/spending-plans-api.models';
import { SpendingPlansApiService } from '../../data-access/spending-plans/spending-plans-api.service';
import { Wallet, WalletPage } from '../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../data-access/wallets/wallets-api.service';
import { formatMoney } from '@shared/money/money';
import { addDays, todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { DashboardQuery } from './dashboard-query';
import { RiskItem, buildRisks, selectRecentOperations } from './dashboard.models';

/** D07: the budgets of the current month and the execution of the one shown. */
export interface BudgetOverview {
  budgets: Budget[];
  selected: Budget;
  execution: BudgetExecution;
}

/** D09: newest active operations and the look-back window they were searched in. */
export interface RecentOperations {
  operations: Operation[];
  windowDays: number;
}

/** How many recent operations D09 shows (02-dashboard.md). */
export const RECENT_OPERATIONS_COUNT = 5;
/** Look-back windows for D09: the empty state names the window searched (GET /operations is newest first). */
export const RECENT_WINDOWS_DAYS = [7, 31, 92] as const;
/** Page limit of a list endpoint (openapi LimitParam maximum). */
const PAGE_LIMIT = 100;
/** Safety cap on pages read inside one window. */
const MAX_PAGES_PER_WINDOW = 10;

/**
 * Read facade of the dashboard (06-frontend-and-api.md "Data fetching"). Every source is loaded in parallel and
 * keeps its own state and retry — there is no shared forkJoin that fails the whole page. Per-wallet amounts come
 * from `FreeFunds.wallets` (no N+1 balance requests). Reference data (wallet names, currency codes, operation types)
 * is a best-effort lookup: when it fails, blocks still show exact amounts with generic labels.
 */
@Injectable()
export class DashboardFacade {
  private readonly reporting = inject(ReportingApiService);
  private readonly walletsApi = inject(WalletsApiService);
  private readonly budgetingApi = inject(BudgetingApiService);
  private readonly fundsApi = inject(FundsApiService);
  private readonly operationsApi = inject(OperationsApiService);
  private readonly referenceData = inject(ReferenceDataApiService);
  private readonly operationTypesStore = inject(OperationTypesStore);
  private readonly spendingPlansApi = inject(SpendingPlansApiService);

  readonly today = todayIsoDate();
  readonly currentMonth = this.today.slice(0, 7);

  // --- Lookups (best effort) ---
  private walletsLookup$: Observable<WalletPage | null> = of(null);
  readonly wallets = signal<Wallet[]>([]);
  /** False when the active wallets list could not be loaded (D06 then shows every FreeFunds wallet). */
  readonly walletsLoaded = signal(false);
  readonly currencies = signal<Currency[]>([]);
  readonly operationTypes = signal<OperationType[]>([]);

  /** Explicit budget choice of the user (D07 currency switch); null — the primary currency's budget. */
  private readonly preferredBudgetId = signal<string | null>(null);

  // --- Blocks ---
  readonly freeFunds = new DashboardQuery<FreeFunds>(() => this.reporting.getFreeFunds(), {
    errorText: 'Не удалось загрузить сводку.',
    notFoundMeansNoPrimary: true,
  });

  readonly upcoming = new DashboardQuery<UpcomingPayments>(() => this.reporting.getUpcomingPayments(30), {
    errorText: 'Не удалось загрузить ближайшие платежи.',
    isEmpty: (data) => data.items.length === 0,
    notFoundMeansNoPrimary: true,
  });

  readonly debts = new DashboardQuery<DebtsSummaryReport>(() => this.reporting.getDebtsSummary(), {
    errorText: 'Не удалось загрузить кредиты.',
    notFoundMeansNoPrimary: true,
  });

  /** D05: the financial plan of the current month with the server defaults (ADR-0017 §10, Q4). */
  readonly forecast = new DashboardQuery<FinancialPlan>(() => this.reporting.getFinancialPlan(), {
    errorText: 'Не удалось загрузить прогноз.',
    isEmpty: (plan) => plan.forecast.days.length === 0,
    notFoundMeansNoPrimary: true,
  });

  readonly budget = new DashboardQuery<BudgetOverview | null>(() => this.loadBudget(), {
    errorText: 'Не удалось загрузить бюджет месяца.',
    isEmpty: (data) => data === null,
  });

  readonly funds = new DashboardQuery<FundPage>(() => this.fundsApi.list({ limit: 3 }), {
    errorText: 'Не удалось загрузить фонды.',
    isEmpty: (page) => page.data.length === 0,
  });

  readonly recent = new DashboardQuery<RecentOperations>(() => this.loadRecentOperations(), {
    errorText: 'Не удалось загрузить последние операции.',
    isEmpty: (data) => data.operations.length === 0,
  });

  /** Spending plans (#67): the widget shows an active one; without active plans it is left out. */
  readonly spendingPlans = new DashboardQuery<SpendingPlansReport>(() => this.spendingPlansApi.getReport(), {
    errorText: 'Не удалось загрузить планы расходов.',
    isEmpty: (report) => !report.items.some((item) => item.plan.status === 'Active'),
  });

  private readonly queries = [this.freeFunds, this.upcoming, this.debts, this.forecast, this.budget, this.funds, this.recent, this.spendingPlans];

  /** D02: warnings from whichever reporting sources have answered. */
  readonly risks = computed<RiskItem[]>(() =>
    buildRisks(
      {
        freeFunds: this.freeFunds.value().data,
        upcoming: this.upcoming.value().data,
        debts: this.debts.value().data,
        forecast: this.forecast.value().data,
      },
      { money: (value) => this.formatMoneyText(value), currencyCode: (id) => this.currencyCode(id) },
    ),
  );

  /** D02 is final only when every reporting source has settled; an error means the list may be incomplete. */
  readonly risksStatus = computed<'loading' | 'complete' | 'partial' | 'no-primary'>(() => {
    const states = [this.freeFunds, this.upcoming, this.debts, this.forecast].map((query) => query.value().status);
    if (states.includes('no-primary')) {
      return 'no-primary';
    }
    if (states.includes('loading')) {
      return 'loading';
    }
    return states.includes('error') ? 'partial' : 'complete';
  });

  constructor() {
    inject(DestroyRef).onDestroy(() => this.queries.forEach((query) => query.destroy()));
  }

  /** Starts every source in parallel. */
  loadAll(): void {
    this.walletsLookup$ = this.walletsApi.list({ limit: PAGE_LIMIT }).pipe(
      catchError(() => of(null)),
      shareReplay(1),
    );
    this.loadLookups();
    this.queries.forEach((query) => query.load());
  }

  /** D07: show the budget of another currency of the same month. */
  selectBudget(budgetId: string): void {
    this.preferredBudgetId.set(budgetId);
    this.budget.load();
  }

  currencyCode(currencyId: string | null | undefined): string {
    if (!currencyId) {
      return '';
    }
    return this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
  }

  walletName(walletId: string | null | undefined): string {
    return this.wallets().find((wallet) => wallet.id === walletId)?.name ?? 'Кошелёк';
  }

  operationTypeName(operationTypeId: string | null | undefined): string | null {
    return this.operationTypes().find((type) => type.id === operationTypeId)?.name ?? null;
  }

  /** Amount with its currency code (server-provided code first, then the currencies lookup). */
  formatMoneyText(value: { amount: string; currencyId: string; currencyCode?: string }): string {
    return formatMoney(value, value.currencyCode ?? (this.currencyCode(value.currencyId) || undefined));
  }

  private loadLookups(): void {
    this.walletsLookup$.subscribe((page) => {
      this.wallets.set(page?.data ?? []);
      this.walletsLoaded.set(page !== null);
    });
    this.referenceData
      .listCurrencies({ limit: PAGE_LIMIT })
      .pipe(catchError(() => EMPTY))
      .subscribe((page) => this.currencies.set(page.data));
    this.operationTypesStore
      .page()
      .pipe(catchError(() => EMPTY))
      .subscribe((page) => this.operationTypes.set(page.data));
  }

  /**
   * Budgets of the current month; the shown one is the user's choice, else the primary wallet currency's budget
   * (the summary currency, 02-dashboard.md), else the first. Budgets of different currencies are never summed.
   */
  private loadBudget(): Observable<BudgetOverview | null> {
    return this.budgetingApi.listBudgets({ month: this.currentMonth, limit: PAGE_LIMIT }).pipe(
      switchMap((page) => {
        const budgets = page.data;
        if (budgets.length === 0) {
          return of(null);
        }
        return this.walletsLookup$.pipe(
          switchMap((walletsPage) => {
            const primaryCurrencyId = walletsPage?.data.find((wallet) => wallet.isPrimary)?.displayCurrencyId;
            const selected =
              budgets.find((budget) => budget.id === this.preferredBudgetId()) ??
              budgets.find((budget) => budget.currencyId === primaryCurrencyId) ??
              budgets[0];
            return this.budgetingApi.getExecution(selected.id).pipe(map((execution) => ({ budgets, selected, execution })));
          }),
        );
      }),
    );
  }

  /**
   * D09 without a server "latest" sort: GET /operations is ordered by date ascending, so the newest operations are
   * searched in growing date windows ending today, reading every page of a window. Transfers are not merged in.
   */
  private loadRecentOperations(): Observable<RecentOperations> {
    const searchWindow = (index: number): Observable<RecentOperations> => {
      const windowDays = RECENT_WINDOWS_DAYS[index];
      return this.readWindow(addDays(this.today, -(windowDays - 1)), this.today).pipe(
        switchMap((all) => {
          const operations = selectRecentOperations(all, RECENT_OPERATIONS_COUNT);
          const lastWindow = index === RECENT_WINDOWS_DAYS.length - 1;
          return operations.length >= RECENT_OPERATIONS_COUNT || lastWindow ? of({ operations, windowDays }) : searchWindow(index + 1);
        }),
      );
    };
    return searchWindow(0);
  }

  private readWindow(dateFrom: string, dateTo: string): Observable<Operation[]> {
    const page = (cursor: string | null) => this.operationsApi.list({ dateFrom, dateTo, limit: PAGE_LIMIT, cursor });
    return page(null).pipe(
      expand((current, index) => {
        if (!current.pagination.hasMore || !current.pagination.nextCursor) {
          return EMPTY;
        }
        if (index + 1 >= MAX_PAGES_PER_WINDOW) {
          // Newest first: the pages already read hold the latest operations, stopping early is safe.
          return EMPTY;
        }
        return page(current.pagination.nextCursor);
      }),
      reduce((all, current) => all.concat(current.data), [] as Operation[]),
    );
  }
}
