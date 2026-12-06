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
 * `a.movement-link`, `app-forecast-chart`).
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

  readonly marks = computed<readonly CpChartMark[]>(() => {
    const data = this.vm().data;
    if (!data || data.chart.days.length === 0) {
      return [];
    }
    const days = data.chart.days;
    const minDate =
      data.chart.minBalanceDate ??
      days.reduce((low, day) => (Number(day.expectedBalance.amount) < Number(low.expectedBalance.amount) ? day : low), days[0]).date;
    return [
      { date: days[0].date, text: data.start.text, caption: 'сегодня', tone: 'start' },
      { date: minDate, text: data.min.text, caption: `минимум · ${data.minDateText}`, tone: 'min' },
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
