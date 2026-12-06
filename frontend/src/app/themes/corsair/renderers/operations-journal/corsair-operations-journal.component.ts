import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import {
  OperationJournalRowViewModel,
  OperationsJournalIntent,
  OperationsJournalViewModel,
} from '../../../../features/operations/view-models/operations-journal.view-model';
import { CsIconComponent } from '../../ui/cs-icon.component';
import { latestChange } from '../../ui/motion-marks';

/**
 * Corsair renderer of slot `operations.journal`: «Судовой журнал» — a ruled ledger sheet with a red margin. Each line:
 * date, kind mark (▲ доход, ▼ расход, ⇄ перевод, ◆ корректировка/система — always repeated by the sign or the word),
 * type, wallet, amount, status and «···». Keeps the DOM contract (`tbody tr` with `is-deleted` / `is-system` /
 * `transfer-row`, `td.type-col .row-note`, `td.actions` links, «Действия с операцией…»). A confirmed income/expense/
 * adjustment briefly highlights its line (ADR-0015 §5). Presentation only.
 */
@Component({
  selector: 'crs-operations-journal',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, SkeletonComponent, CsIconComponent],
  templateUrl: './corsair-operations-journal.component.html',
  styleUrl: './corsair-operations-journal.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorsairOperationsJournalComponent {
  readonly vm = input.required<OperationsJournalViewModel>();
  readonly action = output<OperationsJournalIntent>();

  readonly latest = latestChange(['income', 'expense', 'adjustment']);

  /** `2026-11-30` → `30.11` and `2026` (display of the server date). */
  day(iso: string): string {
    const [, month, day] = iso.split('-');
    return day && month ? `${day}.${month}` : iso;
  }

  year(iso: string): string {
    return iso.slice(0, 4);
  }

  mark(row: OperationJournalRowViewModel): { symbol: string; label: string; tone: string } {
    if (row.kind === 'transfer') return { symbol: '⇄', label: 'Перевод', tone: 'transfer' };
    if (row.kind === 'correction') return { symbol: '◆', label: 'Системная корректировка', tone: 'adjustment' };
    if (row.amountDirection === 'income') return { symbol: '▲', label: 'Доход', tone: 'income' };
    if (row.amountDirection === 'expense') return { symbol: '▼', label: 'Расход', tone: 'expense' };
    return { symbol: '◆', label: 'Корректировка', tone: 'adjustment' };
  }

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }

  emitRow(type: 'actions' | 'edit' | 'delete' | 'restore', operationId: string): void {
    this.action.emit({ type, operationId });
  }
}
