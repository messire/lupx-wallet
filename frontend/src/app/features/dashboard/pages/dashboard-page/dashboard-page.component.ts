import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { CreateOperationRequest, Operation } from '../../../../data-access/operations/operations-api.models';
import { formatAmount } from '@shared/money/money';
import { IconComponent, IconName } from '@shared/ui/icon/icon.component';
import { DashboardDailyComponent } from '../../components/dashboard-daily/dashboard-daily.component';
import { DashboardQuickEntryComponent, QuickEntryWallet } from '../../components/dashboard-quick-entry/dashboard-quick-entry.component';
import { DashboardRecentComponent } from '../../components/dashboard-recent/dashboard-recent.component';
import { FinancialSummaryComponent } from '../../components/financial-summary/financial-summary.component';
import { buildDashboardDailyViewModel } from '../../dashboard-daily';
import { DashboardFacade } from '../../dashboard.facade';
import { BlockState, formatDayMonth, formatLongDate, isNegative } from '../../dashboard.models';
import { DashboardBlockViewModel } from '../../view-models/dashboard-block.view-model';
import { DashboardDailyIntent, DashboardDailyViewModel } from '../../view-models/dashboard-daily.view-model';
import { DashboardRecentIntent, DashboardRecentRowViewModel, DashboardRecentViewModel } from '../../view-models/dashboard-recent.view-model';

/** A section that now holds a former block of «Обзор» (ADR-0020 §3: moved, not deleted). */
export interface DashboardSectionLink {
  readonly id: string;
  readonly label: string;
  readonly path: string;
  readonly icon: IconName;
}

/**
 * Where the former blocks of «Обзор» live since R2: the old free-funds summary and upcoming payments — «Свободные
 * средства», the forecast chart and its minimum — «Планирование», payments by date — «Календарь», wallets, budgets,
 * spending plans (ADR-0019 §11 widget replaced), funds and loans — their sections.
 */
export const DASHBOARD_SECTION_LINKS: readonly DashboardSectionLink[] = [
  { id: 'liquidity', label: 'Свободные средства и платежи', path: '/dashboard/liquidity', icon: 'cash' },
  { id: 'forecast', label: 'Прогноз', path: '/planning', icon: 'chart' },
  { id: 'calendar', label: 'Календарь платежей', path: '/planning/calendar', icon: 'calendar' },
  { id: 'wallets', label: 'Кошельки', path: '/wallets', icon: 'wallet' },
  { id: 'budgets', label: 'Бюджеты', path: '/planning/budgets', icon: 'book' },
  { id: 'spending', label: 'Планы расходов', path: '/planning/spending', icon: 'cart' },
  { id: 'funds', label: 'Фонды', path: '/funds', icon: 'fund' },
  { id: 'loans', label: 'Кредиты', path: '/obligations/loans', icon: 'debt' },
];

/**
 * «Обзор» — the main page (ADR-0020 §3, R2; docs/design/v2/02-dashboard.md): total and free balance (slot
 * `dashboard.position`), the daily metrics (slot `dashboard.daily`), quick expense/income, the compact journal (slot
 * `dashboard.recent`) and the links to the sections that hold the former blocks. Every amount is a server value from
 * GET /reporting/daily-finance; the page computes no financial value (ADR-0011 p.9) and reads the metrics again after
 * every write it makes. Works without plans, goals and budgets; without a primary wallet it shows the setup message only.
 */
@Component({
  selector: 'app-dashboard-page',
  standalone: true,
  imports: [RouterLink, ThemeSlotComponent, IconComponent, FinancialSummaryComponent, DashboardQuickEntryComponent],
  providers: [DashboardFacade],
  templateUrl: './dashboard-page.component.html',
  styleUrl: './dashboard-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardComponent implements OnInit {
  protected readonly facade = inject(DashboardFacade);

  protected readonly todayLabel = formatLongDate(this.facade.today);
  protected readonly sectionLinks = DASHBOARD_SECTION_LINKS;

  // Default renderers of the block slots.
  protected readonly dailyRenderer = DashboardDailyComponent;
  protected readonly recentRenderer = DashboardRecentComponent;

  /** No primary wallet: the server answers 404 — a setup state, not zeros (ADR-0020 §3). */
  readonly noPrimary = computed(() => this.facade.daily.value().status === 'no-primary');

  readonly dailyVm = computed<DashboardDailyViewModel>(() =>
    buildDashboardDailyViewModel(this.facade.daily.value(), (value) => this.facade.formatMoneyText(value)),
  );

  readonly recentVm = computed<DashboardRecentViewModel>(() => {
    const state = this.facade.recent.value();
    return {
      ...this.blockState(state),
      rows: (state.data?.operations ?? []).map((operation) => this.recentRow(operation)),
      windowDays: state.data?.windowDays ?? 0,
      links: { operations: '/operations', transfers: '/operations/transfers' },
    };
  });

  /** Active wallets of the quick entry: the operation is booked in the wallet's display currency. */
  readonly quickWallets = computed<QuickEntryWallet[]>(() =>
    this.facade
      .wallets()
      .filter((wallet) => !wallet.isArchived)
      .map((wallet) => ({
        id: wallet.id,
        name: wallet.name,
        currencyId: wallet.displayCurrencyId,
        currencyCode: this.facade.currencyCode(wallet.displayCurrencyId),
        isPrimary: wallet.isPrimary,
      })),
  );

  readonly isSubmitting = signal(false);
  readonly submitError = signal<string | null>(null);
  readonly savedCount = signal(0);
  readonly successMessage = signal<string | null>(null);

  ngOnInit(): void {
    this.facade.loadAll();
  }

  createOperation(request: CreateOperationRequest): void {
    if (this.isSubmitting()) {
      return;
    }
    this.isSubmitting.set(true);
    this.submitError.set(null);
    this.successMessage.set(null);
    this.facade.createOperation(request).subscribe({
      next: () => {
        this.isSubmitting.set(false);
        this.savedCount.update((count) => count + 1);
        this.successMessage.set('Операция добавлена');
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.submitError.set(extractErrorMessage(error, 'Не удалось добавить операцию.'));
      },
    });
  }

  onDailyAction(intent: DashboardDailyIntent): void {
    if (intent.type === 'retry') {
      this.facade.daily.load();
    }
  }

  onRecentAction(intent: DashboardRecentIntent): void {
    if (intent.type === 'retry') {
      this.facade.recent.load();
    }
  }

  private blockState(state: BlockState<unknown>): DashboardBlockViewModel {
    return { status: state.status, error: state.error, stale: state.stale, hasData: state.data !== null };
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
