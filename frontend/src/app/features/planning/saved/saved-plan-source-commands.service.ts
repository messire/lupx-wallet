import { Injectable, inject } from '@angular/core';
import { Observable, map, switchMap, throwError } from 'rxjs';
import { PlanningApiService } from '../../../data-access/planning/planning-api.service';
import { PlannedOccurrence } from '../../../data-access/planning/planning-api.models';

/** The source has no occurrence to change in the month (all executed or skipped) — nothing the API would accept. */
export class NoOccurrenceError extends Error {
  constructor() {
    super('Нет наступления, которое можно изменить');
    this.name = 'NoOccurrenceError';
  }
}

function lastDay(month: string): string {
  const [year, index] = month.split('-').map(Number);
  return `${month}-${String(new Date(Date.UTC(year, index, 0)).getUTCDate()).padStart(2, '0')}`;
}

/**
 * The supported changes of a linked source from a cell of the editor (ADR-0025 §4, `rows[].editAction`): every change is
 * the existing command of the source's own module — the plan never stores an amount of a planned transaction (a category limit is the plan's own amount, #143), and nothing here is
 * computed (the server validates and recalculates; the cabinet rereads the matrix).
 */
@Injectable()
export class SavedPlanSourceCommands {
  private readonly planning = inject(PlanningApiService);

  /** The occurrence of a planned transaction in the month (`EditOccurrenceAmount`): the first one still open. */
  occurrenceInMonth(plannedTransactionId: string, month: string): Observable<PlannedOccurrence> {
    return this.planning.listOccurrences({ plannedTransactionId, from: `${month}-01`, to: lastDay(month) }).pipe(
      map((list) => {
        const open = list.data.find((o) => o.plannedTransactionId === plannedTransactionId && o.status !== 'Executed' && o.status !== 'Skipped');
        if (!open) {
          throw new NoOccurrenceError();
        }
        return open;
      }),
    );
  }

  /** `EditOccurrenceAmount`: the amount of the one occurrence of the month (the planned transaction's own command). */
  changeOccurrence(plannedTransactionId: string, month: string, amount: string): Observable<PlannedOccurrence> {
    return this.occurrenceInMonth(plannedTransactionId, month).pipe(
      switchMap((occurrence) => this.planning.changeOccurrenceAmount(plannedTransactionId, occurrence.occurrenceDate, amount)),
    );
  }

  /** `EditAmountFrom`: «сумма этого и следующих» from the first open occurrence at or after `fromMonth` up to `toMonth`. */
  changeAmountFrom(plannedTransactionId: string, fromMonth: string, toMonth: string, amount: string): Observable<PlannedOccurrence> {
    return this.planning.listOccurrences({ plannedTransactionId, from: `${fromMonth}-01`, to: lastDay(toMonth) }).pipe(
      switchMap((list) => {
        const open = list.data.find((o) => o.plannedTransactionId === plannedTransactionId && o.status !== 'Executed' && o.status !== 'Skipped');
        return open ? this.planning.changeOccurrenceAmount(plannedTransactionId, open.occurrenceDate, amount, true) : throwError(() => new NoOccurrenceError());
      }),
    );
  }
}
