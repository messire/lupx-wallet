import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { EMPTY, Observable, catchError, forkJoin, map, of } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import {
  SavedPlan,
  SavedPlanEntryWrite,
  SavedPlanItemStatus,
  SavedPlanMatrix,
  SavedPlanRevision,
} from '../../../../data-access/financial-plans/financial-plans-api.models';
import { FinancialPlansApiService } from '../../../../data-access/financial-plans/financial-plans-api.service';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { PlanningApiService } from '../../../../data-access/planning/planning-api.service';
import { DebtsApiService } from '../../../../data-access/debts/debts-api.service';
import { FundsApiService } from '../../../../data-access/funds/funds-api.service';
import { BudgetingApiService } from '../../../../data-access/budgeting/budgeting-api.service';
import { formatAmount } from '@shared/money/money';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { TabDefinition, TabsComponent } from '@shared/ui/tabs/tabs.component';
import { SavedPlanMatrixComponent } from '../../components/saved-plan-matrix/saved-plan-matrix.component';
import { SavedPlanEditorComponent, SavedPlanMonthWrite } from '../../components/saved-plan-editor/saved-plan-editor.component';
import {
  EMPTY_SAVED_PLAN_SOURCES,
  SAVED_PLAN_ITEM_STATUS_LABELS,
  SAVED_PLAN_SCOPE_LABELS,
  SAVED_PLAN_STATUS_LABELS,
  SavedPlanSources,
  monthLabel,
  periodLabel,
  savedPlanActions,
} from '../../saved/saved-plans.logic';

type Confirm = { kind: 'replace'; activeName: string } | { kind: 'archive' } | { kind: 'delete' };

type CabinetTab = 'matrix' | 'editor' | 'revisions';

const CABINET_TABS: readonly TabDefinition[] = [
  { id: 'matrix', label: 'Матрица' },
  { id: 'editor', label: 'Редактор' },
  { id: 'revisions', label: 'Ревизии' },
];

/**
 * The cabinet of a saved financial plan (`/planning/saved/:id`, issues #80/#81, ADR-0020 §5–6): parameters and lifecycle
 * (activate with an explicit replacement of the active plan, approve, archive, delete), and three views — «Матрица» (plan/fact
 * matrix of every month with the baseline revision, drill-down and the reconciliation with the main page), «Редактор» (the month
 * template and the overrides of a month, links to existing sources) and «Ревизии» (the approved revisions). Every amount comes
 * from the API (ADR-0011 p.9).
 */
