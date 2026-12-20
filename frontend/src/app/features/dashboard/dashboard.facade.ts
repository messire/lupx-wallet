import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { EMPTY, Observable, catchError, of, tap } from 'rxjs';
import { CreateOperationRequest, Operation } from '../../data-access/operations/operations-api.models';
import { OperationsApiService } from '../../data-access/operations/operations-api.service';
import { Currency } from '../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../data-access/reference-data/reference-data-api.service';
import { DailyFinance } from '../../data-access/reporting/daily-finance.models';
import { ReportingApiService } from '../../data-access/reporting/reporting-api.service';
import { Wallet } from '../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../data-access/wallets/wallets-api.service';
import { formatMoney } from '@shared/money/money';
import { todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { DashboardQuery } from './dashboard-query';

/** Page limit of a list endpoint (openapi LimitParam maximum). */
const PAGE_LIMIT = 100;

/**
 * Read facade of the main page (ADR-0020 §3, R2; 06-frontend-and-api.md "Data fetching"). The metrics come from one
 * server read model (GET /reporting/daily-finance); the lookups load in parallel. After a write of the page (quick entry)
 * the metrics and the wallets are read again — the page never adjusts an amount itself (ADR-0011 p.9). The main page reads
 * no operation list (issue #137: the compact journal was removed; the journal lives in «Операции»). Reference data (wallets,
 * currency codes) is a best-effort lookup: when it fails, blocks still show exact amounts.
 */
@Injectable()
export class DashboardFacade {
  private readonly reporting = inject(ReportingApiService);
  private readonly walletsApi = inject(WalletsApiService);
  private readonly operationsApi = inject(OperationsApiService);
  private readonly referenceData = inject(ReferenceDataApiService);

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

  // --- Blocks ---
  /** Balances, spending, month-end amounts and the daily limit; 404 — no primary wallet (setup, not zeros). */
  readonly daily = new DashboardQuery<DailyFinance>(() => this.reporting.getDailyFinance(), {
    errorText: 'Не удалось загрузить показатели.',
    notFoundMeansNoPrimary: true,
  });

  private readonly queries = [this.daily];

  constructor() {
    inject(DestroyRef).onDestroy(() => this.queries.forEach((query) => query.destroy()));
  }

  /** Starts every source in parallel. */
  loadAll(): void {
    this.loadLookups();
    this.queries.forEach((query) => query.load());
  }

  /** Re-reads what an operation changes: the server metrics and the wallet balances of the lookup. */
  refreshAfterWrite(): void {
    this.queries.forEach((query) => query.load());
    this.loadWallets();
  }

  /**
   * A new business date or the tab back in the foreground: the metrics are read again; the query cancels its request in
   * flight. The lookups do not depend on the date.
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
}
