import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { CreditorsListIntent, CreditorsListViewModel } from '../../view-models/creditors-list.view-model';

/**
 * Default renderer of slot `creditors.list` (Indigo Glass): the creditors table (a card list on narrow screens) —
 * name, status, the link to their loans, «Переименовать»/«Деактивировать»/«Удалить» — with its loading, error and
 * empty states. Presentation only (vm in, intents out).
 */
@Component({
  selector: 'app-creditors-list',
  standalone: true,
  imports: [RouterLink, BadgeComponent, ButtonComponent, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent],
  templateUrl: './creditors-list.component.html',
  styleUrl: './creditors-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CreditorsListComponent {
  readonly vm = input.required<CreditorsListViewModel>();
  readonly action = output<CreditorsListIntent>();

  emit(type: 'rename' | 'deactivate' | 'delete', creditorId: string): void {
    this.action.emit({ type, creditorId });
  }

  retry(): void {
    this.action.emit({ type: 'retry' });
  }
}
