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
import { OperationTypesStore } from '../../../data-access/reference-data/operation-types.store';
import { Wallet } from '../../../data-access/wallets/wallets-api.models';
import { WalletsApiService } from '../../../data-access/wallets/wallets-api.service';
import { formatAmount } from '@shared/money/money';
import { readAllPages } from '@shared/pagination/cursor-page';
import { PlanTypeOption } from '../components/plan-form/plan-form.component';
import { PlanWalletOption } from '../planning.models';
import { SavedPlanSourceOption, SavedPlanSources, SavedPlanSourcesState } from './saved-plans.logic';

type Read<T> = { ok: true; items: T[] } | { ok: false };

/**
 * Lookups of the saved plan cabinet (issues #81/#116, release blocker #100): currencies, wallets, operation types and every
 * existing source the editor links — planned transactions, loans, funds and expense categories, archived/finished ones too
 * (shown with the reason, not linkable). Every list is read page after page to the end (no «first 100»), newest first,
 * so a source is found whatever its position. Each list is read on its own: a failed one leaves the explicit `error` state
 * (retry — `load()`) and keeps what it held before; nothing failed is shown as an empty list. Provided by the page.
 */
@Injectable()
export class SavedPlanLookups {
  private readonly referenceData = inject(ReferenceDataApiService);
  private readonly planning = inject(PlanningApiService);
  private readonly debts = inject(DebtsApiService);
  private readonly funds = inject(FundsApiService);
  private readonly budgeting = inject(BudgetingApiService);
  private readonly typesStore = inject(OperationTypesStore);
  private readonly walletsApi = inject(WalletsApiService);

  readonly status = signal<SavedPlanSourcesState>('loading');
  readonly currencies = signal<readonly Currency[]>([]);
  readonly types = signal<readonly OperationType[]>([]);
  private readonly wallets = signal<readonly Wallet[]>([]);
  private readonly plans = signal<readonly PlannedTransaction[]>([]);
  private readonly loans = signal<readonly Loan[]>([]);
  private readonly fundList = signal<readonly Fund[]>([]);
  private readonly categories = signal<readonly ExpenseCategory[]>([]);

  readonly expenseTypes = computed(() => this.types().filter((type) => type.isActive && type.behaviorKind === 'Expense'));
  /** The operation types of the planned transaction form (its direction from the behavior kind). */
  readonly planTypes = computed<PlanTypeOption[]>(() =>
    this.types().flatMap((type) => (type.behaviorKind === 'Income' || type.behaviorKind === 'Expense' ? [{ type: type as OperationType, direction: type.behaviorKind }] : [])),
  );
  readonly planWallets = computed<PlanWalletOption[]>(() =>
    this.wallets()
      .filter((wallet) => !wallet.isArchived)
      .map((wallet) => ({
        id: wallet.id,
        name: wallet.name,
        currencyId: wallet.displayCurrencyId,
        accountingStartDate: wallet.accountingStartDate,
        accounts: wallet.accounts.map((account) => ({
          id: account.id,
          currencyId: account.currencyId,
          accountingStartDate: account.accountingStartDate,
          isArchived: account.isArchived,
        })),
      })),
  );

