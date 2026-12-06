import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { TransfersListIntent, TransfersListViewModel } from '../../view-models/transfers-list.view-model';
import { MotionChangeDirective } from '../../../../core/motion/motion-mark.directive';

/**
 * Default renderer of slot `transfers.list` (Indigo Glass): the transfer table (a list grouped by date below 900 px),
 * its loading/error/empty states and «Загрузить ещё». Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-transfers-list',
  standalone: true,
  imports: [MotionChangeDirective, BadgeComponent, ButtonComponent, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent],
  templateUrl: './transfers-list.component.html',
  styleUrl: './transfers-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TransfersListComponent {
  readonly vm = input.required<TransfersListViewModel>();
  readonly action = output<TransfersListIntent>();

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }

  emitRow(type: 'actions' | 'delete' | 'restore', transferId: string): void {
    this.action.emit({ type, transferId });
  }
}
