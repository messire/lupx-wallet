import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { ForecastIntent, ForecastViewModel } from '../../../features/reporting/view-models/analytics-forecast.view-model';
import { CsIconComponent } from '../ui/cs-icon.component';
import { CsTimeMapComponent, timeMapMarkers } from '../ui/cs-time-map.component';

type Horizon = ForecastViewModel['horizons'][number]['value'];

/**
 * `analytics.forecast` — «Траектория капитала» (mockup analytics): horizon switch, four counters (now, end, minimum,
 * first negative date), notices, the time map with numbered route points (`[data-slot-part=forecast-chart]` on it for the
 * slot DOM contract) and «События периода» — the movements by day under the same numbers, links `a.movement-link`.
 * The forecast is a plan, not a fact; figures are the server texts.
 */
@Component({
  selector: 'cs-analytics-forecast',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, CsIconComponent, CsTimeMapComponent],
  templateUrl: './cs-analytics-forecast.component.html',
  styleUrl: './cs-analytics-forecast.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsAnalyticsForecastComponent {
  readonly vm = input.required<ForecastViewModel>();
  readonly action = output<ForecastIntent>();

  /** Route point number of a day (same numbering as the map), by ISO date. */
  readonly pointOf = computed(() => {
    const map = new Map<string, number>();
    timeMapMarkers(this.vm().data?.chart.days ?? []).forEach((marker) => map.set(marker.date, marker.n));
    return map;
  });

  selectHorizon(horizon: Horizon): void {
    this.action.emit({ type: 'horizon', horizon });
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
