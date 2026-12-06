import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { TransfersListIntent, TransfersListViewModel } from '../../../../features/transfers/view-models/transfers-list.view-model';
import { CsChestComponent } from '../../ui/chest.component';
import { CsIconComponent } from '../../ui/cs-icon.component';
import { latestChange } from '../../ui/motion-marks';

/**
 * Corsair renderer of slot `transfers.list`: «Перевозка монет между сундуками» — each transfer is a route
 * «сундук → пунктир → сундук» with the amount (both amounts and the rate of a conversion) on the course. A transfer is
 * neither income nor expense, so it is drawn in the transfer ink, never red/green. A confirmed transfer of this
 * session pours coins along its route once (motion full) or highlights it (min). DOM contract: rows with `is-deleted`,
 * «Действия с переводом…» buttons. Presentation only.
 */
@Component({
  selector: 'crs-transfers-list',
  standalone: true,
  imports: [EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent, CsChestComponent, CsIconComponent],
  templateUrl: './corsair-transfers-list.component.html',
  styleUrl: './corsair-transfers-list.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorsairTransfersListComponent {
  readonly vm = input.required<TransfersListViewModel>();
  readonly action = output<TransfersListIntent>();

  readonly latest = latestChange(['transfer'], 2000);

  day(iso: string): string {
    const [, month, day] = iso.split('-');
    return day && month ? `${day}.${month}` : iso;
  }

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }

  emitRow(type: 'actions' | 'delete' | 'restore', transferId: string): void {
    this.action.emit({ type, transferId });
  }
}
