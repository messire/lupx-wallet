import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { LoansListIntent, LoansListViewModel } from '../../view-models/loans-list.view-model';

/**
 * Default renderer of slot `loans.list` (Indigo Glass): the loans table (a card list on narrow screens) — name,
 * creditor, paid percent, amount to repay, remaining, next payment, status, «Платёж» and «···» — with its loading,
 * error and empty states and «Загрузить ещё». Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-loans-list',
  standalone: true,
  imports: [BadgeComponent, ButtonComponent, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent],
  templateUrl: './loans-list.component.html',
  styleUrl: './loans-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LoansListComponent {
  readonly vm = input.required<LoansListViewModel>();
  readonly action = output<LoansListIntent>();

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit(type === 'retry' ? { type: 'retry' } : { type: 'load-more' });
  }

  emitFor(type: 'details' | 'pay' | 'more', loanId: string): void {
    this.action.emit({ type, loanId });
  }
}
