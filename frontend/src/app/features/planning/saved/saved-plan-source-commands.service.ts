import { Injectable, inject } from '@angular/core';
import { Observable, map, switchMap, throwError } from 'rxjs';
import { BudgetingApiService } from '../../../data-access/budgeting/budgeting-api.service';
import { PlanningApiService } from '../../../data-access/planning/planning-api.service';
import { PlannedOccurrence } from '../../../data-access/planning/planning-api.models';
import { BudgetSelectionBudget } from '../../../data-access/budgeting/budgeting-api.models';

/** The month has no budget chosen for the forecast: a limit cannot be set by the plan (create/choose a budget first). */
export class NoBudgetOfMonthError extends Error {
  constructor(readonly month: string) {
    super('Для месяца не выбран бюджет');
    this.name = 'NoBudgetOfMonthError';
  }
}

/** The category is limited by two or more effective budgets of the month (R1b conflict): nothing is written. */
export class BudgetConflictError extends Error {
  constructor(readonly month: string) {
    super('Категория в нескольких бюджетах месяца');
    this.name = 'BudgetConflictError';
  }
}

/** Several effective budgets of the month and none limits the category: the user chooses the budget (no heuristic). */
export class BudgetChoiceRequiredError extends Error {
  constructor(readonly month: string) {
    super('Выберите бюджет месяца');
    this.name = 'BudgetChoiceRequiredError';
  }
}

/**
 * Where the limit of a category goes in a month (review S5, №11; ADR-0022 R1b, ADR-0025 §5а): `one` — the effective budget that
 * already limits it, or the only effective budget of the month; `choose` — several effective budgets, none limits it (the user
 * picks one); `conflict` — two or more effective budgets limit it; `none` — the month has no effective budget.
 */
export type BudgetTarget =
  | { status: 'one'; budget: BudgetSelectionBudget }
  | { status: 'choose'; budgets: BudgetSelectionBudget[] }
  | { status: 'conflict' }
  | { status: 'none' };

/** The rule of №11 over the budget choice of the month (GET /budget-selections/{month}). */
export function budgetTarget(budgets: readonly BudgetSelectionBudget[], categoryId: string): BudgetTarget {
  const effective = budgets.filter((budget) => budget.isEffective);
  const owners = effective.filter((budget) => budget.expenseCategoryIds.includes(categoryId));
  if (owners.length > 1) {
    return { status: 'conflict' };
  }
  if (owners.length === 1) {
    return { status: 'one', budget: owners[0] };
  }
  if (effective.length === 0) {
    return { status: 'none' };
  }
  return effective.length === 1 ? { status: 'one', budget: effective[0] } : { status: 'choose', budgets: effective };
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

  /** The budget the limit of the category goes to in the month (see {@link budgetTarget}). */
  budgetTargetOf(categoryId: string, month: string): Observable<BudgetTarget> {
    return this.budgeting.getMonthSelection(month).pipe(map((selection) => budgetTarget(selection.budgets, categoryId)));
  }

  /**
   * `EditBudgetLimit` / `CreateBudgetLimit`: the limit of the category in the budget of the month chosen for the forecast (R1b)
   * by {@link budgetTarget} — never «the first budget»: several budgets without the category need `budgetId` chosen by the
   * user (`BudgetChoiceRequiredError` otherwise), a conflict — `BudgetConflictError`, no budget — `NoBudgetOfMonthError` (the
   * plan never creates a budget by itself).
   */
  setLimit(categoryId: string, month: string, amount: string, budgetId: string | null = null): Observable<unknown> {
    return this.budgetTargetOf(categoryId, month).pipe(
      switchMap((target) => {
        switch (target.status) {
          case 'one':
            return this.budgeting.setLimit(target.budget.budgetId, categoryId, amount);
          case 'choose': {
            const chosen = target.budgets.find((budget) => budget.budgetId === budgetId);
            return chosen ? this.budgeting.setLimit(chosen.budgetId, categoryId, amount) : throwError(() => new BudgetChoiceRequiredError(month));
          }
          case 'conflict':
            return throwError(() => new BudgetConflictError(month));
          default:
            return throwError(() => new NoBudgetOfMonthError(month));
        }
      }),
    );
  }

}
