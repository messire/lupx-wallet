import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CardComponent } from '@shared/ui/card/card.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardRecentIntent, DashboardRecentViewModel } from '../../view-models/dashboard-recent.view-model';
import { DashboardStaleNoteComponent } from '../stale-note/stale-note.component';

/**
 * Default renderer of slot `dashboard.recent` (Indigo Glass): D09 «Последние операции» — the newest operations with
 * signed amounts and a link to the transfers journal. Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-dashboard-recent',
  standalone: true,
  imports: [RouterLink, CardComponent, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, SkeletonComponent, DashboardStaleNoteComponent],
  templateUrl: './dashboard-recent.component.html',
  styleUrl: './dashboard-recent.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardRecentComponent {
  readonly vm = input.required<DashboardRecentViewModel>();
  readonly action = output<DashboardRecentIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
