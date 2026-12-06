import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DashboardForecastIntent, DashboardForecastViewModel } from '../../../features/dashboard/view-models/dashboard-forecast.view-model';
import { NoirAmountComponent } from '../ui/noir-amount.component';
import { NoirStepChartComponent } from '../ui/noir-step-chart.component';

/**
 * Noir renderer of slot `dashboard.forecast`: «Прогноз на 30 дней» — two figures (expected at the end, the minimum in
 * red ink) and the ink step chart on graph paper with the minimum circled. A forecast is a plan, not a fact.
 */
@Component({
  selector: 'nr-dashboard-forecast',
  standalone: true,
  imports: [RouterLink, NoirAmountComponent, NoirStepChartComponent],
  templateUrl: './noir-dashboard-forecast.component.html',
  styleUrl: './noir-dashboard.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirDashboardForecastComponent {
  readonly vm = input.required<DashboardForecastViewModel>();
  readonly action = output<DashboardForecastIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