  /** Every source by kind, newest first; `unavailable` — why it cannot be linked (finished, cancelled, closed, archived). */
  readonly sources = computed<SavedPlanSources>(() => {
    const types = this.types();
    const typeName = (id: string): string => types.find((type) => type.id === id)?.name ?? 'Плановая операция';
    const newest = <T extends { createdAt?: string }>(list: readonly T[]): T[] => [...list].sort((a, b) => (b.createdAt ?? '').localeCompare(a.createdAt ?? ''));
    return {
      PlannedTransaction: newest(this.plans()).map((plan): SavedPlanSourceOption => {
        const code = this.currencyCode(plan.amount.currencyId);
        return {
          id: plan.id,
          name: plan.description?.trim() || typeName(plan.operationTypeId),
          detail: `${typeName(plan.operationTypeId)} · ${formatAmount(plan.amount.amount, code)} ${code}`.trim(),
          direction: plan.direction,
          unavailable: plan.status === 'Finished' ? 'Завершена' : null,
          createdAt: plan.createdAt,
        };
      }),
      Loan: newest(this.loans()).map((loan) => ({
        id: loan.id,
        name: loan.name,
        detail: `${formatAmount(loan.amountToRepay.amount, this.currencyCode(loan.currencyId))} ${this.currencyCode(loan.currencyId)}`.trim(),
        direction: 'Expense',
        unavailable: loan.status === 'Cancelled' ? 'Отменён' : loan.status === 'Repaid' ? 'Погашен' : null,
        createdAt: loan.createdAt,
      })),
      Fund: newest(this.fundList()).map((fund) => ({
        id: fund.id,
        name: fund.name,
        detail: this.currencyCode(fund.currencyId),
        direction: 'Reserve',
        unavailable: fund.status === 'Closed' ? 'Закрыт' : null,
        fundKind: fund.kind,
        createdAt: fund.createdAt,
      })),
      BudgetCategory: this.categories().map((category) => ({
        id: category.id,
        name: category.name,
        detail: category.isNecessary ? 'Обязательная' : null,
        direction: 'Expense',
        unavailable: category.isActive ? null : 'В архиве',
        createdAt: null,
      })),
    };
  });

  private subscription: Subscription | null = null;

  /** (Re)reads every list; a read still in flight is cancelled. */
  load(): void {
    this.subscription?.unsubscribe();
    this.status.set('loading');
    this.subscription = forkJoin({
      currencies: this.read(readAllPages((cursor) => this.referenceData.listCurrencies({ limit: 100, cursor }))),
      // The whole reference without pagination, archived types too — shared with the pickers (ADR-0018).
      types: this.read(this.typesStore.load()),
      wallets: this.read(readAllPages((cursor) => this.walletsApi.list({ limit: 100, cursor }))),
      plans: this.read(readAllPages((cursor) => this.planning.list({ limit: 100, cursor }))),
      loans: this.read(readAllPages((cursor) => this.debts.listLoans({ limit: 100, cursor }))),
      funds: this.read(readAllPages((cursor) => this.funds.list({ includeClosed: true, limit: 100, cursor }))),
      categories: this.read(readAllPages((cursor) => this.budgeting.listCategories({ includeInactive: true, limit: 100, cursor }))),
    }).subscribe((lists) => {
      apply(lists.currencies, this.currencies);
      apply(lists.types, this.types);
      apply(lists.wallets, this.wallets);
      apply(lists.plans, this.plans);
      apply(lists.loans, this.loans);
      apply(lists.funds, this.fundList);
      apply(lists.categories, this.categories);
      this.status.set(Object.values(lists).every((list) => list.ok) ? 'ready' : 'error');
    });
  }

  private readonly kindSubscriptions = new Map<string, Subscription>();

  /**
   * Rereads one list of sources (review S5, C2/R14): after an unknown outcome of a create (the record may exist — it must be
   * found in «Связать существующую» without a reload), after a link or a command of a source (its second line). A failure
   * keeps the list it held.
   */
  reload(kind: 'PlannedTransaction' | 'Loan' | 'Fund' | 'BudgetCategory'): void {
    this.kindSubscriptions.get(kind)?.unsubscribe();
    const done = <T>(target: { set(value: readonly T[]): void }) => (read: Read<T>) => apply(read, target);
    let subscription: Subscription;
    switch (kind) {
      case 'PlannedTransaction':
        subscription = this.read(readAllPages((cursor) => this.planning.list({ limit: 100, cursor }))).subscribe(done(this.plans));
        break;
      case 'Loan':
        subscription = this.read(readAllPages((cursor) => this.debts.listLoans({ limit: 100, cursor }))).subscribe(done(this.loans));
        break;
      case 'Fund':
        subscription = this.read(readAllPages((cursor) => this.funds.list({ includeClosed: true, limit: 100, cursor }))).subscribe(done(this.fundList));
        break;
      default:
        subscription = this.read(readAllPages((cursor) => this.budgeting.listCategories({ includeInactive: true, limit: 100, cursor }))).subscribe(done(this.categories));
    }
    this.kindSubscriptions.set(kind, subscription);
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
