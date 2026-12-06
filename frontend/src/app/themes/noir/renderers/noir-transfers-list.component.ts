import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { TransfersListIntent, TransfersListViewModel } from '../../../features/transfers/view-models/transfers-list.view-model';
import { noirMotionMarks } from '../ui/noir-motion';

/**
 * Noir renderer of slot `transfers.list`: «Протокол перемещений» — numbered lines «откуда → куда», both amounts and
 * the rate of a conversion. A transfer is neither income nor expense: no ± tags, a grey «ПЕРЕВОД» kind. A deleted
 * transfer stays struck through with «Восстановить». Keeps the DOM contract (`tbody tr.is-deleted`, «Действия с
 * переводом…»). A confirmed transfer is typed in (MotionEventsService only).
 */
@Component({
  selector: 'nr-transfers-list',
  standalone: true,
  templateUrl: './noir-transfers-list.component.html',
  styleUrl: './noir-journal.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirTransfersListComponent {
  readonly vm = input.required<TransfersListViewModel>();
  readonly action = output<TransfersListIntent>();

  protected readonly marked = noirMotionMarks((event) => (event.kind === 'transfer' ? [event.entityId] : []));

  lineNo(index: number): string {
    return String(index + 1).padStart(3, '0');
  }

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }

  emitRow(type: 'actions' | 'delete' | 'restore', transferId: string): void {
    this.action.emit({ type, transferId });
  }
}
