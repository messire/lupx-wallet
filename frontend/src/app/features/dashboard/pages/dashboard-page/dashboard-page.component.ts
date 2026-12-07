import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { ContextMenuComponent } from '@shared/ui/context-menu/context-menu.component';
import { ContextMenuGestures } from '@shared/ui/context-menu/context-menu-gestures';
import { ContextMenuEntry, ContextMenuRequest } from '@shared/ui/context-menu/context-menu.models';
import { isWalletContextAction, walletContextMenuEntries, walletContextRoute } from '@shared/wallets/wallet-context-menu';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { Operation } from '../../../../data-access/operations/operations-api.models';
import { UpcomingPayment, WalletFreeFunds } from '../../../../data-access/reporting/reporting-api.models';
import { Money, formatAmount, isZeroAmount, ratioToPercent } from '@shared/money/money';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { CardComponent } from '@shared/ui/card/card.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardAlertsComponent } from '../../components/dashboard-alerts/dashboard-alerts.component';
import { DashboardBudgetComponent } from '../../components/dashboard-budget/dashboard-budget.component';
import { DashboardForecastComponent } from '../../components/dashboard-forecast/dashboard-forecast.component';
import { DashboardFundsComponent } from '../../components/dashboard-funds/dashboard-funds.component';
import { DashboardPaymentsComponent } from '../../components/dashboard-payments/dashboard-payments.component';
import { DashboardRecentComponent } from '../../components/dashboard-recent/dashboard-recent.component';
import { DashboardWalletsComponent } from '../../components/dashboard-wallets/dashboard-wallets.component';
import { DashboardSpendingComponent } from '../../components/dashboard-spending/dashboard-spending.component';
import { DASHBOARD_SPENDING_PLAN_KEY, buildDashboardSpendingViewModel } from '../../dashboard-spending';
import { DashboardSpendingIntent, DashboardSpendingViewModel } from '../../view-models/dashboard-spending.view-model';
import { FinancialSummaryComponent } from '../../components/financial-summary/financial-summary.component';
import { DashboardStaleNoteComponent } from '../../components/stale-note/stale-note.component';
import { DashboardFacade } from '../../dashboard.facade';
import {
  BlockState,
  forecastChartDays,
  formatDayMonth,
  formatLongDate,
  isForecastIncomplete,
  isNegative,
  isPositive,
  negativeCashPeriods,
  plural,
} from '../../dashboard.models';
import { DashboardAlertsViewModel } from '../../view-models/dashboard-alerts.view-model';
import { DashboardBlockViewModel } from '../../view-models/dashboard-block.view-model';
import { DashboardBudgetIntent, DashboardBudgetViewModel } from '../../view-models/dashboard-budget.view-model';
import { DashboardForecastIntent, DashboardForecastViewModel } from '../../view-models/dashboard-forecast.view-model';
import { DashboardFundRowViewModel, DashboardFundsIntent, DashboardFundsViewModel } from '../../view-models/dashboard-funds.view-model';
import {
  DashboardPaymentRowViewModel,
  DashboardPaymentsIntent,
  DashboardPaymentsViewModel,
} from '../../view-models/dashboard-payments.view-model';
import { DashboardRecentIntent, DashboardRecentRowViewModel, DashboardRecentViewModel } from '../../view-models/dashboard-recent.view-model';
import {
  DashboardWalletLookupRowViewModel,
  DashboardWalletRowViewModel,
  DashboardWalletsIntent,
  DashboardWalletsViewModel,
} from '../../view-models/dashboard-wallets.view-model';
import { meterWidth, percentOf } from '@shared/money/percent';

/** Wallets shown in D06 before the "Все" link. */
const WALLET_ROWS = 4;
/** Upcoming payments listed in D04 (3 keep the block level with D01 on desktop, UI v2.1). */
const PAYMENT_ROWS = 3;
/** Budget categories listed in D07. */
const BUDGET_CATEGORY_ROWS = 3;

