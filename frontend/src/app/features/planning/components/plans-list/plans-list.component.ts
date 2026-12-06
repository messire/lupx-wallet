import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { PlanningListIntent, PlanningListViewModel } from '../../view-models/planning-list.view-model';

/**
 * Default renderer of slot `planning.list` (Indigo Glass): loading/error/empty states, the table of planned
 * transactions and «Загрузить ещё». Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-plans-list',
  standalone: true,
  imports: [BadgeComponent, ButtonComponent, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent],
  templateUrl: './plans-list.component.html',
  styleUrl: './plans-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlansListComponent {
  readonly vm = input.required<PlanningListViewModel>();
  readonly action = output<PlanningListIntent>();
}
