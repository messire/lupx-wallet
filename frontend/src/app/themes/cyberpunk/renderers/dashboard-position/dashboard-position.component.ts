import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { DashboardPositionIntent, DashboardPositionViewModel } from '../../../../features/dashboard/view-models/dashboard-position.view-model';

/**
 * Cyberpunk `dashboard.position` — «[РЕГИСТР] Финансовое положение»: free funds as the large register figure, the
 * segmented capacity strip free/reserved, readouts of the actual balance and reserves, notices, rates.
 */
@Component({
  selector: 'lw-cp-dashboard-position',
  standalone: true,
  imports: [RouterLink, ErrorStateComponent, IconComponent, LoadingStateComponent],
  templateUrl: './dashboard-position.component.html',
  styleUrl: './dashboard-position.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CyberpunkDashboardPositionComponent {
  readonly vm = input.required<DashboardPositionViewModel>();
  readonly action = output<DashboardPositionIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
