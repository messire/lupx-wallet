import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  OperationJournalRowViewModel,
  OperationsJournalIntent,
  OperationsJournalViewModel,
} from '../../../features/operations/view-models/operations-journal.view-model';
import { SpIconComponent, SpIconName } from '../ui/sp-icon.component';
import { spDayMonth, spWeekday } from '../ui/sp-format';
import { SpPulseDirective } from '../ui/sp-motion.directives';
import { SpPlantComponent } from '../ui/sp-plant.component';

/**
 * Solarpunk `operations.journal` — «Полевой журнал»: a leafy table on wide screens, a list grouped by date on phones
 * (the same rows restyled), the kind of each row as a leaf icon (income ↑, expense ↓, adjustment, transfer —
 * a transfer is never shown as an expense). Keeps the DOM contract: `tbody tr` with `is-deleted` / `is-system` /
 * `transfer-row`, `td.type-col .row-note`, links inside `td.actions`, «···» named by `actionsLabel`.
 */
@Component({
  selector: 'sp-operations-journal',
  standalone: true,
  imports: [RouterLink, SpIconComponent, SpPlantComponent, SpPulseDirective],
  templateUrl: './operations-journal.component.html',
  styleUrl: './operations-journal.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpOperationsJournalComponent {
  readonly vm = input.required<OperationsJournalViewModel>();
  readonly action = output<OperationsJournalIntent>();

  protected readonly day = spDayMonth;
  protected readonly weekday = spWeekday;

  kind(row: OperationJournalRowViewModel): { icon: SpIconName; cls: string; label: string } {
    if (row.kind === 'transfer') return { icon: 'transfer', cls: 'is-transfer', label: 'Перевод' };
    if (row.kind === 'correction') return { icon: 'adjust', cls: 'is-adjustment', label: 'Корректировка' };
    if (row.amountDirection === 'income') return { icon: 'up', cls: 'is-income', label: 'Доход' };
    if (row.amountDirection === 'expense') return { icon: 'down', cls: 'is-expense', label: 'Расход' };
    return { icon: 'adjust', cls: 'is-adjustment', label: 'Корректировка' };
  }

  emit(type: 'retry' | 'load-more'): void {
    this.action.emit({ type });
  }

  emitRow(type: 'actions' | 'edit' | 'delete' | 'restore', operationId: string): void {
    this.action.emit({ type, operationId });
  }
}
