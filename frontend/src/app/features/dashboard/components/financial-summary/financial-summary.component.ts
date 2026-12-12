import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { formatAmount } from '@shared/money/money';
import { DashboardFacade } from '../../dashboard.facade';
import { buildComposition, formatDayMonth, isNegative } from '../../dashboard.models';
import { DashboardPositionIntent, DashboardPositionViewModel } from '../../view-models/dashboard-position.view-model';
import { FinancialPositionComponent } from '../financial-position/financial-position.component';

/**
 * Balances of the main page (ADR-0020 §3, R2) — owner of slot `dashboard.position` (ADR-0015 §4): reads the page's
 * {@link DashboardFacade} and turns GET /reporting/daily-finance (as the server returned it) into the display view model of
 * the slot. Free funds (the hero) and the reserves are the operational scope SpendableIncluded; «Общий баланс» (`actualText`)
 * is the IncludedInTotal total. The composition bar is drawn only when it is meaningful ({@link buildComposition}); a deficit
 * becomes text. No primary wallet (404) is an onboarding state; partial sums list their reasons.
 */
@Component({
  selector: 'app-financial-summary',
  standalone: true,
  imports: [ThemeSlotComponent],
  template: `<lw-theme-slot name="dashboard.position" [fallback]="defaultRenderer" [vm]="vm()" (action)="onAction($event)" />`,
  styles: `
    :host {
      display: grid;
      min-width: 0;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FinancialSummaryComponent {
  private readonly facade = inject(DashboardFacade);

  readonly defaultRenderer = FinancialPositionComponent;

  readonly vm = computed<DashboardPositionViewModel>(() => {
    const state = this.facade.daily.value();
    const daily = state.data;
    let amounts: DashboardPositionViewModel['amounts'] = null;
    if (daily) {
      const { balances } = daily;
      const money = (value: { amount: string; currencyId: string; currencyCode?: string }) => this.facade.formatMoneyText(value);
      const code = balances.free.currencyCode ?? this.facade.currencyCode(balances.free.currencyId);
      const [integer, fraction] = formatAmount(balances.free.amount, code).split('.');
      amounts = {
        currencyCode: code,
        free: { integer, fraction: fraction !== undefined ? `.${fraction}` : '', code },
        freeText: money(balances.free),
        freeNegative: isNegative(balances.free.amount),
        actualText: money(balances.total),
        reservedText: money(balances.reserved),
        deficitText: money(balances.deficit),
        // The bar splits the operational cash (SpendableIncluded) into free and reserved; the total is shown as text.
        composition: buildComposition({
          actualAmount: balances.cash,
          reservedAmount: balances.reserved,
          freeAmount: balances.free,
          deficitAmount: balances.deficit,
        }),
        // Partial sums: the metric and the server's reason (accounts or fund allocations without a rate).
        excluded: [
          ...balances.totalCoverage.reasons.map((reason, index) => ({ id: `total-${index}`, name: 'Общий баланс', reason })),
          ...balances.freeCoverage.reasons.map((reason, index) => ({ id: `free-${index}`, name: 'Свободно', reason })),
        ],
        ratesAsOf: formatDayMonth(daily.ratesAsOfDate),
        rateSource: daily.rateSource,
      };
    }
    return {
      status: state.status,
      error: state.error,
      stale: state.stale,
      noWallets: this.facade.walletsLoaded() && this.facade.wallets().length === 0,
      amounts,
      links: { wallets: '/wallets', details: '/dashboard/liquidity' },
    };
  });

  onAction(intent: DashboardPositionIntent): void {
    if (intent.type === 'retry') {
      this.facade.daily.load();
    }
  }
}