@Component({
  selector: 'app-saved-plan-detail-page',
  standalone: true,
  imports: [
    RouterLink,
    BadgeComponent,
    ButtonComponent,
    DialogComponent,
    EmptyStateComponent,
    ErrorStateComponent,
    IconComponent,
    LoadingStateComponent,
    SkeletonComponent,
    TabsComponent,
    SavedPlanMatrixComponent,
    SavedPlanEditorComponent,
  ],
  templateUrl: './saved-plan-detail-page.component.html',
  styleUrl: './saved-plan-detail-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SavedPlanDetailPageComponent implements OnInit {
  private readonly api = inject(FinancialPlansApiService);
  private readonly referenceData = inject(ReferenceDataApiService);
  private readonly planning = inject(PlanningApiService);
  private readonly debts = inject(DebtsApiService);
  private readonly funds = inject(FundsApiService);
  private readonly budgeting = inject(BudgetingApiService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  readonly tabs = CABINET_TABS;

  /** Route param `:id`. */
  readonly id = signal('');
  readonly activeTab = signal<CabinetTab>('matrix');

  readonly statusLabels = SAVED_PLAN_STATUS_LABELS;
  readonly scopeLabels = SAVED_PLAN_SCOPE_LABELS;
  readonly itemStatusLabels = SAVED_PLAN_ITEM_STATUS_LABELS;
  readonly monthLabel = monthLabel;

  readonly plan = signal<SavedPlan | null>(null);
  readonly loadError = signal<string | null>(null);
  readonly matrix = signal<SavedPlanMatrix | null>(null);
  readonly matrixError = signal<string | null>(null);
  readonly baselineRevision = signal<number | null>(null);
  readonly revision = signal<SavedPlanRevision | null>(null);
  readonly currencies = signal<readonly Currency[]>([]);
  readonly expenseTypes = signal<readonly OperationType[]>([]);
  readonly sources = signal<SavedPlanSources>(EMPTY_SAVED_PLAN_SOURCES);

  readonly busy = signal(false);
  readonly actionError = signal<string | null>(null);
  readonly editorError = signal<string | null>(null);
  readonly editorSaved = signal(0);
  readonly confirm = signal<Confirm | null>(null);

  readonly actions = computed(() => savedPlanActions(this.plan()?.status ?? 'Archived'));
  readonly period = computed(() => {
    const plan = this.plan();
    return plan ? periodLabel(plan) : '';
  });
  readonly planCurrencyCode = computed(() => this.currencyCode(this.plan()?.currencyId ?? ''));

  ngOnInit(): void {
    this.referenceData
      .listCurrencies({ limit: 100 })
      .pipe(catchError(() => EMPTY))
      .subscribe((page) => this.currencies.set(page.data));
    this.loadSources();
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((query) => {
      const tab = query.get('tab');
      this.activeTab.set(tab === 'editor' || tab === 'revisions' ? tab : 'matrix');
    });
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      this.id.set(params.get('id') ?? '');
      this.plan.set(null);
      this.matrix.set(null);
      this.revision.set(null);
      this.baselineRevision.set(null);
      this.load();
    });
  }

  load(): void {
    this.loadError.set(null);
    this.api.get(this.id()).subscribe({
      next: (plan) => this.show(plan),
      error: (error: unknown) => this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить план.')),
    });
  }

  loadMatrix(): void {
    this.matrixError.set(null);
    this.api.getMatrix(this.id(), this.baselineRevision()).subscribe({
      next: (matrix) => this.matrix.set(matrix),
      error: (error: unknown) => this.matrixError.set(extractErrorMessage(error, 'Не удалось рассчитать матрицу плана.')),
    });
  }

  selectTab(id: string): void {
    this.activeTab.set(id as CabinetTab);
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { tab: id === 'matrix' ? null : id },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  chooseBaseline(number: number | null): void {
    this.baselineRevision.set(number);
    this.loadMatrix();
  }

  currencyCode(currencyId: string): string {
    return this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
  }

  money(amount: string | null): string {
    return amount === null ? '—' : formatAmount(amount, this.planCurrencyCode());
  }

  itemStatus(status: SavedPlanItemStatus): string {
    return this.itemStatusLabels[status] ?? status;
  }

  // ---- Lifecycle ----

  activate(): void {
    const plan = this.plan();
    if (!plan) {
      return;
    }
    this.actionError.set(null);
    // Another active plan is replaced only after an explicit confirmation (ADR-0020 §5).
    this.api.list().subscribe({
      next: (plans) => {
        const active = plans.find((other) => other.status === 'Active' && other.id !== plan.id);
        if (active) {
          this.confirm.set({ kind: 'replace', activeName: active.name });
        } else {
          this.run(this.api.activate(plan.id, plan.version));
        }
      },
      error: (error: unknown) => this.actionError.set(extractErrorMessage(error, 'Не удалось активировать план.')),
    });
  }

  approve(): void {
    const plan = this.plan();
    if (!plan) {
      return;
    }
    this.busy.set(true);
    this.actionError.set(null);
    this.api.approve(plan.id, plan.version).subscribe({
      next: (revision) => {
        this.busy.set(false);
        this.revision.set(revision);
        this.baselineRevision.set(null);
        this.load();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.actionError.set(extractErrorMessage(error, 'Не удалось утвердить план.'));
      },
    });
  }

  confirmAction(): void {
    const plan = this.plan();
    const confirm = this.confirm();
    if (!plan || !confirm) {
      return;
    }
    if (confirm.kind === 'replace') {
      this.run(this.api.activate(plan.id, plan.version, true));
    } else if (confirm.kind === 'archive') {
      this.run(this.api.archive(plan.id, plan.version));
    } else {
      this.busy.set(true);
      this.actionError.set(null);
      this.api.delete(plan.id, plan.version).subscribe({
        next: () => {
          this.busy.set(false);
          this.confirm.set(null);
          void this.router.navigate(['/planning/saved']);
        },
        error: (error: unknown) => {
          this.busy.set(false);
          this.actionError.set(extractErrorMessage(error, 'Не удалось удалить план.'));
        },
      });
    }
  }

  closeConfirm(): void {
    if (!this.busy()) {
      this.confirm.set(null);
      this.actionError.set(null);
    }
  }

  // ---- Editor ----

  saveTemplate(entries: SavedPlanEntryWrite[]): void {
    const plan = this.plan();
    if (plan) {
      this.save(this.api.setTemplate(plan.id, plan.version, entries));
    }
  }

  saveMonth(write: SavedPlanMonthWrite): void {
    const plan = this.plan();
    if (plan) {
      this.save(this.api.setMonth(plan.id, write.month, plan.version, write.entries));
    }
  }

  // ---- Revisions ----

  dismissRevision(): void {
    this.revision.set(null);
  }

  openRevision(number: number): void {
    const plan = this.plan();
    if (!plan) {
      return;
    }
    this.api.getRevision(plan.id, number).subscribe({
      next: (revision) => this.revision.set(revision),
      error: (error: unknown) => this.actionError.set(extractErrorMessage(error, 'Не удалось загрузить ревизию.')),
    });
  }

  private save(command: Observable<SavedPlan>): void {
    this.busy.set(true);
    this.editorError.set(null);
    command.subscribe({
      next: (updated) => {
        this.busy.set(false);
        this.editorSaved.update((count) => count + 1);
        this.show(updated);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.editorError.set(extractErrorMessage(error, 'Не удалось сохранить план.'));
      },
    });
  }

  private run(command: Observable<SavedPlan>): void {
    this.busy.set(true);
    this.actionError.set(null);
    command.subscribe({
      next: (plan) => {
        this.busy.set(false);
        this.confirm.set(null);
        this.show(plan);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.actionError.set(extractErrorMessage(error, 'Не удалось выполнить действие.'));
      },
    });
  }

  private show(plan: SavedPlan): void {
    this.plan.set(plan);
    this.loadMatrix();
  }

  /** The existing sources the editor links: active planned transactions, loans, funds and expense categories. */
  private loadSources(): void {
    const types$ = this.referenceData.listOperationTypes({ limit: 100 }).pipe(
      map((page) => page.data),
      catchError(() => of([] as OperationType[])),
    );
    forkJoin({
      types: types$,
      plans: this.planning.list({ status: 'Active', limit: 100 }).pipe(map((page) => page.data), catchError(() => of([]))),
      loans: this.debts.listLoans({ limit: 100 }).pipe(map((page) => page.data), catchError(() => of([]))),
      funds: this.funds.list({ limit: 100 }).pipe(map((page) => page.data), catchError(() => of([]))),
      categories: this.budgeting.listCategories({ limit: 100 }).pipe(map((page) => page.data), catchError(() => of([]))),
    }).subscribe(({ types, plans, loans, funds, categories }) => {
      this.expenseTypes.set(types.filter((type) => type.isActive && type.behaviorKind === 'Expense'));
      const typeName = (id: string): string => types.find((type) => type.id === id)?.name ?? 'Плановая операция';
      this.sources.set({
        PlannedTransaction: plans.map((plan) => ({
          id: plan.id,
          name: `${plan.description?.trim() || typeName(plan.operationTypeId)} · ${formatAmount(plan.amount.amount, this.currencyCode(plan.amount.currencyId))} ${this.currencyCode(plan.amount.currencyId)}`.trim(),
        })),
        Loan: loans.filter((loan) => loan.status !== 'Cancelled').map((loan) => ({ id: loan.id, name: loan.name })),
        Fund: funds.map((fund) => ({ id: fund.id, name: fund.name })),
        BudgetCategory: categories.filter((category) => category.isActive).map((category) => ({ id: category.id, name: category.name })),
      });
    });
  }
}
