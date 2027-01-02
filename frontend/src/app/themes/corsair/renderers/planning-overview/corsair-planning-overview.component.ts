import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IssueListComponent } from '@shared/ui/issue-list/issue-list.component';
import { PlanningOverviewSummaryComponent } from '../../../../features/planning/components/planning-overview/planning-overview-summary.component';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { MonthPickerComponent } from '@shared/ui/month-picker/month-picker.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import {
  PlanningOverviewIntent,
  PlanningOverviewPeriod,
  PlanningOverviewViewModel,
} from '../../../../features/planning/view-models/planning-overview.view-model';
import { CsIconComponent } from '../../ui/cs-icon.component';
import { CsSeaChartComponent, SeaChartDay } from '../../ui/sea-chart.component';

/** Wallet scope of the overview, as the view model's options carry it. */
type ScopeKind = PlanningOverviewViewModel['panel']['scopes'][number]['value'];

/**
 * Corsair renderer of slot `planning.overview`: «Казна корабля» — the helm (month, period, currency, wallets) on a
 * parchment sheet, the ship's tallies (cards of the read model), the boatswain's warnings, the course of the money on
 * the sea chart (cash; free and the rest — in the day log, its text alternative) and drill-down links. Presentation
 * only: every amount is a server text of the view model; the only local state is the open wallet picker.
 */
@Component({
  selector: 'crs-planning-overview',
  standalone: true,
  imports: [RouterLink, IssueListComponent, PlanningOverviewSummaryComponent, ErrorStateComponent, LoadingStateComponent, MonthPickerComponent, SkeletonComponent, CsIconComponent, CsSeaChartComponent],
  templateUrl: './corsair-planning-overview.component.html',
  styleUrl: './corsair-planning-overview.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorsairPlanningOverviewComponent {
  readonly vm = input.required<PlanningOverviewViewModel>();
  readonly action = output<PlanningOverviewIntent>();

  /** Wallets being picked for scope «Выбранные» (null — the picker is closed). */
  readonly picking = signal<string[] | null>(null);


  /** The chart days in the shape of the sea chart (server strings as they are). */
  readonly course = computed(() => {
    const chart = this.vm().chart;
    if (!chart) return null;
    const days: SeaChartDay[] = chart.days.map((day) => ({ date: day.date, expectedBalance: { amount: day.cash }, isNegative: day.cashNegative }));
    return {
      chart,
      days,
      start: { title: `Сейчас, ${formatDateText(chart.startDate)}`, value: chart.startText },
      min: chart.minText && chart.minDate ? { title: `Минимум денег · ${formatDateText(chart.minDate)}`, value: chart.minText } : null,
      end: chart.endText ? { title: formatDateText(chart.to), value: chart.endText } : null,
      fromText: formatDateText(chart.from),
      toText: formatDateText(chart.to),
    };
  });

  emit(intent: PlanningOverviewIntent): void {
    this.action.emit(intent);
  }

  selectPeriod(period: PlanningOverviewPeriod): void {
    this.emit({ type: 'period', period });
  }

  selectCurrency(value: string): void {
    this.emit({ type: 'currency', currencyId: value || null });
  }

  selectScope(scope: ScopeKind): void {
    if (scope === 'Wallets') {
      this.picking.set(this.vm().panel.wallets.filter((wallet) => wallet.selected).map((wallet) => wallet.value));
      return;
    }
    this.picking.set(null);
    this.emit({ type: 'scope', scope, walletIds: [] });
  }

  toggleWallet(walletId: string, checked: boolean): void {
    this.picking.update((ids) => {
      const current = ids ?? [];
      return checked ? [...new Set([...current, walletId])] : current.filter((id) => id !== walletId);
    });
  }

  applyWallets(): void {
    const ids = this.picking() ?? [];
    if (ids.length === 0) return;
    this.picking.set(null);
    this.emit({ type: 'scope', scope: 'Wallets', walletIds: ids });
  }

  cancelWallets(): void {
    this.picking.set(null);
  }
}
