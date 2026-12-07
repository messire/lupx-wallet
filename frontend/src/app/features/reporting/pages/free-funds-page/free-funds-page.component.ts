import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormControl } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { PlannedTransaction } from '../../../../data-access/planning/planning-api.models';
import { PlanningApiService } from '../../../../data-access/planning/planning-api.service';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import {
  AccountFreeFunds,
  ExcludedAccount,
  FreeFunds,
  UpcomingPayment,
  UpcomingPayments,
  WalletFreeFunds,
} from '../../../../data-access/reporting/reporting-api.models';
import { ReportingApiService } from '../../../../data-access/reporting/reporting-api.service';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { Money, formatMoney, isZeroAmount } from '@shared/money/money';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { LiquidityPaymentsComponent } from '../../components/liquidity-payments/liquidity-payments.component';
import { LiquidityWalletsComponent } from '../../components/liquidity-wallets/liquidity-wallets.component';
import { UPCOMING_DAY_OPTIONS, UPCOMING_KIND_LABELS, isNegativeAmount, partiallyExcludedAccounts, rateLabel } from '../../reporting.models';
import {
  LiquidityPaymentsIntent,
  LiquidityPaymentsStatus,
  LiquidityPaymentsViewModel,
} from '../../view-models/liquidity-payments.view-model';
import { LiquidityAmountsViewModel, LiquidityWalletsViewModel } from '../../view-models/liquidity-wallets.view-model';

/**
 * Free funds (#12, ADR-0010 §7, В9): actual / reserved / free / deficit in the primary wallet currency, per-wallet
 * breakdown, and the upcoming payments as a separate list — they are NOT subtracted from free funds.
 * Stage 2 (ADR-0012): a wallet's amounts are in its display currency, a wallet of several accounts shows them below
 * (in the account currency); accounts without a rate are named and not counted.
 */
