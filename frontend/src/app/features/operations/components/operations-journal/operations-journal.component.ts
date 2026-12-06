import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { OperationsJournalIntent, OperationsJournalViewModel } from '../../view-models/operations-journal.view-model';
import { MotionChangeDirective } from '../../../../core/motion/motion-mark.directive';

/**
 * Default renderer of slot `operations.journal` (Indigo Glass): the journal table (a list grouped by date below
 * 900 px), its loading/error/empty states and «Загрузить ещё». Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-operations-journal',
  standalone: true,
  imports: [MotionChangeDirective, RouterLink, BadgeComponent, ButtonComponent, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent],
  templateUrl: './operations-journal.component.html',
  styleUrl: './operations-journal.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OperationsJournalComponent {
  readonly vm = input.required<OperationsJournalViewModel>();
  readonly action = output<OperationsJournalIntent>();

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }

  emitRow(type: 'actions' | 'edit' | 'delete' | 'restore', operationId: string): void {
    this.action.emit({ type, operationId });
  }
}
