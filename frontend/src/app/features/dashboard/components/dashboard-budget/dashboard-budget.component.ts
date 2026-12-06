import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CardComponent } from '@shared/ui/card/card.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { DashboardProgressComponent } from '../progress-bar/progress-bar.component';
import { DashboardBudgetIntent, DashboardBudgetViewModel } from '../../view-models/dashboard-budget.view-model';
import { DashboardStaleNoteComponent } from '../stale-note/stale-note.component';

/**
 * Default renderer of slot `dashboard.budget` (Indigo Glass): D07 «Бюджет месяца» — spent of the limit, the
 * execution bar, the first categories, «Вне бюджета» and the currency switch. Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-dashboard-budget',
  standalone: true,
  imports: [RouterLink, CardComponent, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, SkeletonComponent, DashboardProgressComponent, DashboardStaleNoteComponent],
  templateUrl: './dashboard-budget.component.html',
  styleUrl: './dashboard-budget.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardBudgetComponent {
  readonly vm = input.required<DashboardBudgetViewModel>();
  readonly action = output<DashboardBudgetIntent>();

  retry(): void {
    this.action.emit({ type: 'retry' });
  }

  selectBudget(budgetId: string): void {
    this.action.emit({ type: 'select-budget', budgetId });
  }
}
