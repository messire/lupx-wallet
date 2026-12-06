import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { formatAmount } from '@shared/money/money';
import { DashboardFacade } from '../../dashboard.facade';
import { buildComposition, formatDayMonth, isNegative, partiallyExcludedAccounts } from '../../dashboard.models';
import { DashboardPositionIntent, DashboardPositionViewModel } from '../../view-models/dashboard-position.view-model';
import { FinancialPositionComponent } from '../financial-position/financial-position.component';

/**
 * D01 "Финансовое положение" (02-dashboard.md) — owner of slot `dashboard.position` (ADR-0015 §4): reads the page's
 * {@link DashboardFacade} and turns `FreeFunds` (as the server returned them) into a display view model; the
 * presentation is the active theme's renderer or {@link FinancialPositionComponent}. The composition bar is drawn
 * only when it is meaningful ({@link buildComposition}); a deficit becomes text. No primary wallet (404) is an
 * onboarding state, missing FX lists the excluded wallets.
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
    const state = this.facade.freeFunds.value();
    const funds = state.data;
    let amounts: DashboardPositionViewModel['amounts'] = null;
    if (funds) {
      const money = (value: { amount: string; currencyId: string; currencyCode?: string }) => this.facade.formatMoneyText(value);
      const code = funds.freeAmount.currencyCode ?? this.facade.currencyCode(funds.freeAmount.currencyId);
      const [integer, fraction] = formatAmount(funds.freeAmount.amount, code).split('.');
      amounts = {
        currencyCode: code,
        free: { integer, fraction: fraction !== undefined ? `.${fraction}` : '', code },
        freeText: money(funds.freeAmount),
        freeNegative: isNegative(funds.freeAmount.amount),
        actualText: money(funds.actualAmount),
        reservedText: money(funds.reservedAmount),
        deficitText: money(funds.deficitAmount),
        composition: buildComposition(funds),
        // Wholly excluded wallets, then accounts without a rate of the wallets that still count (ADR-0012).
        excluded: [
          ...funds.excludedWallets.map((wallet) => ({ id: wallet.walletId, name: this.facade.walletName(wallet.walletId), reason: wallet.reason })),
          ...partiallyExcludedAccounts(funds).map((account) => ({
            id: account.accountId,
            name: `${this.facade.walletName(account.walletId)} · счёт ${this.facade.currencyCode(account.currencyId)}`.trim(),
            reason: account.reason,
          })),
        ],
        ratesAsOf: formatDayMonth(funds.ratesAsOfDate),
        rateSource: funds.rateSource,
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
      this.facade.freeFunds.load();
    }
  }
}
