import { DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, effect, inject, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { CreateOperationRequest } from '../../../../data-access/operations/operations-api.models';
import { BusinessDateService } from '../../../../data-access/settings/business-date.service';
import { IconComponent, IconName } from '@shared/ui/icon/icon.component';
import { ToastComponent } from '@shared/ui/toast/toast.component';
import { DashboardDailyComponent } from '../../components/dashboard-daily/dashboard-daily.component';
import { DashboardQuickEntryComponent, QuickEntryWallet } from '../../components/dashboard-quick-entry/dashboard-quick-entry.component';
import { FinancialSummaryComponent } from '../../components/financial-summary/financial-summary.component';
import { buildDashboardDailyViewModel } from '../../dashboard-daily';
import { DashboardFacade } from '../../dashboard.facade';
import { formatLongDate } from '../../dashboard.models';
import { DashboardDailyIntent, DashboardDailyViewModel } from '../../view-models/dashboard-daily.view-model';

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
 * Back in the foreground on the same business date, the metrics are read again only when the last read is at least this
 * old: switching tabs back and forth does not repeat the requests.
 */
export const FOREGROUND_REFRESH_MIN_AGE_MS = 60_000;

/**
 * «Обзор» — the main page (ADR-0020 §3, R2; docs/design/v2/02-dashboard.md): total and free balance (slot
 * `dashboard.position`), the daily metrics (slot `dashboard.daily`), quick expense/income and the links to the sections that
 * hold the former blocks; no operation list (issue #137: the journal lives in «Операции»). Every amount is a server value from
 * GET /reporting/daily-finance; the page computes no financial value (ADR-0011 p.9) and reads the metrics again after
 * every write it makes. Works without plans, goals and budgets; without a primary wallet it shows the setup message only.
 *
 * The page never keeps the day it was opened on (release blocker #99): when the business date rolls over (midnight of the
 * user's zone, `BusinessDateService.today`, DST included) the metrics are read again, and so they are when
 * the tab comes back to the foreground (a new date at once, the same date only if the last read is older than
 * {@link FOREGROUND_REFRESH_MIN_AGE_MS}). A rollover in a hidden tab waits for the foreground: one read, not two. The header
 * date is the server's `asOf` of the metrics it shows; a new read cancels the one in flight, so a late answer never wins.
 */
@Component({
  selector: 'app-dashboard-page',
  standalone: true,
  imports: [RouterLink, ThemeSlotComponent, IconComponent, FinancialSummaryComponent, DashboardQuickEntryComponent, ToastComponent],
  providers: [DashboardFacade],
  templateUrl: './dashboard-page.component.html',
  styleUrl: './dashboard-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardComponent implements OnInit {
  protected readonly facade = inject(DashboardFacade);
  private readonly businessDate = inject(BusinessDateService);
  private readonly document = inject(DOCUMENT);

  /** The business date of the last read of the metrics and the instant it was started. */
  private loadedFor: string | null = null;
  private loadedAt = 0;

  /** The server's asOf of the shown metrics; before the first answer (or without one) — the business date. */
  protected readonly todayLabel = computed(() => formatLongDate(this.facade.daily.value().data?.asOf ?? this.businessDate.today()));
  protected readonly sectionLinks = DASHBOARD_SECTION_LINKS;

  // Default renderers of the block slots.
  protected readonly dailyRenderer = DashboardDailyComponent;

  /** No primary wallet: the server answers 404 — a setup state, not zeros (ADR-0020 §3). */
  readonly noPrimary = computed(() => this.facade.daily.value().status === 'no-primary');

  readonly dailyVm = computed<DashboardDailyViewModel>(() =>
    buildDashboardDailyViewModel(this.facade.daily.value(), (value) => this.facade.formatMoneyText(value)),
  );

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

  constructor() {
    effect(() => {
      const today = this.businessDate.today();
      untracked(() => this.onBusinessDate(today));
    });
    const onVisibility = (): void => {
      if (this.document.visibilityState === 'visible') {
        this.refreshIfOutdated();
      }
    };
    this.document.addEventListener('visibilitychange', onVisibility);
    inject(DestroyRef).onDestroy(() => this.document.removeEventListener('visibilitychange', onVisibility));
  }

  ngOnInit(): void {
    this.markLoaded();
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

  /** A new business date (rollover or a zone changed elsewhere): read again now, or on the foreground if the tab is hidden. */
  private onBusinessDate(today: string): void {
    if (this.loadedFor === null || this.loadedFor === today || this.document.visibilityState === 'hidden') {
      return;
    }
    this.reload();
  }

  /** Foreground: a new date — read at once; the same date — only when the last read is old enough. */
  private refreshIfOutdated(): void {
    if (this.loadedFor === null) {
      return;
    }
    if (this.loadedFor !== this.businessDate.today() || Date.now() - this.loadedAt >= FOREGROUND_REFRESH_MIN_AGE_MS) {
      this.reload();
    }
  }

  private reload(): void {
    this.markLoaded();
    this.facade.refreshForNewDay();
  }

  private markLoaded(): void {
    this.loadedFor = this.businessDate.today();
    this.loadedAt = Date.now();
  }

  onDailyAction(intent: DashboardDailyIntent): void {
    if (intent.type === 'retry') {
      this.facade.daily.load();
    }
  }
}
