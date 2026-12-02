import { ChangeDetectionStrategy, Component, OnInit, computed, inject } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { Operation } from '../../../../data-access/operations/operations-api.models';
import { UpcomingPayment, WalletFreeFunds } from '../../../../data-access/reporting/reporting-api.models';
import { Money, formatAmount, isZeroAmount, ratioToPercent } from '@shared/money/money';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { CardComponent } from '@shared/ui/card/card.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardProgressComponent } from '../../components/progress-bar/progress-bar.component';
import { FinancialSummaryComponent } from '../../components/financial-summary/financial-summary.component';
import { ForecastStepChartComponent } from '../../components/forecast-step-chart/forecast-step-chart.component';
import { DashboardFacade } from '../../dashboard.facade';
import {
  formatDayMonth,
  formatLongDate,
  isNegative,
  isPositive,
  plural,
} from '../../dashboard.models';
import { meterWidth, percentOf } from '@shared/money/percent';

/** Wallets shown in D06 before the "Все" link. */
const WALLET_ROWS = 4;
/** Upcoming payments listed in D04 (3 keep the block level with D01 on desktop, UI v2.1). */
const PAYMENT_ROWS = 3;
/** Budget categories listed in D07. */
const BUDGET_CATEGORY_ROWS = 3;

interface WalletRow {
  id: string;
  name: string;
  currencyCode: string;
  balance: string;
  negative: boolean;
  free: string | null;
  isPrimary: boolean;
  includeInTotal: boolean;
  excludedReason: string | null;
  /** Some accounts of the wallet have no rate to its display currency and are not in its amounts (ADR-0012). */
  hasExcludedAccounts: boolean;
}

interface PaymentRow {
  key: string;
  title: string;
  date: string;
  isOverdue: boolean;
  amount: string;
  isLoan: boolean;
}

interface RecentRow {
  id: string;
  title: string;
  meta: string;
  amount: string;
  tone: 'positive' | 'negative' | 'neutral';
}

/**
 * Dashboard "Обзор" (docs/design/v2/02-dashboard.md, blocks D01–D09). A read-only page: every block has its own
 * loading / empty / error / no-primary state and retry via {@link DashboardFacade}; all amounts are exact server
 * strings, the page computes no financial values.
 */
