import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { ForecastHorizonOption, ForecastIntent, ForecastViewModel } from '../../../../features/reporting/view-models/analytics-forecast.view-model';
import { CpChartMark, CpProjectionChartComponent } from '../ui/cp-projection-chart.component';

/**
 * Cyberpunk `analytics.forecast` — «[ПРОЕКЦИЯ] Прогноз общего баланса»: the large step projection with labelled
 * start / minimum / end marks, «[КЛЮЧЕВЫЕ ТОЧКИ]», signals (negative periods, incomplete forecast), «[ДОПУЩЕНИЯ]» and the
 * movements by day. The forecast is a projection, not a fact. Keeps the DOM contract (`.segmented__item[aria-pressed]`,
 * `a.movement-link`, `[data-slot-part=forecast-chart]`).
 */
@Component({
  selector: 'lw-cp-analytics-forecast',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, CpProjectionChartComponent],
  templateUrl: './analytics-forecast.component.html',
  styleUrl: './analytics-forecast.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CyberpunkAnalyticsForecastComponent {
  readonly vm = input.required<ForecastViewModel>();
  readonly action = output<ForecastIntent>();

  /** Start, the minimum on the server's `minBalanceDate` (never searched on the client) and the end. */
  readonly marks = computed<readonly CpChartMark[]>(() => {
    const data = this.vm().data;
    if (!data || data.chart.days.length === 0) {
      return [];
    }
    const min: CpChartMark[] = data.chart.minBalanceDate
      ? [{ date: data.chart.minBalanceDate, text: data.min.text, caption: `минимум · ${data.minDateText}`, tone: 'min' }]
      : [];
    return [
      { date: data.chart.days[0].date, text: data.start.text, caption: 'сегодня', tone: 'start' },
      ...min,
      { date: data.chart.to, text: data.end.text, caption: data.toText, tone: 'end' },
    ];
  });

  selectHorizon(option: ForecastHorizonOption): void {
    this.action.emit({ type: 'horizon', horizon: option.value });
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
