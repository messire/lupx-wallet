import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardPaymentsIntent, DashboardPaymentsViewModel } from '../../../../features/dashboard/view-models/dashboard-payments.view-model';
import { CsIconComponent } from '../../ui/cs-icon.component';

/**
 * Corsair renderer of slot `dashboard.payments`: «Лоция» — expected payments of 30 days as tide marks with the day in a
 * ring (overdue ones in red with «Просрочен»), the server total and count. All states of the view model.
 */
@Component({
  selector: 'crs-dashboard-payments',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent, CsIconComponent],
  templateUrl: './corsair-dashboard-payments.component.html',
  styleUrl: './corsair-dashboard-payments.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorsairDashboardPaymentsComponent {
  readonly vm = input.required<DashboardPaymentsViewModel>();
  readonly action = output<DashboardPaymentsIntent>();

  /** `2026-12-05` → day «05» and month «дек» for the tide ring (display of the server date). */
  dayOf(iso: string): string {
    return iso.slice(8, 10);
  }

  monthOf(iso: string): string {
    const months = ['янв', 'фев', 'мар', 'апр', 'мая', 'июн', 'июл', 'авг', 'сен', 'окт', 'ноя', 'дек'];
    return months[Number(iso.slice(5, 7)) - 1] ?? '';
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