@Component({
  selector: 'app-dashboard-page',
  standalone: true,
  imports: [
    NgTemplateOutlet,
    RouterLink,
    BadgeComponent,
    CardComponent,
    EmptyStateComponent,
    ErrorStateComponent,
    IconComponent,
    LoadingStateComponent,
    SkeletonComponent,
    ForecastStepChartComponent,
    DashboardProgressComponent,
    FinancialSummaryComponent,
  ],
  providers: [DashboardFacade],
  templateUrl: './dashboard-page.component.html',
  styleUrl: './dashboard-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardComponent implements OnInit {
  protected readonly facade = inject(DashboardFacade);

  protected readonly todayLabel = formatLongDate(this.facade.today);
  protected readonly formatDayMonth = formatDayMonth;
  protected readonly isNegative = isNegative;
  protected readonly isPositive = isPositive;

  // Retry callbacks for the shared stale-data note template.
  protected readonly retryDebts = () => this.facade.debts.load();
  protected readonly retryForecast = () => this.facade.forecast.load();
  protected readonly retryUpcoming = () => this.facade.upcoming.load();
  protected readonly retryBudget = () => this.facade.budget.load();
  protected readonly retryFunds = () => this.facade.funds.load();
  protected readonly retryRecent = () => this.facade.recent.load();

  // --- Page states (UI v2.1, docs/design/v2/visual-refinement-v2.1.md «Dashboard») ---

  /**
   * No primary wallet: the reporting endpoints answer 404. D01 shows the only onboarding message; the blocks that
   * depend on the primary wallet (D02–D05) are left out instead of repeating it, the independent ones stay.
   */
  readonly noPrimary = computed(() => this.facade.freeFunds.value().status === 'no-primary');

  /** D02 is a block only when it has warnings or the check is incomplete; «no warnings» is a status in the header. */
  readonly showRisks = computed(() => !this.noPrimary() && (this.facade.risks().length > 0 || this.facade.risksStatus() === 'partial'));

  readonly hasDangerRisk = computed(() => this.facade.risks().some((risk) => risk.tone === 'danger'));

  // --- D04 ---
  readonly paymentRows = computed<PaymentRow[]>(() => {
    const upcoming = this.facade.upcoming.value().data;
    return (upcoming?.items ?? []).slice(0, PAYMENT_ROWS).map((item, index) => ({
      key: `${item.kind}-${item.plannedTransactionId ?? item.loanId ?? ''}-${item.date}-${index}`,
      title: this.paymentTitle(item),
      date: item.date,
      isOverdue: item.isOverdue,
      amount: this.money(item.amount),
      isLoan: item.kind === 'LoanPayment',
    }));
  });

  readonly paymentsCount = computed(() => this.facade.upcoming.value().data?.items.length ?? 0);

  // --- D06 ---
  readonly walletRows = computed<WalletRow[]>(() => {
    const funds = this.facade.freeFunds.value().data;
    if (!funds) {
      return [];
    }
    const activeIds = new Set(this.facade.wallets().map((wallet) => wallet.id));
    const excluded = new Map(funds.excludedWallets.map((wallet) => [wallet.walletId, wallet.reason]));
    return funds.wallets
      .filter((wallet) => !this.facade.walletsLoaded() || activeIds.has(wallet.walletId))
      .map((wallet) => this.walletRow(wallet, excluded.get(wallet.walletId) ?? null));
  });

  readonly visibleWalletRows = computed(() => this.walletRows().slice(0, WALLET_ROWS));

  /** Without a primary wallet: active wallets with their own balances from the wallets list. */
  readonly lookupWalletRows = computed(() =>
    this.facade
      .wallets()
      .slice(0, WALLET_ROWS)
      .map((wallet) => ({
        id: wallet.id,
        name: wallet.name,
        currencyCode: this.facade.currencyCode(wallet.currencyId),
        balance: this.money(wallet.currentBalance),
        negative: isNegative(wallet.currentBalance.amount),
      })),
  );

  /** D06 takes its content height instead of the row height when it lists one or two wallets. */
  readonly walletsFit = computed(() => (this.noPrimary() ? this.lookupWalletRows().length : this.walletRows().length) <= 2);

  // --- D07 ---
  readonly budgetView = computed(() => {
    const overview = this.facade.budget.value().data;
    if (!overview) {
      return null;
    }
    const { execution } = overview;
    const code = this.facade.currencyCode(execution.currencyId);
    const withCode = (amount: string) => (code ? `${formatAmount(amount, code)} ${code}` : formatAmount(amount));
    const percent = percentOf(execution.totals.budgetedActual, execution.totals.limit);
    return {
      code,
      budgetedActual: withCode(execution.totals.budgetedActual),
      limit: withCode(execution.totals.limit),
      remaining: withCode(execution.totals.remaining),
      isOverspent: isNegative(execution.totals.remaining),
      unbudgeted: withCode(execution.unbudgeted.actual),
      percent,
      width: meterWidth(percent),
      categories: execution.categories.slice(0, BUDGET_CATEGORY_ROWS).map((category) => ({
        id: category.expenseCategoryId,
        name: category.name,
        text: `${formatAmount(category.actual, code)} / ${formatAmount(category.limit, code)}`,
        isOverspent: category.isOverspent,
      })),
      moreCategories: Math.max(0, execution.categories.length - BUDGET_CATEGORY_ROWS),
      excludedCount: execution.excludedOperations.length,
      currencies: overview.budgets.map((budget) => ({
        id: budget.id,
        code: this.facade.currencyCode(budget.currencyId) || 'Валюта',
        selected: budget.id === overview.selected.id,
      })),
    };
  });

  // --- D08 ---
  readonly fundRows = computed(() =>
    (this.facade.funds.value().data?.data ?? []).map((fund) => {
      const percent = ratioToPercent(fund.progress);
      return {
        id: fund.id,
        name: fund.name,
        // Since ADR-0010 В13 a fund is a goal or a debt. The percent is the coverage by expenses and reserve, so the text
        // shows the reserve and what is still to reserve; spent and what is left of the goal only once something was spent.
        text: [
          `отложено ${this.money(fund.reserved)} · ещё отложить ${this.money(fund.toReserve)}`,
          ...(isZeroAmount(fund.spent.amount) ? [] : [`потрачено ${this.money(fund.spent)} · осталось до цели ${this.money(fund.remaining)}`]),
        ].join(' · '),
        isReached: fund.isReached,
        percent,
        width: meterWidth(percent),
        deficit: isPositive(fund.deficit.amount) ? this.money(fund.deficit) : null,
      };
    }),
  );

  readonly hasMoreFunds = computed(() => this.facade.funds.value().data?.pagination.hasMore ?? false);

  // --- D09 ---
  readonly recentRows = computed<RecentRow[]>(() => (this.facade.recent.value().data?.operations ?? []).map((operation) => this.recentRow(operation)));

  ngOnInit(): void {
    this.facade.loadAll();
  }

  money(value: Money | null | undefined): string {
    return value ? this.facade.formatMoneyText(value) : '—';
  }

  code(value: Money): string {
    return value.currencyCode ?? this.facade.currencyCode(value.currencyId);
  }

  count(value: number, forms: readonly [string, string, string]): string {
    return `${value} ${plural(value, forms)}`;
  }

  private paymentTitle(item: UpcomingPayment): string {
    if (item.kind === 'LoanPayment') {
      return [item.loanName, item.creditorName].filter(Boolean).join(' · ') || 'Платёж по кредиту';
    }
    return this.facade.operationTypeName(item.operationTypeId) ?? 'Плановый расход';
  }

  private walletRow(wallet: WalletFreeFunds, excludedReason: string | null): WalletRow {
    return {
      id: wallet.walletId,
      name: this.facade.walletName(wallet.walletId),
      currencyCode: this.code(wallet.balance),
      balance: this.money(wallet.balance),
      negative: isNegative(wallet.balance.amount),
      free: isZeroAmount(wallet.reserved.amount) ? null : this.money(wallet.free),
      isPrimary: wallet.isPrimary,
      includeInTotal: wallet.includeInTotal,
      excludedReason,
      hasExcludedAccounts: !excludedReason && (wallet.excludedAccountIds ?? []).length > 0,
    };
  }

  private recentRow(operation: Operation): RecentRow {
    const code = this.facade.walletCurrencyCode(operation.walletId);
    const amount = code ? `${formatAmount(operation.amount.amount, code)} ${code}` : formatAmount(operation.amount.amount);
    const kind = this.facade.behaviorKindCode(operation.operationTypeId);
    const negativeAmount = isNegative(operation.amount.amount);
    const meta = `${formatDayMonth(operation.operationDate)} · ${this.facade.walletName(operation.walletId)}`;
    if (operation.isCorrection) {
      return {
        id: operation.id,
        title: negativeAmount ? 'Неизвестные траты' : 'Неизвестные доходы',
        meta,
        amount: negativeAmount ? `−${amount.slice(1)}` : `+${amount}`,
        tone: negativeAmount ? 'negative' : 'positive',
      };
    }
    const title = this.facade.operationTypeName(operation.operationTypeId) ?? 'Операция';
    if (kind === 'Income') {
      return { id: operation.id, title, meta, amount: `+${amount}`, tone: 'positive' };
    }
    if (kind === 'Expense') {
      return { id: operation.id, title, meta, amount: `−${amount}`, tone: 'negative' };
    }
    return { id: operation.id, title, meta, amount, tone: negativeAmount ? 'negative' : 'neutral' };
  }
}
