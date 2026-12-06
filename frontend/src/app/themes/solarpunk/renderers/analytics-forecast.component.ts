import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  ForecastHorizonOption,
  ForecastIntent,
  ForecastViewModel,
} from '../../../features/reporting/view-models/analytics-forecast.view-model';
import { SpIconComponent } from '../ui/sp-icon.component';
import { SpMeadowChartComponent } from '../ui/sp-meadow-chart.component';
import { SpPlantComponent } from '../ui/sp-plant.component';

/**
 * Solarpunk `analytics.forecast` — «Ландшафт · Прогноз»: the forecast meadow with the start, the minimum and the end,
 * the negative/incomplete notices and the basis of the calculation, and on the right the planned movements by day.
 * A forecast is a plan, not a fact. Keeps the DOM contract: `.segmented__item[aria-pressed]` horizons,
 * `a.movement-link`, the chart marked `data-slot-part="forecast-chart"`.
 */
@Component({
  selector: 'sp-analytics-forecast',
  standalone: true,
  imports: [RouterLink, SpIconComponent, SpMeadowChartComponent, SpPlantComponent],
  templateUrl: './analytics-forecast.component.html',
  styleUrl: './analytics-forecast.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpAnalyticsForecastComponent {
  readonly vm = input.required<ForecastViewModel>();
  readonly action = output<ForecastIntent>();

  selectHorizon(horizon: ForecastHorizonOption['value']): void {
    this.action.emit({ type: 'horizon', horizon });
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
