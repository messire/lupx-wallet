import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  OperationJournalRowViewModel,
  OperationsJournalIntent,
  OperationsJournalViewModel,
} from '../../../features/operations/view-models/operations-journal.view-model';
import { NoirIconComponent } from '../ui/noir-icon.component';
import { noirMotionMarks } from '../ui/noir-motion';

/**
 * Noir renderer of slot `operations.journal`: the case log — numbered lines with the red margin, the kind typed as a
 * tag (ДОХОД inverted, РАСХОД outlined, КОРР. dashed, ПЕРЕВОД grey; colour is never the only cue), amounts in mono.
 * Phones: the same rows as cards grouped by date. A line written by a confirmed operation is typed in and underlined
 * with the red pencil (MotionEventsService only). Keeps the DOM contract (`tbody tr` with `is-deleted`, `is-system`,
 * `transfer-row`; «Действия с операцией…» names; `td.actions`; `td.type-col .row-note`; «Открыть перевод»).
 */
@Component({
  selector: 'nr-operations-journal',
  standalone: true,
  imports: [RouterLink, NoirIconComponent],
  templateUrl: './noir-operations-journal.component.html',
  styleUrl: './noir-journal.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NoirOperationsJournalComponent {
  readonly vm = input.required<OperationsJournalViewModel>();
  readonly action = output<OperationsJournalIntent>();

  protected readonly marked = noirMotionMarks((event) =>
    event.kind === 'income' || event.kind === 'expense' || event.kind === 'adjustment' ? [event.entityId] : [],
  );

  kind(row: OperationJournalRowViewModel): { readonly text: string; readonly cls: string } {
    if (row.kind === 'transfer') {
      return { text: 'Перевод', cls: 'nr-tag--grey' };
    }
    if (row.kind === 'correction') {
      return { text: 'Корр.', cls: 'nr-tag--dashed' };
    }
    if (row.amountDirection === 'income') {
      return { text: row.amountCategory ?? 'Доход', cls: 'nr-tag--solid' };
    }
    if (row.amountDirection === 'expense') {
      return { text: row.amountCategory ?? 'Расход', cls: '' };
    }
    return { text: row.amountCategory ?? 'Корр.', cls: 'nr-tag--dashed' };
  }

  lineNo(index: number): string {
    return String(index + 1).padStart(3, '0');
  }

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }

  emitRow(type: 'actions' | 'edit' | 'delete' | 'restore', operationId: string): void {
    this.action.emit({ type, operationId });
  }
}
