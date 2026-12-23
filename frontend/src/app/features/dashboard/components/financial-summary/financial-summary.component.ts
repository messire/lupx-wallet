import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { formatAmount } from '@shared/money/money';
import { DailyFinance } from '../../../../data-access/reporting/daily-finance.models';
import { DashboardFacade } from '../../dashboard.facade';
import { POSITION_CURRENCIES } from '../../dashboard-position-currency';
import { buildComposition, formatDayMonth, isNegative } from '../../dashboard.models';
import {
  DashboardPositionAmounts,
  DashboardPositionCurrency,
  DashboardPositionIntent,
  DashboardPositionViewModel,
} from '../../view-models/dashboard-position.view-model';
import { FinancialPositionComponent } from '../financial-position/financial-position.component';

/**
 * Rates exist only for the active currencies (ADR-0004 §4, §7): a currency of the switch that the user has not added to
 * the active ones cannot be valued. The words are those of «Справочники → Валюты», where it is added.
 */
const NOT_ACTIVE_REASON = 'не добавлена в активные валюты';

/**
 * Balances of the main page (ADR-0020 §3, R2) — owner of slot `dashboard.position` (ADR-0015 §4): reads the page's
 * {@link DashboardFacade} and turns GET /reporting/daily-finance (as the server returned it) into the display view model of
 * the slot. Free funds (the hero) and the reserves are the operational scope SpendableIncluded; «Общий баланс» (`actualText`)
 * is the IncludedInTotal total. The composition bar is drawn only when it is meaningful ({@link buildComposition}); a deficit
 * becomes text. No primary wallet (404) is an onboarding state; partial sums list their reasons.
 *
 * #138: the USD | EUR | RSD switch. In the report currency the card shows the page's report; in another one — the card's own
 * report calculated by the server in that currency (`facade.positionReport`), never numbers of another currency or of an
 * older selection. A currency without a rate is shown as unavailable with its reason, without numbers.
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
    const report = this.facade.daily.value();
    const common = {
      noWallets: this.facade.walletsLoaded() && this.facade.wallets().length === 0,
      links: { wallets: '/wallets', details: '/dashboard/liquidity' },
    };
    if (!this.facade.positionConverts()) {
      return {
        ...common,
        status: report.status,
        error: report.error,
        stale: report.stale,
        amounts: report.data ? this.amounts(report.data) : null,
        currency: this.currency(null),
      };
    }

    const code = this.facade.positionCurrency();
    const currencyId = this.facade.positionCurrencyId();
    if (currencyId === null) {
      return { ...common, status: 'success', error: null, stale: false, amounts: null, currency: this.currency(NOT_ACTIVE_REASON) };
    }

    const state = this.facade.positionReport.value();
    // Only an answer in the selected currency: a late answer of an older selection is never shown with the new code.
    const data = state.data?.currencyId === currencyId ? state.data : null;
    if (data?.conversion.status === 'RateMissing') {
      return {
        ...common,
        status: 'success',
        error: null,
        stale: state.stale,
        amounts: null,
        currency: this.currency(data.conversion.reasons.join('; ') || `Нет курса для ${code}`),
      };
    }
    // The page's report failed to refresh (a write, a new day): the converted answer is not read again, so the card
    // reports that failure — with its numbers kept and «Повторить» — instead of «Обновляется…» with no request running.
    const pageFailed = report.status === 'error' && state.status !== 'error' && state.status !== 'no-primary';
    if (pageFailed) {
      return { ...common, status: 'error', error: report.error, stale: report.stale, amounts: data ? this.amounts(data) : null, currency: this.currency(null) };
    }
    return {
      ...common,
      status: data === null && state.status !== 'error' && state.status !== 'no-primary' ? 'loading' : state.status,
      error: state.error,
      // The page's report is being read again (a write, a new day): the card's numbers follow it.
      stale: data !== null && (state.stale || report.stale),
      amounts: data ? this.amounts(data) : null,
      currency: this.currency(null),
    };
  });

  onAction(intent: DashboardPositionIntent): void {
    switch (intent.type) {
      case 'retry':
        if (this.facade.daily.value().status === 'error' || !this.facade.positionConverts()) {
          this.facade.daily.load();
        }
        if (this.facade.positionConverts() && this.facade.positionReport.value().status === 'error') {
          this.facade.positionReport.load();
        }
        break;
      case 'select-currency':
        this.facade.selectPositionCurrency(intent.code);
        break;
    }
  }

  /** The switch, once the report currency is known; `unavailableReason` — the selected currency cannot be shown. */
  private currency(unavailableReason: string | null): DashboardPositionCurrency | null {
    if (this.facade.reportCurrencyCode() === '') {
      return null;
    }
    const selected = this.facade.positionCurrency();
    const known = new Set(this.facade.currencies().map((currency) => currency.code));
    return {
      options: POSITION_CURRENCIES.map((code) => ({
        value: code,
        label: code,
        selected: code === selected,
        unavailableReason: code === selected ? unavailableReason : known.has(code) ? null : NOT_ACTIVE_REASON,
      })),
      unavailable: unavailableReason === null ? null : { code: selected, reason: unavailableReason },
    };
  }

  private amounts(daily: DailyFinance): DashboardPositionAmounts {
    const { balances } = daily;
    const money = (value: { amount: string; currencyId: string; currencyCode?: string }) => this.facade.formatMoneyText(value);
    const code = balances.free.currencyCode ?? this.facade.currencyCode(balances.free.currencyId);
    const [integer, fraction] = formatAmount(balances.free.amount, code).split('.');
    return {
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
}