/**
 * Dashboard "Обзор" (docs/design/v2/02-dashboard.md, blocks D01–D09). A read-only page: every block has its own
 * loading / empty / error / no-primary state and retry via {@link DashboardFacade}; all amounts are exact server
 * strings, the page computes no financial values.
 *
 * The page owns the theme slots of its blocks (ADR-0015 §4; D01 `dashboard.position` is owned by
 * FinancialSummaryComponent): it keeps the state, builds the display view models, handles their intents and places
 * each block in its grid cell (`.dash-cell--*`); the block presentation is the active theme's renderer or the default
 * one next to it in `components/`. The loans and forecast-minimum metrics (D03) are page markup, not slots.
 */
@Component({
  selector: 'app-dashboard-page',
  standalone: true,
  imports: [
    RouterLink,
    ContextMenuComponent,
    ThemeSlotComponent,
    BadgeComponent,
    CardComponent,
    ErrorStateComponent,
    IconComponent,
    LoadingStateComponent,
    SkeletonComponent,
    FinancialSummaryComponent,
    DashboardStaleNoteComponent,
  ],
  providers: [DashboardFacade],
  templateUrl: './dashboard-page.component.html',
  styleUrl: './dashboard-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardComponent implements OnInit {
  constructor() {
    inject(DestroyRef).onDestroy(() => this.walletGestures.cancel());
  }

  protected readonly facade = inject(DashboardFacade);
  private readonly router = inject(Router);

  protected readonly todayLabel = formatLongDate(this.facade.today);
  protected readonly formatDayMonth = formatDayMonth;
  protected readonly isNegative = isNegative;

  // Default renderers of the block slots (the Indigo Glass markup).
  protected readonly alertsRenderer = DashboardAlertsComponent;
  protected readonly paymentsRenderer = DashboardPaymentsComponent;
  protected readonly forecastRenderer = DashboardForecastComponent;
  protected readonly walletsRenderer = DashboardWalletsComponent;
  protected readonly budgetRenderer = DashboardBudgetComponent;
  protected readonly fundsRenderer = DashboardFundsComponent;
  protected readonly recentRenderer = DashboardRecentComponent;
  protected readonly spendingRenderer = DashboardSpendingComponent;

  // --- Page states (UI v2.1, docs/design/v2/visual-refinement-v2.1.md «Dashboard») ---

  /**
   * No primary wallet: the reporting endpoints answer 404. D01 shows the only onboarding message; the blocks that
   * depend on the primary wallet (D02–D05) are left out instead of repeating it, the independent ones stay.
   */
  readonly noPrimary = computed(() => this.facade.freeFunds.value().status === 'no-primary');

  /** D02 is a block only when it has warnings or the check is incomplete; «no warnings» is a status in the header. */
  readonly showRisks = computed(() => !this.noPrimary() && (this.facade.risks().length > 0 || this.facade.risksStatus() === 'partial'));

  // --- D02 (slot dashboard.alerts) ---
  readonly alertsVm = computed<DashboardAlertsViewModel>(() => {
    const items = this.facade.risks();
    return {
      items,
      incomplete: this.facade.risksStatus() === 'partial',
      hasDanger: items.some((risk) => risk.tone === 'danger'),
    };
  });

  // --- D04 (slot dashboard.payments) ---
  readonly paymentRows = computed<DashboardPaymentRowViewModel[]>(() => {
    const upcoming = this.facade.upcoming.value().data;
    return (upcoming?.items ?? []).slice(0, PAYMENT_ROWS).map((item, index) => ({
      key: `${item.kind}-${item.plannedTransactionId ?? item.loanId ?? ''}-${item.date}-${index}`,
      kind: item.kind === 'LoanPayment' ? 'loan' : 'planned',
      title: this.paymentTitle(item),
      date: item.date,
      dateText: formatDayMonth(item.date),
      isOverdue: item.isOverdue,
      amountText: this.money(item.amount),
    }));
  });

  readonly paymentsVm = computed<DashboardPaymentsViewModel>(() => {
    const state = this.facade.upcoming.value();
    const data = state.data;
    return {
      ...this.blockState(state),
      summary:
        data && data.items.length > 0
          ? {
              totalText: this.money(data.totalAmount),
              countText: this.count(data.items.length, ['ожидаемый платёж', 'ожидаемых платежа', 'ожидаемых платежей']),
              overdueText: isPositive(data.overdueAmount.amount) ? this.money(data.overdueAmount) : null,
              incomplete: data.missingRates.length > 0,
            }
          : null,
      rows: this.paymentRows(),
      links: { calendar: '/planning/calendar' },
    };
  });

  // --- D05 (slot dashboard.forecast): the financial plan of the current month (ADR-0017 §10) ---
  readonly forecastVm = computed<DashboardForecastViewModel>(() => {
    const state = this.facade.forecast.value();
    const data = state.data;
    const balances = data?.totals.balances;
    return {
      ...this.blockState(state),
      forecast:
        data && balances && data.forecast.days.length > 0
          ? {
              endText: this.money(balances.cashEnd),
              endNegative: isNegative(balances.cashEnd?.amount ?? ''),
              freeEndText: this.money(balances.freeEnd),
              freeEndNegative: isNegative(balances.freeEnd?.amount ?? ''),
              toText: formatDayMonth(data.to),
              minText: this.money(balances.minCash.amount),
              minNegative: isNegative(balances.minCash.amount?.amount ?? ''),
              minDateText: balances.minCash.date ? formatDayMonth(balances.minCash.date) : '',
              firstNegativeDateText: balances.firstNegativeCashDate ? formatDayMonth(balances.firstNegativeCashDate) : null,
              incomplete: isForecastIncomplete(data),
              chart: {
                days: forecastChartDays(data),
                from: data.forecast.startDate ?? data.forecast.days[0].date,
                to: data.to,
                negativePeriods: negativeCashPeriods(data.forecast.days, data.to),
                currencyCode: this.code(data.position.cash),
                minBalanceDate: balances.minCash.date,
                firstNegativeDate: balances.firstNegativeCashDate,
              },
            }
          : null,
      links: { forecast: '/planning', planning: '/planning/plans' },
    };
  });

  // --- D06 (slot dashboard.wallets) ---
  readonly walletRows = computed<DashboardWalletRowViewModel[]>(() => {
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

  /** Without a primary wallet: active wallets with their own balances from the wallets list. */
  readonly lookupWalletRows = computed<DashboardWalletLookupRowViewModel[]>(() =>
    this.facade
      .wallets()
      .slice(0, WALLET_ROWS)
      .map((wallet) => ({
        id: wallet.id,
        name: wallet.name,
        currencyCode: this.facade.currencyCode(wallet.displayCurrencyId),
        balanceText: this.money(wallet.currentBalance),
        negative: isNegative(wallet.currentBalance.amount),
      })),
  );

  /** D06 takes its content height instead of the row height when it lists one or two wallets. */
  readonly walletsFit = computed(() => (this.noPrimary() ? this.lookupWalletRows().length : this.walletRows().length) <= 2);

  readonly walletsVm = computed<DashboardWalletsViewModel>(() => {
    const rows = this.walletRows();
    const visible = rows.slice(0, WALLET_ROWS);
    return {
      ...this.blockState(this.facade.freeFunds.value()),
      rows: visible,
      moreCount: rows.length - visible.length,
      lookupRows: this.lookupWalletRows(),
      links: { wallets: '/wallets' },
    };
  });

  // --- D07 (slot dashboard.budget) ---
  readonly budgetVm = computed<DashboardBudgetViewModel>(() => {
    const state = this.facade.budget.value();
    const overview = state.data;
    let budget: DashboardBudgetViewModel['budget'] = null;
    if (overview) {
      const { execution } = overview;
      const code = this.facade.currencyCode(execution.currencyId);
      const withCode = (amount: string) => (code ? `${formatAmount(amount, code)} ${code}` : formatAmount(amount));
      const percent = percentOf(execution.totals.budgetedActual, execution.totals.limit);
      const moreCategories = Math.max(0, execution.categories.length - BUDGET_CATEGORY_ROWS);
      const excludedCount = execution.excludedOperations.length;
      budget = {
        budgetedActualText: withCode(execution.totals.budgetedActual),
        limitText: withCode(execution.totals.limit),
        remainingText: withCode(execution.totals.remaining),
        isOverspent: isNegative(execution.totals.remaining),
        unbudgetedText: withCode(execution.unbudgeted.actual),
        percent,
        width: meterWidth(percent),
        categories: execution.categories.slice(0, BUDGET_CATEGORY_ROWS).map((category) => ({
          id: category.expenseCategoryId,
          name: category.name,
          text: `${formatAmount(category.actual, code)} / ${formatAmount(category.limit, code)}`,
          isOverspent: category.isOverspent,
        })),
        moreCategoriesText: moreCategories > 0 ? this.count(moreCategories, ['категория', 'категории', 'категорий']) : null,
        excludedOperationsText: excludedCount > 0 ? this.count(excludedCount, ['операция', 'операции', 'операций']) : null,
        currencies: overview.budgets.map((item) => ({
          id: item.id,
          code: this.facade.currencyCode(item.currencyId) || 'Валюта',
          selected: item.id === overview.selected.id,
        })),
      };
    }
    return { ...this.blockState(state), budget, links: { budgets: '/planning/budgets' } };
  });

  // --- D08 (slot dashboard.funds) ---
  readonly fundRows = computed<DashboardFundRowViewModel[]>(() =>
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
        deficitText: isPositive(fund.deficit.amount) ? this.money(fund.deficit) : null,
      };
    }),
  );

  readonly fundsVm = computed<DashboardFundsViewModel>(() => {
    const state = this.facade.funds.value();
    return {
      ...this.blockState(state),
      rows: this.fundRows(),
      hasMore: state.data?.pagination.hasMore ?? false,
      links: { funds: '/funds' },
    };
  });

  // --- D09 (slot dashboard.recent) ---
  readonly recentVm = computed<DashboardRecentViewModel>(() => {
    const state = this.facade.recent.value();
    return {
      ...this.blockState(state),
      rows: (state.data?.operations ?? []).map((operation) => this.recentRow(operation)),
      windowDays: state.data?.windowDays ?? 0,
      links: { operations: '/operations', transfers: '/operations/transfers' },
    };
  });

  ngOnInit(): void {
    this.facade.loadAll();
  }

  // --- Spending plan (slot dashboard.spending, #67) ---

  /** The plan chosen in the widget, remembered across visits (a stale id falls back to the first active one). */
  private readonly spendingPlanId = signal<string | null>(readStoredSpendingPlan());

  readonly spendingVm = computed<DashboardSpendingViewModel>(() =>
    buildDashboardSpendingViewModel(this.facade.spendingPlans.value(), this.spendingPlanId(), (id) => this.facade.currencyCode(id)),
  );

  /**
   * Shown while loading, on a failure (with «Повторить») and with an active plan; left out only once the report is
   * loaded without active plans (no empty card for users without plans).
   */
  readonly showSpending = computed(() => {
    const vm = this.spendingVm();
    return vm.plan !== null || vm.status === 'loading' || vm.status === 'error';
  });

  onSpendingAction(intent: DashboardSpendingIntent): void {
    if (intent.type === 'retry') {
      this.facade.spendingPlans.load();
      return;
    }
    this.spendingPlanId.set(intent.planId);
    try {
      localStorage.setItem(DASHBOARD_SPENDING_PLAN_KEY, intent.planId);
    } catch {
      // Storage unavailable: the choice lasts for this visit.
    }
  }

  onPaymentsAction(intent: DashboardPaymentsIntent): void {
    if (intent.type === 'retry') {
      this.facade.upcoming.load();
    }
  }

  onForecastAction(intent: DashboardForecastIntent): void {
    if (intent.type === 'retry') {
      this.facade.forecast.load();
    }
  }

  onWalletsAction(intent: DashboardWalletsIntent): void {
    if (intent.type === 'retry') {
      this.facade.freeFunds.load();
      return;
    }
    const gesture = intent.gesture;
    switch (gesture.type) {
      case 'context-menu':
        this.walletGestures.contextMenu(gesture.event, gesture.key);
        break;
      case 'pointer':
        this.walletGestures.pointer(gesture.phase, gesture.event, gesture.key);
        break;
      case 'keydown':
        this.walletGestures.keydown(gesture.event, gesture.key);
        break;
    }
  }

  // --- Wallet context menu of D06 (issue #65 §2): the same menu and actions as on the «Кошельки» cards ---

  readonly walletContextMenu = signal<{ walletId: string; name: string; entries: readonly ContextMenuEntry[]; request: ContextMenuRequest } | null>(null);
  private readonly walletGestures = new ContextMenuGestures<string>('[data-wallet-id]', (walletId, request) => this.openWalletContextMenu(walletId, request));

  openWalletContextMenu(walletId: string, request: ContextMenuRequest): void {
    const wallet = this.facade.wallets().find((candidate) => candidate.id === walletId);
    const row = this.walletRows().find((candidate) => candidate.id === walletId);
    const name = wallet?.name ?? row?.name;
    if (!name) {
      return;
    }
    const state = { isArchived: wallet?.isArchived ?? false, isPrimary: wallet?.isPrimary ?? row?.isPrimary ?? false };
    this.walletContextMenu.set({ walletId, name, entries: walletContextMenuEntries(state), request });
  }

  /** Operation forms and the history open on «Операции»; «Добавить счёт»/«Архивировать» — the wallets page commands. */
  onWalletContextSelect(walletId: string, id: string): void {
    if (!isWalletContextAction(id)) {
      return;
    }
    const route = walletContextRoute(id, walletId);
    void this.router.navigate([route.path], { queryParams: route.queryParams });
  }

  onBudgetAction(intent: DashboardBudgetIntent): void {
    switch (intent.type) {
      case 'retry':
        this.facade.budget.load();
        break;
      case 'select-budget':
        this.facade.selectBudget(intent.budgetId);
        break;
    }
  }

  onFundsAction(intent: DashboardFundsIntent): void {
    if (intent.type === 'retry') {
      this.facade.funds.load();
    }
  }

  onRecentAction(intent: DashboardRecentIntent): void {
    if (intent.type === 'retry') {
      this.facade.recent.load();
    }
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

  private blockState(state: BlockState<unknown>): DashboardBlockViewModel {
    return { status: state.status, error: state.error, stale: state.stale, hasData: state.data !== null };
  }

  private paymentTitle(item: UpcomingPayment): string {
    if (item.kind === 'LoanPayment') {
      return [item.loanName, item.creditorName].filter(Boolean).join(' · ') || 'Платёж по кредиту';
    }
    return this.facade.operationTypeName(item.operationTypeId) ?? 'Плановый расход';
  }

  private walletRow(wallet: WalletFreeFunds, excludedReason: string | null): DashboardWalletRowViewModel {
    return {
      id: wallet.walletId,
      name: this.facade.walletName(wallet.walletId),
      currencyCode: this.code(wallet.balance),
      balanceText: this.money(wallet.balance),
      negative: isNegative(wallet.balance.amount),
      freeText: isZeroAmount(wallet.reserved.amount) ? null : this.money(wallet.free),
      isPrimary: wallet.isPrimary,
      includeInTotal: wallet.includeInTotal,
      excludedReason,
      hasExcludedAccounts: !excludedReason && (wallet.excludedAccountIds ?? []).length > 0,
    };
  }

  private recentRow(operation: Operation): DashboardRecentRowViewModel {
    const code = this.facade.currencyCode(operation.amount.currencyId);
    const amount = code ? `${formatAmount(operation.amount.amount, code)} ${code}` : formatAmount(operation.amount.amount);
    const kind = operation.kind;
    const negativeAmount = isNegative(operation.amount.amount);
    const meta = `${formatDayMonth(operation.operationDate)} · ${this.facade.walletName(operation.walletId)}`;
    if (kind === 'StatedBalanceCorrection') {
      return {
        id: operation.id,
        title: negativeAmount ? 'Неизвестные траты' : 'Неизвестные доходы',
        meta,
        amountText: negativeAmount ? `−${amount.slice(1)}` : `+${amount}`,
        tone: negativeAmount ? 'negative' : 'positive',
      };
    }
    const title = this.facade.operationTypeName(operation.operationTypeId) ?? 'Операция';
    if (kind === 'Income') {
      return { id: operation.id, title, meta, amountText: `+${amount}`, tone: 'positive' };
    }
    if (kind === 'Expense') {
      return { id: operation.id, title, meta, amountText: `−${amount}`, tone: 'negative' };
    }
    return { id: operation.id, title, meta, amountText: amount, tone: negativeAmount ? 'negative' : 'neutral' };
  }
}

function readStoredSpendingPlan(): string | null {
  try {
    return localStorage.getItem(DASHBOARD_SPENDING_PLAN_KEY);
  } catch {
    return null;
  }
}
