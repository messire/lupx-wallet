import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IssueListComponent } from '@shared/ui/issue-list/issue-list.component';
import { PlanningOverviewSummaryComponent } from '../../../features/planning/components/planning-overview/planning-overview-summary.component';
import { formatDateText } from '@shared/ui/date-input/calendar-date';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { MonthPickerComponent } from '@shared/ui/month-picker/month-picker.component';
import { plotValue, stepChartGeometry } from '@shared/ui/chart/step-chart-geometry';
import {
  PlanningOverviewChart,
  PlanningOverviewIntent,
  PlanningOverviewPeriod,
  PlanningOverviewViewModel,
} from '../../../features/planning/view-models/planning-overview.view-model';
import { hexPoints } from '../ui/cs-hex';
import { CsIconComponent } from '../ui/cs-icon.component';

type ScopeKind = PlanningOverviewViewModel['panel']['scopes'][number]['value'];

const W = 600;
const H = 200;
const PAD = 14;

/** Cash (solid) and free (dashed) step routes of the server days on one scale with zero; coordinates only. */
function routes(chart: PlanningOverviewChart) {
  const values = chart.days.flatMap((day) => [plotValue(day.cash), plotValue(day.free)]);
  if (values.length === 0) {
    return null;
  }
  const low = Math.min(0, ...values);
  const high = Math.max(0, ...values);
  const frame = { width: W, height: H, padTop: PAD, padBottom: PAD, domain: () => [low, high] as const };
  const cash = stepChartGeometry(
    {
      from: chart.from,
      to: chart.to,
      days: chart.days.map((day) => ({ date: day.date, expectedBalance: { amount: day.cash }, isNegative: day.cashNegative })),
      negativePeriods: chart.negativePeriods,
      minBalanceDate: chart.minDate,
      firstNegativeDate: chart.firstNegativeDate,
    },
    frame,
  );
  const free = stepChartGeometry({ from: chart.from, to: chart.to, days: chart.days.map((day) => ({ date: day.date, expectedBalance: { amount: day.free } })) }, frame);
  if (!cash || !free) {
    return null;
  }
  const min = cash.minPoint;
  return {
    cash: cash.linePath,
    free: free.linePath,
    zeroY: cash.zeroY,
    negatives: cash.negativeAreas,
    startX: cash.x(chart.startDate),
    minHex: min ? hexPoints(min.x, min.y, 7) : null,
  };
}

/**
 * Cyber-strategy `planning.overview` — «Штаб планирования»: the command panel (month, period, currency, wallet scope),
 * the operational counters `OPS-0n` (first-level values with details and drill-down), alerts of incompleteness and
 * «Т-карта денег» — cash and free routes by day with the minimum as a hex and the day table. Server strings only;
 * local state is the open wallet picker of the «Выбранные» scope.
 */
@Component({
  selector: 'cs-planning-overview',
  standalone: true,
  imports: [RouterLink, IssueListComponent, PlanningOverviewSummaryComponent, ErrorStateComponent, LoadingStateComponent, MonthPickerComponent, CsIconComponent],
  templateUrl: './cs-planning-overview.component.html',
  styleUrl: './cs-planning-overview.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsPlanningOverviewComponent {
  readonly vm = input.required<PlanningOverviewViewModel>();
  readonly action = output<PlanningOverviewIntent>();

  /** Wallets being picked for scope «Выбранные» (null — the picker is closed). */
  readonly picking = signal<string[] | null>(null);

  protected readonly width = W;
  protected readonly height = H;
  protected readonly date = formatDateText;

  readonly geometry = computed(() => {
    const chart = this.vm().chart;
    return chart ? routes(chart) : null;
  });


  code(index: number): string {
    return `OPS-${String(index + 1).padStart(2, '0')}`;
  }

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
    if (ids.length > 0) {
      this.picking.set(null);
      this.emit({ type: 'scope', scope: 'Wallets', walletIds: ids });
    }
  }
}