@Component({
  selector: 'app-free-funds',
  standalone: true,
  imports: [RouterLink, IconComponent, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent, ThemeSlotComponent],
  templateUrl: './free-funds-page.component.html',
  styleUrl: './free-funds-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FreeFundsComponent implements OnInit {
  private readonly reportingService = inject(ReportingApiService);
  private readonly walletsService = inject(WalletsApiService);
  private readonly referenceDataService = inject(ReferenceDataApiService);
  private readonly operationTypesStore = inject(OperationTypesStore);
  private readonly planningService = inject(PlanningApiService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly formatDate = formatDateText;
  protected readonly kindLabels = UPCOMING_KIND_LABELS;
  protected readonly dayOptions = UPCOMING_DAY_OPTIONS;
  protected readonly isNegative = isNegativeAmount;
  protected readonly isZero = isZeroAmount;

  private readonly wallets = signal<Wallet[]>([]);
  private readonly currencies = signal<Currency[]>([]);
  private readonly operationTypes = signal<OperationType[]>([]);
  private readonly plans = signal<PlannedTransaction[]>([]);

  readonly freeFunds = signal<FreeFunds | null>(null);
  readonly freeFundsLoading = signal(false);
  readonly freeFundsError = signal<string | null>(null);
  readonly noPrimaryWallet = signal(false);

  readonly daysControl = new FormControl('30', { nonNullable: true });
  readonly upcoming = signal<UpcomingPayments | null>(null);
  readonly upcomingLoading = signal(false);
  readonly upcomingError = signal<string | null>(null);

  readonly hasDeficit = computed(() => {
    const funds = this.freeFunds();
    return !!funds && !isZeroAmount(funds.deficitAmount.amount);
  });

  /** Accounts excluded for a missing rate whose wallet still counts (a wholly excluded wallet is listed once). */
  readonly excludedAccounts = computed<ExcludedAccount[]>(() => {
    const funds = this.freeFunds();
    return funds ? partiallyExcludedAccounts(funds.excludedWallets, funds.excludedAccounts) : [];
  });

  readonly overdueCount = computed(() => this.upcoming()?.items.filter((item) => item.isOverdue).length ?? 0);

  /** Slots `liquidity.wallets` and `liquidity.payments`: default renderers and their view models. */
  readonly walletsRenderer = LiquidityWalletsComponent;
  readonly paymentsRenderer = LiquidityPaymentsComponent;
  private readonly selectedDays = toSignal(this.daysControl.valueChanges, { initialValue: this.daysControl.value });

  readonly walletsVm = computed<LiquidityWalletsViewModel | null>(() => {
    const funds = this.freeFunds();
    if (!funds) {
      return null;
    }
    return {
      wallets: funds.wallets.map((wallet) => ({
        walletId: wallet.walletId,
        name: this.walletName(wallet.walletId),
        link: { path: '/wallets', query: { wallet: wallet.walletId } },
        primary: wallet.isPrimary,
        includeInTotal: wallet.includeInTotal,
        ...this.amounts(wallet),
        accounts: this.walletAccounts(wallet).map((account) => ({
          accountId: account.accountId,
          label: `Счёт ${this.currencyCode(account.currencyId)}`,
          archived: account.isArchived,
          excluded: this.isAccountExcluded(wallet, account),
          ...this.amounts(account),
        })),
      })),
      ratesAsOfText: this.formatDate(funds.ratesAsOfDate),
      rateSource: funds.rateSource,
      rates: funds.rates.map((rate) => ({ fromCurrencyId: rate.fromCurrencyId, text: this.rate(rate) })),
    };
  });

  readonly paymentsVm = computed<LiquidityPaymentsViewModel>(() => {
    const payments = this.upcoming();
    let status: LiquidityPaymentsStatus = 'unavailable';
    if (this.upcomingLoading() && !payments) {
      status = 'loading';
    } else if (this.upcomingError()) {
      status = 'error';
    } else if (payments) {
      status = 'ready';
    }
    const overdueCount = this.overdueCount();
    return {
      days: { options: this.dayOptions.map((days) => ({ value: days, label: days + ' дней' })), selected: this.selectedDays() },
      status,
      error: this.upcomingError(),
      stale: status === 'ready' && this.upcomingLoading(),
      data:
        status === 'ready' && payments
          ? {
              toText: this.formatDate(payments.to),
              totalText: this.money(payments.totalAmount),
              overdue: overdueCount > 0 ? { count: overdueCount, text: this.money(payments.overdueAmount) } : null,
              items: payments.items.map((item) => {
                const link = this.paymentLink(item);
                const movedFrom = this.movedFrom(item);
                const converted = item.convertedAmount;
                return {
                  key: item.kind + (item.plannedTransactionId ?? item.loanId) + item.date + (item.occurrenceDate ?? ''),
                  dateText: this.formatDate(item.date),
                  title: this.paymentTitle(item),
                  link,
                  kindLabel: this.kindLabels[item.kind],
                  movedFromText: movedFrom ? this.formatDate(movedFrom) : null,
                  walletName: item.walletId ? this.walletName(item.walletId) : null,
                  overdue: item.isOverdue,
                  amountText: this.money(item.amount),
                  convertedText: converted && converted.currencyId !== item.amount.currencyId ? this.money(converted) : null,
                  noRate: !converted,
                };
              }),
              missingRates: payments.missingRates.map((missing) => ({
                currencyId: missing.currencyId,
                text: `${missing.reason} Позиций: ${missing.itemCount}.`,
              })),
            }
          : null,
    };
  });

  ngOnInit(): void {
    this.loadLookups();
    this.loadFreeFunds();
    this.loadUpcoming();
    this.daysControl.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => this.loadUpcoming());
  }

  loadFreeFunds(): void {
    this.freeFundsLoading.set(true);
    this.freeFundsError.set(null);
    this.noPrimaryWallet.set(false);
    this.reportingService.getFreeFunds().subscribe({
      next: (funds) => {
        this.freeFunds.set(funds);
        this.freeFundsLoading.set(false);
      },
      error: (error: unknown) => {
        this.freeFunds.set(null);
        this.freeFundsLoading.set(false);
        if (error instanceof HttpErrorResponse && error.status === 404) {
          this.noPrimaryWallet.set(true);
          return;
        }
        this.freeFundsError.set(extractErrorMessage(error, 'Не удалось загрузить свободные средства.'));
      },
    });
  }

  loadUpcoming(): void {
    this.upcomingLoading.set(true);
    this.upcomingError.set(null);
    this.reportingService.getUpcomingPayments(Number(this.daysControl.value)).subscribe({
      next: (payments) => {
        this.upcoming.set(payments);
        this.upcomingLoading.set(false);
      },
      error: (error: unknown) => {
        this.upcoming.set(null);
        this.upcomingLoading.set(false);
        // Without a primary wallet the free-funds block already explains it.
        if (error instanceof HttpErrorResponse && error.status === 404) {
          return;
        }
        this.upcomingError.set(extractErrorMessage(error, 'Не удалось загрузить ближайшие платежи.'));
      },
    });
  }

  money(value: Money | null | undefined): string {
    return value ? formatMoney(value, value.currencyCode ?? this.currencyCode(value.currencyId)) : '—';
  }

  currencyCode(currencyId: string): string {
    return this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
  }

  /** Account rows under a wallet: only when it has several accounts (a single account repeats the wallet row). */
  walletAccounts(wallet: WalletFreeFunds): AccountFreeFunds[] {
    const accounts = wallet.accounts ?? [];
    return accounts.length > 1 ? accounts : [];
  }

  isAccountExcluded(wallet: WalletFreeFunds, account: AccountFreeFunds): boolean {
    return (wallet.excludedAccountIds ?? []).includes(account.accountId);
  }

  walletName(walletId: string | null | undefined): string {
    if (!walletId) {
      return '';
    }
    return this.wallets().find((wallet) => wallet.id === walletId)?.name ?? 'Кошелёк';
  }

  rate(rate: FreeFunds['rates'][number]): string {
    return rateLabel(rate, (id) => this.currencyCode(id));
  }

  /** «Аренда» (plan description or operation type) or «Ипотека · Сбербанк» for a loan payment. */
  paymentTitle(item: UpcomingPayment): string {
    if (item.kind === 'LoanPayment') {
      return [item.loanName, item.creditorName].filter(Boolean).join(' · ') || this.kindLabels.LoanPayment;
    }
    const plan = this.plans().find((candidate) => candidate.id === item.plannedTransactionId);
    const typeName = this.operationTypes().find((type) => type.id === item.operationTypeId)?.name;
    return plan?.description?.trim() || typeName || this.kindLabels.PlannedExpense;
  }

  /** Drill-down: the loan detail for a loan payment, the plan detail for a planned expense. */
  paymentLink(item: UpcomingPayment): { path: string; query: Record<string, string> } {
    if (item.kind === 'LoanPayment') {
      return { path: '/obligations/loans', query: item.loanId ? { loanId: item.loanId } : {} };
    }
    return item.plannedTransactionId
      ? { path: '/planning/plans', query: { planId: item.plannedTransactionId } }
      : { path: '/planning/calendar', query: {} };
  }

  movedFrom(item: UpcomingPayment): string | null {
    return item.kind === 'PlannedExpense' && item.occurrenceDate && item.occurrenceDate !== item.date ? item.occurrenceDate : null;
  }

  onPaymentsAction(intent: LiquidityPaymentsIntent): void {
    if (intent.type === 'days') {
      this.daysControl.setValue(intent.days);
    } else {
      this.loadUpcoming();
    }
  }

  private amounts(value: WalletFreeFunds | AccountFreeFunds): LiquidityAmountsViewModel {
    return {
      balance: { text: this.money(value.balance), negative: this.isNegative(value.balance.amount) },
      reservedText: this.money(value.reserved),
      free: { text: this.money(value.free), negative: this.isNegative(value.free.amount) },
      deficit: { text: this.money(value.deficit), warning: !this.isZero(value.deficit.amount) },
    };
  }

  private loadLookups(): void {
    forkJoin({
      wallets: this.walletsService.list({ includeArchived: true, limit: 100 }),
      currencies: this.referenceDataService.listCurrencies({ limit: 100 }),
      types: this.operationTypesStore.page(),
      plans: this.planningService.list({ limit: 100 }),
    }).subscribe({
      next: ({ wallets, currencies, types, plans }) => {
        this.wallets.set(wallets.data);
        this.currencies.set(currencies.data);
        this.operationTypes.set(types.data);
        this.plans.set(plans.data);
      },
      // Names fall back to generic labels; the amounts are still correct.
      error: () => undefined,
    });
  }
}
