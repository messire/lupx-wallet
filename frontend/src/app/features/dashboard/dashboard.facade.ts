import { DestroyRef, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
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
import { defaultPositionCurrency } from './dashboard-position-currency';
import { DashboardPositionCurrencyCode } from './view-models/dashboard-position.view-model';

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

  // --- #138: the card «Финансовое положение» in USD / EUR / RSD (only the card; `daily` stays the report) ---
  /** The last successful report (a reference: changes only with a new answer, not with the loading flags). */
  private readonly dailyData = computed(() => this.daily.value().data);
  /** Code of the report currency (display currency of the primary wallet); '' — unknown yet or the lookup failed. */
  readonly reportCurrencyCode = computed(() => this.currencyCode(this.dailyData()?.currencyId));
  private readonly positionChoice = signal<DashboardPositionCurrencyCode | null>(null);
  /** The selected currency of the card: the user's choice, otherwise the report currency when in the list, otherwise USD. */
  readonly positionCurrency = computed(() => this.positionChoice() ?? defaultPositionCurrency(this.reportCurrencyCode()));
  /** The card reads its own report in {@link positionCurrency} (the report currency is known and is another one). */
  readonly positionConverts = computed(() => this.reportCurrencyCode() !== '' && this.positionCurrency() !== this.reportCurrencyCode());
  /** Id of {@link positionCurrency} in the currencies lookup; null — not there. */
  readonly positionCurrencyId = computed(() => this.currencies().find((currency) => currency.code === this.positionCurrency())?.id ?? null);
  /**
   * GET /reporting/daily-finance?currencyId= of the card while {@link positionConverts}: a separate query, so `daily` (the
   * daily limit and the other blocks) is never replaced by the card's numbers. A new currency resets it (no old numbers with
   * the new code) and cancels the request in flight (the last click wins).
   */
  readonly positionReport = new DashboardQuery<DailyFinance>(() => this.reporting.getDailyFinance(this.positionRequestedId ?? undefined), {
    errorText: 'Не удалось загрузить показатели в выбранной валюте.',
    notFoundMeansNoPrimary: true,
  });
  private positionRequestedId: string | null = null;

  constructor() {
    inject(DestroyRef).onDestroy(() => [...this.queries, this.positionReport].forEach((query) => query.destroy()));
    // The card's report follows the selected currency and every new answer of the report (a write, a new day, a retry).
    effect(() => {
      this.dailyData();
      const currencyId = this.positionConverts() ? this.positionCurrencyId() : null;
      untracked(() => this.loadPositionReport(currencyId));
    });
  }

  /** #138: the switch of the card. */
  selectPositionCurrency(code: DashboardPositionCurrencyCode): void {
    this.positionChoice.set(code);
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

  private loadPositionReport(currencyId: string | null): void {
    if (currencyId === null) {
      this.positionRequestedId = null;
      this.positionReport.reset();
      return;
    }
    if (currencyId !== this.positionRequestedId) {
      this.positionRequestedId = currencyId;
      this.positionReport.reset();
    }
    this.positionReport.load();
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
