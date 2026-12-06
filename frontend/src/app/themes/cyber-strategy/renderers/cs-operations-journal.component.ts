import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import {
  OperationJournalRowViewModel,
  OperationsJournalIntent,
  OperationsJournalViewModel,
} from '../../../features/operations/view-models/operations-journal.view-model';
import { CsIconComponent, CsIconName } from '../ui/cs-icon.component';
import { shortDate } from '../ui/cs-time-map.component';
import { pulseOnMotionEvents } from '../ui/cs-pulse';

/**
 * `operations.journal` — «Журнал событий» (mockup operations): a tactical table with a coloured kind edge (income,
 * expense, transfer — a flow, not an expense — and system correction), mono dates and amounts; below 900 px the rows
 * become a list grouped by date. Keeps the slot DOM contract (`tbody tr` with `is-deleted` / `is-system` /
 * `transfer-row`, `td.type-col .row-note`, `td.actions`, «Открыть перевод», «Действия с операцией…»). Rows of a
 * confirmed write flash once (motion events).
 */
@Component({
  selector: 'cs-operations-journal',
  standalone: true,
  imports: [RouterLink, BadgeComponent, ButtonComponent, EmptyStateComponent, ErrorStateComponent, LoadingStateComponent, CsIconComponent],
  templateUrl: './cs-operations-journal.component.html',
  styleUrl: './cs-operations-journal.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsOperationsJournalComponent {
  readonly vm = input.required<OperationsJournalViewModel>();
  readonly action = output<OperationsJournalIntent>();

  readonly hot = pulseOnMotionEvents((event) =>
    event.type === 'data-change' && (event.kind === 'income' || event.kind === 'expense' || event.kind === 'adjustment') ? [event.entityId] : null,
  );

  readonly short = shortDate;

  /** dd.MM.yyyy of an ISO date (group heading). */
  long(iso: string): string {
    return `${iso.slice(8, 10)}.${iso.slice(5, 7)}.${iso.slice(0, 4)}`;
  }

  tone(row: OperationJournalRowViewModel): string {
    if (row.kind === 'transfer') {
      return 'k-transfer';
    }
    if (row.kind === 'correction') {
      return 'k-adjustment';
    }
    return row.amountDirection === 'income' ? 'k-income' : row.amountDirection === 'expense' ? 'k-expense' : 'k-adjustment';
  }

  icon(row: OperationJournalRowViewModel): CsIconName {
    if (row.kind === 'transfer') {
      return 'flow';
    }
    if (row.kind === 'correction' || row.amountDirection === 'neutral') {
      return 'adj';
    }
    return row.amountDirection === 'income' ? 'in' : 'out';
  }

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }

  emitRow(type: 'actions' | 'edit' | 'delete' | 'restore', operationId: string): void {
    this.action.emit({ type, operationId });
  }
}
