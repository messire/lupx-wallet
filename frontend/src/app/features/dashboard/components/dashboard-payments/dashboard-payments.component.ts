import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { CardComponent } from '@shared/ui/card/card.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardPaymentsIntent, DashboardPaymentsViewModel } from '../../view-models/dashboard-payments.view-model';
import { DashboardStaleNoteComponent } from '../stale-note/stale-note.component';

/**
 * Default renderer of slot `dashboard.payments` (Indigo Glass): D04 «Ближайшие платежи» — the 30-day total, the
 * count and overdue amount, the first payments and a link to the calendar. Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-dashboard-payments',
  standalone: true,
  imports: [
    RouterLink,
    BadgeComponent,
    CardComponent,
    EmptyStateComponent,
    ErrorStateComponent,
    IconComponent,
    LoadingStateComponent,
    SkeletonComponent,
    DashboardStaleNoteComponent,
  ],
  templateUrl: './dashboard-payments.component.html',
  styleUrl: './dashboard-payments.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardPaymentsComponent {
  readonly vm = input.required<DashboardPaymentsViewModel>();
  readonly action = output<DashboardPaymentsIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
