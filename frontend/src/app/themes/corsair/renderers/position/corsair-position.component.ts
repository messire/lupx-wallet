import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardPositionIntent, DashboardPositionViewModel } from '../../../../features/dashboard/view-models/dashboard-position.view-model';
import { CsIconComponent } from '../../ui/cs-icon.component';

/**
 * Corsair renderer of slot `dashboard.position`: «Казна» — free funds as the main figure, the purse bar (gold coins =
 * free, hatched bags = reserved) and a ruled ledger of the actual balance and its parts. Every state of the view model
 * (loading, no primary wallet, error, stale, deficit/zero/negative, incomplete sum). Presentation only.
 */
@Component({
  selector: 'crs-position',
  standalone: true,
  imports: [RouterLink, ErrorStateComponent, LoadingStateComponent, SkeletonComponent, CsIconComponent],
  templateUrl: './corsair-position.component.html',
  styleUrl: './corsair-position.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorsairPositionComponent {
  readonly vm = input.required<DashboardPositionViewModel>();
  readonly action = output<DashboardPositionIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
