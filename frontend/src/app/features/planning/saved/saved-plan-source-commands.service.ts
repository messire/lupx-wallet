import { Injectable, inject } from '@angular/core';
import { Observable, map, switchMap, throwError } from 'rxjs';
import { BudgetingApiService } from '../../../data-access/budgeting/budgeting-api.service';
import { PlanningApiService } from '../../../data-access/planning/planning-api.service';
import { PlannedOccurrence } from '../../../data-access/planning/planning-api.models';

/** The month has no budget chosen for the forecast: a limit cannot be set by the plan (create/choose a budget first). */
export class NoBudgetOfMonthError extends Error {
  constructor(readonly month: string) {
    super('Для месяца не выбран бюджет');
    this.name = 'NoBudgetOfMonthError';
  }
}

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
 * the existing command of the source's own module — the plan never stores an amount of a link, and nothing here is
 * computed (the server validates and recalculates; the cabinet rereads the matrix).
 */
@Injectable()
export class SavedPlanSourceCommands {
  private readonly planning = inject(PlanningApiService);
  private readonly budgeting = inject(BudgetingApiService);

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

  /**
   * `EditBudgetLimit` / `CreateBudgetLimit`: the limit of the category in the budget of the month chosen for the forecast (R1b)
   * — the budget that already limits the category, else the first effective one. No budget chosen — `NoBudgetOfMonthError`
   * (the plan never creates a budget by itself).
   */
  setLimit(categoryId: string, month: string, amount: string): Observable<unknown> {
    return this.budgeting.getMonthSelection(month).pipe(
      switchMap((selection) => {
        const effective = selection.budgets.filter((budget) => budget.isEffective);
        const budget = effective.find((b) => b.expenseCategoryIds.includes(categoryId)) ?? effective[0];
        return budget ? this.budgeting.setLimit(budget.budgetId, categoryId, amount) : throwError(() => new NoBudgetOfMonthError(month));
      }),
    );
  }
}
