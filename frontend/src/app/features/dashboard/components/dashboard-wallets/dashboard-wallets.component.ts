import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ContextMenuTargetsDirective } from '@shared/ui/context-menu/context-menu-targets.directive';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { CardComponent } from '@shared/ui/card/card.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardWalletsIntent, DashboardWalletsViewModel } from '../../view-models/dashboard-wallets.view-model';
import { MotionChangeDirective } from '../../../../core/motion/motion-mark.directive';

/**
 * Default renderer of slot `dashboard.wallets` (Indigo Glass): D06 «Кошельки» — the first wallets of the free-funds
 * summary with balance, free amount and rate notes, or the active wallets' own balances without a primary wallet.
 * Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-dashboard-wallets',
  standalone: true,
  imports: [ContextMenuTargetsDirective, MotionChangeDirective, RouterLink, BadgeComponent, CardComponent, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, SkeletonComponent],
  templateUrl: './dashboard-wallets.component.html',
  styleUrl: './dashboard-wallets.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardWalletsComponent {
  readonly vm = input.required<DashboardWalletsViewModel>();
  readonly action = output<DashboardWalletsIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
