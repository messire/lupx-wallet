import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { DashboardForecastIntent, DashboardForecastViewModel } from '../../../../features/dashboard/view-models/dashboard-forecast.view-model';
import { CpChartMark, CpProjectionChartComponent } from '../ui/cp-projection-chart.component';
import { CpStaleNoteComponent } from '../ui/cp-stale-note.component';

/**
 * Cyberpunk `dashboard.forecast` — «[ПРОЕКЦИЯ] Прогноз баланса» (1 month): the step projection with the minimum and end
 * marks and a readout strip end / minimum. The forecast is a plan, not a fact.
 */
@Component({
  selector: 'lw-cp-dashboard-forecast',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, CpProjectionChartComponent, CpStaleNoteComponent],
  templateUrl: './dashboard-forecast.component.html',
  styleUrl: './dashboard-forecast.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CyberpunkDashboardForecastComponent {
  readonly vm = input.required<DashboardForecastViewModel>();
  readonly action = output<DashboardForecastIntent>();

  /** The minimum date of the chart: the server day whose balance text is the minimum (plot only, label = server text). */
  readonly marks = computed<readonly CpChartMark[]>(() => {
    const data = this.vm().forecast;
    if (!data || data.chart.days.length === 0) {
      return [];
    }
    const days = data.chart.days;
    const minDay = days.reduce((low, day) => (Number(day.expectedBalance.amount) < Number(low.expectedBalance.amount) ? day : low), days[0]);
    return [
      { date: minDay.date, text: data.minText, caption: `минимум · ${data.minDateText}`, tone: 'min' },
      { date: data.chart.to, text: data.endText, caption: `на ${data.toText}`, tone: 'end' },
    ];
  });

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
