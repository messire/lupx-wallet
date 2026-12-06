import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { DashboardFundsIntent, DashboardFundsViewModel } from '../../../../features/dashboard/view-models/dashboard-funds.view-model';
import { CyberpunkPulse } from '../../motion/cyberpunk-pulse';
import { CpStaleNoteComponent } from '../ui/cp-stale-note.component';

/**
 * Cyberpunk `dashboard.funds` — «[ЯЧЕЙКИ] Фонды»: reserve cells with a segmented coverage strip; «Достигнут» is the
 * server's `isReached` (goal reached by expenses), never «резерв покрыт». A confirmed `fund-goal-reached` milestone
 * flashes the cell once.
 */
@Component({
  selector: 'lw-cp-dashboard-funds',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, CpStaleNoteComponent],
  providers: [CyberpunkPulse],
  templateUrl: './dashboard-funds.component.html',
  styleUrl: './dashboard-funds.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CyberpunkDashboardFundsComponent {
  readonly vm = input.required<DashboardFundsViewModel>();
  readonly action = output<DashboardFundsIntent>();
  readonly pulse = inject(CyberpunkPulse);

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
