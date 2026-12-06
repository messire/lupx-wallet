import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { BudgetsListIntent, BudgetsListViewModel } from '../../view-models/budgets-list.view-model';

/**
 * Default renderer of slot `budgets.list` (Indigo Glass): loading/error/empty states, the incomplete-fact warning,
 * the budget totals, the execution table (categories, overspent, «Без бюджета», totals) and the rate notes.
 * Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-budgets-list',
  standalone: true,
  imports: [BadgeComponent, ButtonComponent, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent, SkeletonComponent],
  templateUrl: './budgets-list.component.html',
  styleUrl: './budgets-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BudgetsListComponent {
  readonly vm = input.required<BudgetsListViewModel>();
  readonly action = output<BudgetsListIntent>();
}
