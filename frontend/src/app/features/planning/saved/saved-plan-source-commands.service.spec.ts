import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { environment } from '../../../../environments/environment';
import { BudgetSelectionBudget } from '../../../data-access/budgeting/budgeting-api.models';
import {
  BudgetChoiceRequiredError,
  BudgetConflictError,
  NoBudgetOfMonthError,
  SavedPlanSourceCommands,
  budgetTarget,
} from './saved-plan-source-commands.service';

const api = environment.apiBaseUrl;
const usd = (id: string, categories: string[], isEffective = true): BudgetSelectionBudget => ({ budgetId: id, currencyId: 'c-usd', expenseCategoryIds: categories, isEffective });

/** Review S5 №11 (ADR-0022 R1b, ADR-0025 §5а): where the limit of a category goes in a month — never «the first budget». */
describe('budgetTarget', () => {
  it('no effective budget of the month — none (the plan never creates a budget)', () => {
    expect(budgetTarget([], 'cat')).toEqual({ status: 'none' });
    expect(budgetTarget([usd('b-1', [], false)], 'cat')).toEqual({ status: 'none' });
  });

  it('one effective budget — it, whether it limits the category or not', () => {
    expect(budgetTarget([usd('b-1', [])], 'cat')).toEqual({ status: 'one', budget: usd('b-1', []) });
  });

  it('several effective budgets: the one that limits the category; none — the user chooses among them', () => {
    expect(budgetTarget([usd('b-1', []), usd('b-2', ['cat'])], 'cat')).toEqual({ status: 'one', budget: usd('b-2', ['cat']) });
    expect(budgetTarget([usd('b-1', []), usd('b-2', []), usd('b-3', ['cat'], false)], 'cat')).toEqual({ status: 'choose', budgets: [usd('b-1', []), usd('b-2', [])] });
  });

  it('two effective budgets limit the category — a conflict, nothing is written', () => {
    expect(budgetTarget([usd('b-1', ['cat']), usd('b-2', ['cat'])], 'cat')).toEqual({ status: 'conflict' });
  });
});

describe('SavedPlanSourceCommands.setLimit', () => {
  let commands: SavedPlanSourceCommands;
  let http: HttpTestingController;
  let errors: unknown[];

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), SavedPlanSourceCommands] });
    commands = TestBed.inject(SavedPlanSourceCommands);
    http = TestBed.inject(HttpTestingController);
    errors = [];
  });

  afterEach(() => http.verify());

  function selection(budgets: BudgetSelectionBudget[]): void {
    http.expectOne(`${api}/budget-selections/2027-06`).flush({ id: 's', month: '2027-06', mode: 'Automatic', status: 'Consistent', selectedBudgetIds: [], effectiveBudgetIds: [], conflictCategoryIds: [], missingBudgetIds: [], budgets, updatedAt: null });
  }

  it('writes into the only budget', () => {
    commands.setLimit('cat', '2027-06', '450').subscribe();
    selection([usd('b-1', [])]);
    const put = http.expectOne(`${api}/budgets/b-1/limits/cat`);
    expect(put.request.body).toEqual({ limit: '450' });
    put.flush({});
  });

  it('several budgets without the category: the chosen one; without a choice — an error, no write', () => {
    commands.setLimit('cat', '2027-06', '450').subscribe({ error: (e: unknown) => errors.push(e) });
    selection([usd('b-1', []), usd('b-2', [])]);
    expect(errors[0]).toBeInstanceOf(BudgetChoiceRequiredError);

    commands.setLimit('cat', '2027-06', '450', 'b-2').subscribe();
    selection([usd('b-1', []), usd('b-2', [])]);
    http.expectOne(`${api}/budgets/b-2/limits/cat`).flush({});
  });

  it('a conflict and no budget are errors with their reason; nothing is written', () => {
    commands.setLimit('cat', '2027-06', '450', 'b-1').subscribe({ error: (e: unknown) => errors.push(e) });
    selection([usd('b-1', ['cat']), usd('b-2', ['cat'])]);
    commands.setLimit('cat', '2027-06', '450').subscribe({ error: (e: unknown) => errors.push(e) });
    selection([]);
    expect(errors[0]).toBeInstanceOf(BudgetConflictError);
    expect(errors[1]).toBeInstanceOf(NoBudgetOfMonthError);
  });
});
