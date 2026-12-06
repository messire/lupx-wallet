import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardRecentIntent, DashboardRecentViewModel } from '../../../../features/dashboard/view-models/dashboard-recent.view-model';
import { CsIconComponent } from '../../ui/cs-icon.component';

/**
 * Corsair renderer of slot `dashboard.recent`: «Капитанский журнал» — the newest operations as ruled log lines with a
 * red margin; the kind mark (▲ income, ▼ expense, ◆ other) always repeats the sign of the amount. All states.
 */
@Component({
  selector: 'crs-dashboard-recent',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent, CsIconComponent],
  templateUrl: './corsair-dashboard-recent.component.html',
  styleUrl: './corsair-dashboard-recent.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorsairDashboardRecentComponent {
  readonly vm = input.required<DashboardRecentViewModel>();
  readonly action = output<DashboardRecentIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
