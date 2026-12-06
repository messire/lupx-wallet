import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { ForecastHorizon } from '../../../../data-access/reporting/reporting-api.models';
import { ForecastIntent, ForecastViewModel } from '../../view-models/analytics-forecast.view-model';
import { ForecastChartComponent } from '../forecast-chart/forecast-chart.component';

/**
 * Default renderer of slot `analytics.forecast` (Indigo Glass): horizon selector, summary metrics, notices, the
 * expected balance chart and the movements table. Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-forecast-view',
  standalone: true,
  imports: [RouterLink, IconComponent, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent, ForecastChartComponent],
  templateUrl: './forecast-view.component.html',
  styleUrl: './forecast-view.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ForecastViewComponent {
  readonly vm = input.required<ForecastViewModel>();
  readonly action = output<ForecastIntent>();

  selectHorizon(horizon: ForecastHorizon): void {
    this.action.emit({ type: 'horizon', horizon });
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
