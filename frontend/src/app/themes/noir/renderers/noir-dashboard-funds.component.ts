import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DashboardFundsIntent, DashboardFundsViewModel } from '../../../features/dashboard/view-models/dashboard-funds.view-model';

/**
 * Noir renderer of slot `dashboard.funds`: «Дела · в работе» — each fund a case line with the coverage bar in ink and
 * the «Цель достигнута» stamp only for `isReached` (goal reached by expenses, ADR-0010 — not «резерв покрыт»).
 */
@Component({
  selector: 'nr-dashboard-funds',
  standalone: true,
  imports: [RouterLink],
  templateUrl: './noir-dashboard-funds.component.html',
  styleUrl: './noir-dashboard.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirDashboardFundsComponent {
  readonly vm = input.required<DashboardFundsViewModel>();
  readonly action = output<DashboardFundsIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
