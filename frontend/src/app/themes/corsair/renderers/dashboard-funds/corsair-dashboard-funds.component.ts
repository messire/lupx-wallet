import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardFundsIntent, DashboardFundsViewModel } from '../../../../features/dashboard/view-models/dashboard-funds.view-model';
import { CsIconComponent } from '../../ui/cs-icon.component';
import { fundMilestones } from '../../ui/motion-marks';
import { CsVoyageComponent } from '../../ui/voyage.component';

/**
 * Corsair renderer of slot `dashboard.funds`: «Карта кладов» — each active fund as a short treasure-map course with the
 * server's coverage percent; «Цель достигнута» (expenses) circles the X. All states of the view model.
 */
@Component({
  selector: 'crs-dashboard-funds',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent, CsIconComponent, CsVoyageComponent],
  templateUrl: './corsair-dashboard-funds.component.html',
  styleUrl: './corsair-dashboard-funds.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorsairDashboardFundsComponent {
  readonly vm = input.required<DashboardFundsViewModel>();
  readonly action = output<DashboardFundsIntent>();

  readonly milestones = fundMilestones();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
