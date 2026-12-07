import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CardComponent } from '@shared/ui/card/card.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardForecastIntent, DashboardForecastViewModel } from '../../view-models/dashboard-forecast.view-model';
import { ForecastStepChartComponent } from '../forecast-step-chart/forecast-step-chart.component';
import { DashboardStaleNoteComponent } from '../stale-note/stale-note.component';

/**
 * Default renderer of slot `dashboard.forecast` (Indigo Glass): D05 «Прогноз баланса» — money and free balance at the end of the month,
 * the step chart of the server points, the minimum and an incomplete-sum notice. Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-dashboard-forecast',
  standalone: true,
  imports: [
    RouterLink,
    CardComponent,
    EmptyStateComponent,
    ErrorStateComponent,
    IconComponent,
    LoadingStateComponent,
    SkeletonComponent,
    ForecastStepChartComponent,
    DashboardStaleNoteComponent,
  ],
  templateUrl: './dashboard-forecast.component.html',
  styleUrl: './dashboard-forecast.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardForecastComponent {
  readonly vm = input.required<DashboardForecastViewModel>();
  readonly action = output<DashboardForecastIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
