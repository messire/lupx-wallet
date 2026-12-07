import { ContextMenuTargetsDirective } from '@shared/ui/context-menu/context-menu-targets.directive';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardWalletsIntent, DashboardWalletsViewModel } from '../../../../features/dashboard/view-models/dashboard-wallets.view-model';
import { CsChestComponent } from '../../ui/chest.component';
import { CsIconComponent } from '../../ui/cs-icon.component';

/**
 * Corsair renderer of slot `dashboard.wallets`: «Сундуки казны» — a strip of chests with each wallet's balance and
 * free amount (the summary carries no wallet colour, so the pennants stay plain). All states of the view model.
 */
@Component({
  selector: 'crs-dashboard-wallets',
  standalone: true,
  imports: [ContextMenuTargetsDirective, RouterLink, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent, CsChestComponent, CsIconComponent],
  templateUrl: './corsair-dashboard-wallets.component.html',
  styleUrl: './corsair-dashboard-wallets.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorsairDashboardWalletsComponent {
  readonly vm = input.required<DashboardWalletsViewModel>();
  readonly action = output<DashboardWalletsIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
