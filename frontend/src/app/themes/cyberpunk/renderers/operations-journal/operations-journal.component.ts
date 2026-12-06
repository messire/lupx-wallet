import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import {
  OperationJournalRowViewModel,
  OperationsJournalIntent,
  OperationsJournalViewModel,
} from '../../../../features/operations/view-models/operations-journal.view-model';
import { CyberpunkPulse } from '../../motion/cyberpunk-pulse';

type RowTone = 'pos' | 'neg' | 'adj' | 'link';

/**
 * Cyberpunk `operations.journal` — «[ПОТОК СОБЫТИЙ] Операции»: the journal as an event stream with a timeline and a node
 * per record kind (diamond: income filled, expense hollow, adjustment amber, transfer cyan), a kind tag in words, the
 * type, wallet, amount and direct actions (edit / delete / restore + «···»). Keeps the slot DOM contract (`tbody tr`
 * with `is-deleted` / `is-system` / `transfer-row`, «Действия с операцией…», `td.actions` history link,
 * `td.type-col .row-note`, «Открыть перевод»). A confirmed write scans its row (motion events only).
 */
@Component({
  selector: 'lw-cp-operations-journal',
  standalone: true,
  imports: [RouterLink, EmptyStateComponent, ErrorStateComponent, IconComponent, LoadingStateComponent],
  providers: [CyberpunkPulse],
  templateUrl: './operations-journal.component.html',
  styleUrl: './operations-journal.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CyberpunkOperationsJournalComponent {
  readonly vm = input.required<OperationsJournalViewModel>();
  readonly action = output<OperationsJournalIntent>();
  readonly pulse = inject(CyberpunkPulse);

  tone(row: OperationJournalRowViewModel): RowTone {
    if (row.kind === 'transfer') {
      return 'link';
    }
    if (row.kind === 'correction') {
      return 'adj';
    }
    return row.amountDirection === 'income' ? 'pos' : row.amountDirection === 'expense' ? 'neg' : 'adj';
  }

  /** The kind tag in words (the colour only repeats it). */
  kindLabel(row: OperationJournalRowViewModel): string {
    if (row.kind === 'transfer') {
      return 'перевод';
    }
    if (row.kind === 'correction') {
      return 'корр.';
    }
    return row.amountCategory ?? 'корр.';
  }

  /** «30.11» and «2026» from the server's ISO date. */
  day(iso: string): string {
    const [, m, d] = iso.split('-');
    return `${d}.${m}`;
  }

  year(iso: string): string {
    return iso.slice(0, 4);
  }

  /** «Изменить операцию: …» from the row's «Действия с операцией: …» name. */
  label(row: OperationJournalRowViewModel, verb: string): string {
    return (row.actionsLabel ?? '').replace(/^Действия с операцией/, verb);
  }

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }

  emitRow(type: 'actions' | 'edit' | 'delete' | 'restore', operationId: string): void {
    this.action.emit({ type, operationId });
  }
}
