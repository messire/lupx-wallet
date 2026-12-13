import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, Subscription, catchError, forkJoin, map, of } from 'rxjs';
import { BudgetingApiService } from '../../../data-access/budgeting/budgeting-api.service';
import { ExpenseCategory } from '../../../data-access/budgeting/budgeting-api.models';
import { DebtsApiService } from '../../../data-access/debts/debts-api.service';
import { Loan } from '../../../data-access/debts/debts-api.models';
import { FundsApiService } from '../../../data-access/funds/funds-api.service';
import { Fund } from '../../../data-access/funds/funds-api.models';
import { PlanningApiService } from '../../../data-access/planning/planning-api.service';
import { PlannedTransaction } from '../../../data-access/planning/planning-api.models';
import { Currency, OperationType } from '../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../data-access/reference-data/reference-data-api.service';
import { formatAmount } from '@shared/money/money';
import { readAllPages } from '@shared/pagination/cursor-page';
import { SavedPlanSources, SavedPlanSourcesState } from './saved-plans.logic';

type Read<T> = { ok: true; items: T[] } | { ok: false };

/**
 * Lookups of the saved plan cabinet (issue #81, release blocker #100): currencies, operation types and the existing sources
 * the editor links (active planned transactions, loans, funds, expense categories). Every list is read page after page to the
 * end (no «first 100»), so a linked source is named whatever its position. Each list is read on its own: a failed one leaves
 * the explicit `error` state (retry — `load()`) and keeps what it held before, the others are shown; nothing failed is
 * shown as an empty list. Provided by the page.
 */
@Injectable()
export class SavedPlanLookups {
  private readonly referenceData = inject(ReferenceDataApiService);
  private readonly planning = inject(PlanningApiService);
  private readonly debts = inject(DebtsApiService);
  private readonly funds = inject(FundsApiService);
  private readonly budgeting = inject(BudgetingApiService);

  readonly status = signal<SavedPlanSourcesState>('loading');
  readonly currencies = signal<readonly Currency[]>([]);
  private readonly types = signal<readonly OperationType[]>([]);
  private readonly plans = signal<readonly PlannedTransaction[]>([]);
  private readonly loans = signal<readonly Loan[]>([]);
  private readonly fundList = signal<readonly Fund[]>([]);
  private readonly categories = signal<readonly ExpenseCategory[]>([]);

  readonly expenseTypes = computed(() => this.types().filter((type) => type.isActive && type.behaviorKind === 'Expense'));
  readonly sources = computed<SavedPlanSources>(() => {
    const types = this.types();
    const typeName = (id: string): string => types.find((type) => type.id === id)?.name ?? 'Плановая операция';
    return {
      PlannedTransaction: this.plans().map((plan) => {
        const code = this.currencyCode(plan.amount.currencyId);
        return {
          id: plan.id,
          name: `${plan.description?.trim() || typeName(plan.operationTypeId)} · ${formatAmount(plan.amount.amount, code)} ${code}`.trim(),
        };
      }),
      Loan: this.loans().filter((loan) => loan.status !== 'Cancelled').map((loan) => ({ id: loan.id, name: loan.name })),
      Fund: this.fundList().map((fund) => ({ id: fund.id, name: fund.name })),
      BudgetCategory: this.categories().filter((category) => category.isActive).map((category) => ({ id: category.id, name: category.name })),
    };
  });

  private subscription: Subscription | null = null;

  /** (Re)reads every list; a read still in flight is cancelled. */
  load(): void {
    this.subscription?.unsubscribe();
    this.status.set('loading');
    this.subscription = forkJoin({
      currencies: this.read(readAllPages((cursor) => this.referenceData.listCurrencies({ limit: 100, cursor }))),
      // The whole reference without pagination (ADR-0018).
      types: this.read(this.referenceData.getOperationTypeTree()),
      plans: this.read(readAllPages((cursor) => this.planning.list({ status: 'Active', limit: 100, cursor }))),
      loans: this.read(readAllPages((cursor) => this.debts.listLoans({ limit: 100, cursor }))),
      funds: this.read(readAllPages((cursor) => this.funds.list({ limit: 100, cursor }))),
      categories: this.read(readAllPages((cursor) => this.budgeting.listCategories({ limit: 100, cursor }))),
    }).subscribe((lists) => {
      apply(lists.currencies, this.currencies);
      apply(lists.types, this.types);
      apply(lists.plans, this.plans);
      apply(lists.loans, this.loans);
      apply(lists.funds, this.fundList);
      apply(lists.categories, this.categories);
      this.status.set(Object.values(lists).every((list) => list.ok) ? 'ready' : 'error');
    });
  }

  currencyCode(currencyId: string): string {
    return this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
  }

  private read<T>(source: Observable<T[]>): Observable<Read<T>> {
    return source.pipe(
      map((items): Read<T> => ({ ok: true, items })),
      catchError(() => of<Read<T>>({ ok: false })),
    );
  }
}

function apply<T>(read: Read<T>, target: { set(value: readonly T[]): void }): void {
  if (read.ok) {
    target.set(read.items);
  }
}
