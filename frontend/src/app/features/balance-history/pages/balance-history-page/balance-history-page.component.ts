import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { EMPTY, Observable, Subject, catchError, map, of, switchMap } from 'rxjs';
import { appendPage } from '@shared/pagination/cursor-page';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { formatMoney, isZeroAmount } from '@shared/money/money';
import { Currency } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { Account, Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { BalanceSnapshot, BalanceSnapshotPage } from '../../../../data-access/balance-history/balance-history-api.models';
import { BalanceHistoryApiService } from '../../../../data-access/balance-history/balance-history-api.service';
import { WalletFreeFunds } from '../../../../data-access/reporting/reporting-api.models';
import { ReportingApiService } from '../../../../data-access/reporting/reporting-api.service';
import { HttpErrorResponse } from '@angular/common/http';
import { RouterLink } from '@angular/router';
import { addDays, formatDateText, todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { BalanceHistoryPanelComponent } from '../../components/balance-history-panel/balance-history-panel.component';
import { AnalyticsBalanceHistoryIntent, AnalyticsBalanceHistoryViewModel } from '../../view-models/analytics-balance-history.view-model';
import { FieldComponent } from '@shared/ui/field/field.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { DateInputComponent } from '@shared/ui/date-input/date-input.component';

/** A `null` request cancels whatever inner request is currently in flight for that scenario (see `switchMap` below) without issuing a new HTTP call — used on wallet change. */
type BalanceDateRequest = { walletId: string; accountId: string | null; date?: string } | null;

interface BalanceDateResult {
  snapshot: BalanceSnapshot | null;
  error: string | null;
}

type HistoryMode = 'replace' | 'append';

/** Quick periods of the history (03 §3.6 «Баланс»: 7/30/90 дней и произвольный). */
export const HISTORY_PRESETS = [7, 30, 90] as const;

/** One page covers the longest preset (90 days of daily snapshots); the API maximum is 100. */
const HISTORY_PAGE_LIMIT = 100;

/** `accountId` null — the wallet history in its display currency (GET …/display-balance-history, К5). */
type HistoryRequestParams = { walletId: string; accountId: string | null; from: string; to: string; cursor?: string; mode: HistoryMode };
type HistoryRequest = HistoryRequestParams | null;

interface HistoryResult {
  mode: HistoryMode;
  page: BalanceSnapshotPage | null;
  error: string | null;
}

/** «Весь кошелёк» in the account picker: the wallet in its display currency. */
const WHOLE_WALLET = '';

/**
 * UC-18 (wallet balance as of a date), UC-20 (balance history for a period),
 * UC-23 (cascading history recalculation on retroactive edits — a background
 * backend mechanism, ADR-0003; this component just displays the already
 * recalculated result, no separate "recalculated" indicator is needed).
 *
 * Stage 2 (ADR-0012 М13, К5): by default the wallet is shown as one history in its display currency — each
 * account converted at the rate of that date (GET /wallets/{id}/display-balance-history; accounts without a rate
 * for a date are named next to it). «Счёт» narrows the balance and the history to one account in its own currency
 * (GET …/balance and …/balance-history with `accountId`).
 *
 * Race protection (plan B6/B7): both scenarios route their requests through a
 * `Subject` + `switchMap`. `switchMap` unsubscribes the previous in-flight
 * inner observable as soon as a new value arrives on the subject, so a late
 * response from a superseded request can never reach the final `subscribe`
 * and overwrite a more recent result. Selecting a different wallet pushes a
 * `null` request, which `switchMap` turns into `EMPTY` — this cancels any
 * in-flight request for that scenario without making a new HTTP call.
 */
@Component({
  selector: 'app-balance-history',
  standalone: true,
  imports: [
    RouterLink,
    ThemeSlotComponent,
    SelectComponent,
    SelectOptionDirective,
    DateInputComponent,
    ReactiveFormsModule,
    FieldComponent,
    ButtonComponent,
    BadgeComponent,
    EmptyStateComponent,
    LoadingStateComponent,
    SkeletonComponent,
    ErrorStateComponent,
  ],
  templateUrl: './balance-history-page.component.html',
  styleUrl: './balance-history-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BalanceHistoryComponent implements OnInit {
  private readonly balanceHistoryService = inject(BalanceHistoryApiService);
  private readonly walletsService = inject(WalletsApiService);
  private readonly referenceDataService = inject(ReferenceDataApiService);
  private readonly reportingService = inject(ReportingApiService);
  private readonly formBuilder = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly formatMoney = formatMoney;
  protected readonly formatDate = formatDateText;
  protected readonly presets = HISTORY_PRESETS;
  protected readonly isZero = isZeroAmount;

  /**
   * Current split of the selected wallet — fact / reserve / free from GET /reporting/free-funds (today only: the
   * reserve history is not stored, so the historical sections below show the actual balance only).
   */
  readonly walletFunds = signal<WalletFreeFunds[] | null>(null);
  readonly walletFundsLoading = signal(false);
  readonly walletFundsError = signal<string | null>(null);
  readonly walletFundsNoPrimary = signal(false);
  readonly selectedWalletFunds = computed<WalletFreeFunds | null>(
    () => this.walletFunds()?.find((item) => item.walletId === this.selectedWalletId()) ?? null,
  );

  readonly wallets = signal<Wallet[]>([]);
  readonly currencies = signal<Currency[]>([]);

  readonly walletForm = this.formBuilder.nonNullable.group({ walletId: [''] });
  private readonly selectedWalletId = signal('');

  readonly selectedWallet = computed<Wallet | null>(
    () => this.wallets().find((wallet) => wallet.id === this.selectedWalletId()) ?? null,
  );

  /** «Счёт»: the whole wallet (display currency) or one account (its currency). */
  readonly accountForm = this.formBuilder.nonNullable.group({ accountId: [WHOLE_WALLET] });
  private readonly selectedAccountId = signal(WHOLE_WALLET);

  /**
   * Start of the shown history (UC-20): the account's own date, or for the whole wallet the earliest date of its
   * accounts (an added account may start before the wallet), else the wallet's date.
   */
  readonly accountingStartDate = computed<string | null>(() => {
    const account = this.selectedAccount();
    if (account) {
      return account.accountingStartDate;
    }
    const wallet = this.selectedWallet();
    if (!wallet) {
      return null;
    }
    return [wallet.accountingStartDate, ...(wallet.accounts ?? []).map((candidate) => candidate.accountingStartDate)]
      .filter((date): date is string => !!date)
      .reduce((earliest, date) => (date < earliest ? date : earliest));
  });
  /** Accounts of the selected wallet — active first, archived ones after (their history still counts, К8). */
  readonly accounts = computed<Account[]>(() => {
    const accounts = this.selectedWallet()?.accounts ?? [];
    return [...accounts.filter((account) => !account.isArchived), ...accounts.filter((account) => account.isArchived)];
  });
  readonly selectedAccount = computed<Account | null>(
    () => this.accounts().find((account) => account.id === this.selectedAccountId()) ?? null,
  );
  /** Currency of the shown amounts: the account's, else the wallet's display currency. */
  readonly viewCurrencyId = computed(() => {
    const wallet = this.selectedWallet();
    return this.selectedAccount()?.currencyId ?? wallet?.displayCurrencyId ?? '';
  });
  /** Accounts left out of the current wallet balance for a missing rate (currency codes). */
  readonly excludedAccountCodes = computed(() => this.accountCodes(this.selectedWallet()?.excludedAccountIds ?? []));

  readonly balanceDateForm = this.formBuilder.nonNullable.group({ date: [''] });
  readonly balanceSnapshot = signal<BalanceSnapshot | null>(null);
  readonly balanceLoading = signal(false);
  readonly balanceError = signal<string | null>(null);
  private readonly balanceDateTrigger$ = new Subject<BalanceDateRequest>();
  /** Parameters of the last dispatched balance-on-date request (successful or failed) — used by `retryBalanceOnDate()` so a retry replays what was actually sent, not the current (possibly-since-edited) form value. */
  private lastBalanceDateRequest: { walletId: string; accountId: string | null; date?: string } | null = null;

  readonly rangeForm = this.formBuilder.nonNullable.group({ from: [''], to: [''] });
  readonly rangeValidationError = signal<string | null>(null);
  readonly historyLoadError = signal<string | null>(null);
  readonly historyLoading = signal(false);
  readonly history = signal<BalanceSnapshot[]>([]);
  readonly nextCursor = signal<string | null>(null);
  readonly hasMore = signal(false);
  private readonly historyTrigger$ = new Subject<HistoryRequest>();
  /** Parameters of the last dispatched history request (successful or failed, replace or append) — used by `retryHistory()` so a retry replays what was actually sent, not the current (possibly-since-edited) form value. */
  private lastHistoryRequest: HistoryRequestParams | null = null;

  /**
   * Snapshot of the period actually sent to the server (plan B5), captured at
   * request time — not read back from the form, so editing the fields after a
   * response does not change the caption already shown for that response.
   */
  readonly appliedRangeFrom = signal<string | null>(null);
  readonly appliedRangeTo = signal<string | null>(null);

  /** The preset matching the applied period (ending today), or null for a custom period. */
  readonly activePreset = computed<number | null>(() => {
    const from = this.appliedRangeFrom();
    const to = this.appliedRangeTo();
    const today = todayIsoDate();
    if (!from || to !== today) {
      return null;
    }
    return HISTORY_PRESETS.find((days) => addDays(today, -(days - 1)) === from) ?? null;
  });

  readonly historyCountLabel = computed<string | null>(() => {
    if (this.appliedRangeFrom() === null) {
      return null;
    }
    if (this.historyLoading() || this.historyLoadError()) {
      return '—';
    }
    return `Показано: ${this.history().length}`;
  });

  /** Slot `analytics.balance-history`: default renderer and its view model (null without a selected wallet). */
  readonly historyRenderer = BalanceHistoryPanelComponent;
  private readonly rangeValue = toSignal(this.rangeForm.valueChanges.pipe(map(() => this.rangeForm.getRawValue())), {
    initialValue: this.rangeForm.getRawValue(),
  });
  readonly historyVm = computed<AnalyticsBalanceHistoryViewModel | null>(() => {
    const wallet = this.selectedWallet();
    if (!wallet) {
      return null;
    }
    const account = this.selectedAccount();
    const from = this.appliedRangeFrom();
    const to = this.appliedRangeTo();
    const activePreset = this.activePreset();
    const history = this.history();
    return {
      countLabel: this.historyCountLabel(),
      presets: this.presets.map((days) => ({ days, label: `${days} дней`, active: activePreset === days })),
      range: this.rangeValue(),
      loading: this.historyLoading(),
      validationError: this.rangeValidationError(),
      period: from && to ? { fromText: this.formatDate(from), toText: this.formatDate(to), presetDays: activePreset } : null,
      loadError: this.historyLoadError(),
      chart:
        from && to
          ? {
              snapshots: history,
              from,
              to,
              currencyCode: this.currencyCode(this.viewCurrencyId()),
              accountingStartDate: this.accountingStartDate() ?? wallet.accountingStartDate,
            }
          : null,
      rows: history.map((snapshot) => ({
        date: snapshot.date,
        dateText: this.formatDate(snapshot.date),
        balanceText: this.formatMoney(snapshot.balance, this.currencyCode(snapshot.balance.currencyId)),
        negative: this.isNegative(snapshot.balance.amount),
        beforeStart: this.isBeforeAccountingStart(snapshot.date),
        noRateText: snapshot.excludedAccountIds?.length ? this.accountCodes(snapshot.excludedAccountIds).join(', ') : null,
      })),
      hasMore: this.hasMore(),
      tableLabel: 'История баланса кошелька «' + wallet.name + '»' + (account ? ', счёт ' + this.currencyCode(account.currencyId) : ''),
    };
  });

  ngOnInit(): void {
    this.loadWallets();
    this.loadCurrencies();
    this.loadWalletFunds();

    this.walletForm.controls.walletId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((walletId) => {
      this.selectedWalletId.set(walletId);
      this.accountForm.reset({ accountId: WHOLE_WALLET }, { emitEvent: false });
      this.selectedAccountId.set(WHOLE_WALLET);
      this.resetResults();
    });

    this.accountForm.controls.accountId.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((accountId) => {
      this.selectedAccountId.set(accountId);
      this.resetResults();
    });

    this.balanceDateTrigger$
      .pipe(
        switchMap((request): ReturnType<typeof this.runBalanceDateRequest> => {
          if (!request) {
            return EMPTY;
          }
          return this.runBalanceDateRequest(request);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(({ snapshot, error }) => {
        this.balanceSnapshot.set(snapshot);
        this.balanceError.set(error);
        this.balanceLoading.set(false);
      });

    this.historyTrigger$
      .pipe(
        switchMap((request): ReturnType<typeof this.runHistoryRequest> => {
          if (!request) {
            return EMPTY;
          }
          return this.runHistoryRequest(request);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => this.applyHistoryResult(result));
  }

  currencyCode(currencyId: string): string {
    return this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
  }

  /** A negative decimal string ("-0" is not negative). */
  isNegative(amount: string): boolean {
    const trimmed = amount.trim();
    return trimmed.startsWith('-') && !/^-0+(\.0+)?$/.test(trimmed);
  }

  /** Q13: balance before the accounting start (of the account, else of the wallet) is treated as 0 — used to highlight such rows. */
  isBeforeAccountingStart(date: string): boolean {
    const start = this.accountingStartDate();
    return !!start && date < start;
  }

  accountLabel(account: Account): string {
    const code = this.currencyCode(account.currencyId);
    return account.isArchived ? `Счёт ${code} (архив)` : `Счёт ${code}`;
  }

  /** Currency codes of the given accounts of the selected wallet. */
  accountCodes(accountIds: readonly string[]): string[] {
    return accountIds.map((id) => {
      const account = this.selectedWallet()?.accounts?.find((candidate) => candidate.id === id);
      return account ? this.currencyCode(account.currencyId) || 'счёт' : 'счёт';
    });
  }

  showBalanceOnDate(): void {
    const walletId = this.selectedWalletId();
    if (!walletId || this.balanceLoading()) {
      return;
    }

    this.balanceLoading.set(true);
    this.balanceError.set(null);

    const date = this.balanceDateForm.getRawValue().date || undefined;
    this.lastBalanceDateRequest = { walletId, accountId: this.selectedAccountId() || null, date };
    this.balanceDateTrigger$.next(this.lastBalanceDateRequest);
  }

  /** Retries exactly the last dispatched balance-on-date request, ignoring any form edits made since it was sent (plan B5 follow-up). */
  retryBalanceOnDate(): void {
    const request = this.lastBalanceDateRequest;
    if (!request || this.balanceLoading()) {
      return;
    }

    this.balanceLoading.set(true);
    this.balanceError.set(null);
    this.balanceDateTrigger$.next(request);
  }

  /** Quick period: the last `days` days including today, then the same request as «Показать историю». */
  applyPreset(days: number): void {
    const today = todayIsoDate();
    this.rangeForm.setValue({ from: addDays(today, -(days - 1)), to: today });
    this.showHistory();
  }

  loadWalletFunds(): void {
    this.walletFundsLoading.set(true);
    this.walletFundsError.set(null);
    this.walletFundsNoPrimary.set(false);
    this.reportingService.getFreeFunds().subscribe({
      next: (funds) => {
        this.walletFunds.set(funds.wallets);
        this.walletFundsLoading.set(false);
      },
      error: (error: unknown) => {
        this.walletFundsLoading.set(false);
        if (error instanceof HttpErrorResponse && error.status === 404) {
          this.walletFundsNoPrimary.set(true);
          return;
        }
        this.walletFundsError.set(extractErrorMessage(error, 'Не удалось загрузить резерв и свободные средства.'));
      },
    });
  }

  showHistory(): void {
    const walletId = this.selectedWalletId();
    if (!walletId || this.historyLoading()) {
      return;
    }

    const { from, to } = this.rangeForm.getRawValue();
    if (!from || !to) {
      this.rangeValidationError.set('Укажите обе даты диапазона.');
      return;
    }
    // Client-side validation of from > to — not sent to the server.
    if (from > to) {
      this.rangeValidationError.set('Дата начала диапазона не может быть позже даты окончания.');
      return;
    }

    this.rangeValidationError.set(null);
    this.historyLoadError.set(null);
    this.historyLoading.set(true);
    this.appliedRangeFrom.set(from);
    this.appliedRangeTo.set(to);

    this.lastHistoryRequest = { walletId, accountId: this.selectedAccountId() || null, from, to, mode: 'replace' };
    this.historyTrigger$.next(this.lastHistoryRequest);
  }

  loadMoreHistory(): void {
    const walletId = this.selectedWalletId();
    const cursor = this.nextCursor();
    const from = this.appliedRangeFrom();
    const to = this.appliedRangeTo();
    if (!walletId || !cursor || !from || !to || this.historyLoading()) {
      return;
    }

    // Clear a stale error from a previous "Load more" attempt, otherwise it
    // stays visible on top of the new attempt's own skeleton/result (MINOR-4).
    this.historyLoadError.set(null);
    this.historyLoading.set(true);
    this.lastHistoryRequest = { walletId, accountId: this.selectedAccountId() || null, from, to, cursor, mode: 'append' };
    this.historyTrigger$.next(this.lastHistoryRequest);
  }

  /** Retries exactly the last dispatched history request (replace or append), ignoring any form edits made since it was sent (plan B5 follow-up). */
  retryHistory(): void {
    const request = this.lastHistoryRequest;
    if (!request || this.historyLoading()) {
      return;
    }

    this.historyLoadError.set(null);
    this.historyLoading.set(true);
    this.historyTrigger$.next(request);
  }

  onHistoryAction(intent: AnalyticsBalanceHistoryIntent): void {
    switch (intent.type) {
      case 'preset':
        this.applyPreset(intent.days);
        break;
      case 'range':
        this.rangeForm.setValue({ from: intent.from, to: intent.to });
        break;
      case 'show':
        this.showHistory();
        break;
      case 'retry':
        this.retryHistory();
        break;
      case 'load-more':
        this.loadMoreHistory();
        break;
    }
  }

  private runBalanceDateRequest(request: { walletId: string; accountId: string | null; date?: string }) {
    return this.balanceHistoryService.getBalanceOnDate(request.walletId, request.date, request.accountId).pipe(
      map((snapshot): BalanceDateResult => ({ snapshot, error: null })),
      catchError((error: unknown) =>
        of<BalanceDateResult>({ snapshot: null, error: extractErrorMessage(error, 'Не удалось получить баланс на дату.') }),
      ),
    );
  }

  /** One account — its snapshots; the whole wallet — the display-currency points, read as snapshots without an account. */
  private historyPage(request: HistoryRequestParams): Observable<BalanceSnapshotPage> {
    const options = { cursor: request.cursor, limit: HISTORY_PAGE_LIMIT };
    if (request.accountId) {
      return this.balanceHistoryService.listHistory(request.walletId, request.from, request.to, { ...options, accountId: request.accountId });
    }
    return this.balanceHistoryService.listDisplayHistory(request.walletId, request.from, request.to, options).pipe(
      map(
        (page): BalanceSnapshotPage => ({
          data: page.data.map((point) => ({ walletId: request.walletId, accountId: null, ...point })),
          pagination: page.pagination,
        }),
      ),
    );
  }

  private runHistoryRequest(request: HistoryRequestParams) {
    return this.historyPage(request).pipe(
      map((page): HistoryResult => ({ mode: request.mode, page, error: null })),
      catchError((error: unknown) =>
        of<HistoryResult>({
          mode: request.mode,
          page: null,
          error: extractErrorMessage(
            error,
            request.mode === 'append' ? 'Не удалось загрузить следующую страницу.' : 'Не удалось загрузить историю баланса.',
          ),
        }),
      ),
    );
  }

  private applyHistoryResult(result: HistoryResult): void {
    this.historyLoading.set(false);

    if (result.error || !result.page) {
      if (result.mode === 'replace') {
        this.history.set([]);
        this.nextCursor.set(null);
        this.hasMore.set(false);
      }
      this.historyLoadError.set(result.error);
      return;
    }

    this.historyLoadError.set(null);

    if (result.mode === 'replace') {
      this.history.set(result.page.data);
      this.nextCursor.set(result.page.pagination.nextCursor);
      this.hasMore.set(result.page.pagination.hasMore);
    } else {
      const appended = appendPage(this.history(), result.page);
      this.history.set(appended.items);
      this.nextCursor.set(appended.nextCursor);
      this.hasMore.set(appended.hasMore);
    }
  }

  private loadWallets(): void {
    this.walletsService.list({ includeArchived: true, limit: 100 }).subscribe((page) => this.wallets.set(page.data));
  }

  private loadCurrencies(): void {
    this.referenceDataService.listCurrencies({ limit: 100 }).subscribe((page) => this.currencies.set(page.data));
  }

  private resetResults(): void {
    // Cancel any in-flight request for both scenarios before clearing state —
    // otherwise a response for the previous wallet could still land afterwards
    // and repopulate these signals with data for the wallet no longer selected.
    this.balanceDateTrigger$.next(null);
    this.historyTrigger$.next(null);

    this.balanceSnapshot.set(null);
    this.balanceLoading.set(false);
    this.balanceError.set(null);
    this.balanceDateForm.reset({ date: '' });
    this.lastBalanceDateRequest = null;

    this.rangeForm.reset({ from: '', to: '' });
    this.rangeValidationError.set(null);
    this.historyLoadError.set(null);
    this.historyLoading.set(false);
    this.history.set([]);
    this.nextCursor.set(null);
    this.hasMore.set(false);
    this.appliedRangeFrom.set(null);
    this.appliedRangeTo.set(null);
    this.lastHistoryRequest = null;
  }
}
