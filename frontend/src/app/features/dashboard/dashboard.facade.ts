import { OperationTypesStore } from '../../data-access/reference-data/operation-types.store';
import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { EMPTY, Observable, catchError, expand, of, reduce, switchMap, tap } from 'rxjs';
import { CreateOperationRequest, Operation } from '../../data-access/operations/operations-api.models';
import { OperationsApiService } from '../../data-access/operations/operations-api.service';
import { Currency, OperationType } from '../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../data-access/reference-data/reference-data-api.service';
import { DailyFinance } from '../../data-access/reporting/daily-finance.models';
import { ReportingApiService } from '../../data-access/reporting/reporting-api.service';
import { Wallet } from '../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../data-access/wallets/wallets-api.service';
import { formatMoney } from '@shared/money/money';
import { addDays, todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { DashboardQuery } from './dashboard-query';
import { selectRecentOperations } from './dashboard.models';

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
 * Read facade of the main page (ADR-0020 §3, R2; 06-frontend-and-api.md "Data fetching"). The metrics come from one
 * server read model (GET /reporting/daily-finance); the compact journal and the lookups load in parallel and keep their own
 * state and retry. After a write of the page (quick entry) the metrics and the journal are read again — the page never
 * adjusts an amount itself (ADR-0011 p.9). Reference data (wallet names, currency codes, operation types) is a best-effort
 * lookup: when it fails, blocks still show exact amounts with generic labels.
 */
@Injectable()
export class DashboardFacade {
  private readonly reporting = inject(ReportingApiService);
  private readonly walletsApi = inject(WalletsApiService);
  private readonly operationsApi = inject(OperationsApiService);
  private readonly referenceData = inject(ReferenceDataApiService);
  private readonly operationTypesStore = inject(OperationTypesStore);

  /** Business date (ADR-0020 §1) of the page. */
  /** The business date at the moment of the call: a page left open across midnight of the zone uses the new day. */
  get today(): string {
    return todayIsoDate();
  }

  // --- Lookups (best effort) ---
  readonly wallets = signal<Wallet[]>([]);
  /** False until the active wallets list is loaded (or when it failed). */
  readonly walletsLoaded = signal(false);
  readonly currencies = signal<Currency[]>([]);
  readonly operationTypes = signal<OperationType[]>([]);

  // --- Blocks ---
  /** Balances, spending, month-end amounts and the daily limit; 404 — no primary wallet (setup, not zeros). */
  readonly daily = new DashboardQuery<DailyFinance>(() => this.reporting.getDailyFinance(), {
    errorText: 'Не удалось загрузить показатели.',
    notFoundMeansNoPrimary: true,
  });

  readonly recent = new DashboardQuery<RecentOperations>(() => this.loadRecentOperations(), {
    errorText: 'Не удалось загрузить последние операции.',
    isEmpty: (data) => data.operations.length === 0,
  });

  private readonly queries = [this.daily, this.recent];

  constructor() {
    inject(DestroyRef).onDestroy(() => this.queries.forEach((query) => query.destroy()));
  }

  /** Starts every source in parallel. */
  loadAll(): void {
    this.loadLookups();
    this.queries.forEach((query) => query.load());
  }

  /** Re-reads what an operation changes: the server metrics and the journal (wallet balances in the lookup too). */
  refreshAfterWrite(): void {
    this.queries.forEach((query) => query.load());
    this.loadWallets();
  }

  /**
   * A new business date or the tab back in the foreground: the metrics and the journal (its windows end today) are read
   * again; each query cancels its request in flight. The lookups do not depend on the date.
   */
  refreshForNewDay(): void {
    this.queries.forEach((query) => query.load());
  }

  /** Quick entry: creates the operation, then refreshes the page data. */
  createOperation(request: CreateOperationRequest): Observable<Operation> {
    return this.operationsApi.create(request).pipe(tap(() => this.refreshAfterWrite()));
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
    this.loadWallets();
    this.referenceData
      .listCurrencies({ limit: PAGE_LIMIT })
      .pipe(catchError(() => EMPTY))
      .subscribe((page) => this.currencies.set(page.data));
    this.operationTypesStore
      .page()
      .pipe(catchError(() => EMPTY))
      .subscribe((page) => this.operationTypes.set(page.data));
  }

  private loadWallets(): void {
    this.walletsApi
      .list({ limit: PAGE_LIMIT })
      .pipe(catchError(() => of(null)))
      .subscribe((page) => {
        this.wallets.set(page?.data ?? []);
        this.walletsLoaded.set(page !== null);
      });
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
