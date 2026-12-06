import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { CardComponent } from '@shared/ui/card/card.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardProgressComponent } from '../progress-bar/progress-bar.component';
import { DashboardFundsIntent, DashboardFundsViewModel } from '../../view-models/dashboard-funds.view-model';
import { DashboardStaleNoteComponent } from '../stale-note/stale-note.component';
import { MotionChangeDirective, MotionGoalDirective } from '../../../../core/motion/motion-mark.directive';
import { DataChangeKind } from '../../../../core/motion/motion-events.service';

/**
 * Default renderer of slot `dashboard.funds` (Indigo Glass): D08 «Фонды» — reserve, still to set aside, coverage
 * bar, «Достигнут» and the reserve deficit of the first active funds. Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-dashboard-funds',
  standalone: true,
  imports: [MotionChangeDirective, MotionGoalDirective, RouterLink, BadgeComponent, CardComponent, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, SkeletonComponent, DashboardProgressComponent, DashboardStaleNoteComponent],
  templateUrl: './dashboard-funds.component.html',
  styleUrl: './dashboard-funds.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardFundsComponent {
  readonly vm = input.required<DashboardFundsViewModel>();
  /** A fund card animates only for fund writes (reserve, release, spending), not for a wallet change. */
  protected readonly fundKinds: readonly DataChangeKind[] = ['reserve', 'release', 'fund-spending'];
  readonly action = output<DashboardFundsIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
