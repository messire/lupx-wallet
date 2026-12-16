import { ActivatedRoute } from '@angular/router';
import { flattenOperationTypeTree, operationTypePath } from '../../../../data-access/reference-data/operation-type-tree';
import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import { OperationTypeSortPreference } from '../../../../data-access/reference-data/operation-type-sort-preference';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { Observable, Subject, catchError, forkJoin, map, of, switchMap } from 'rxjs';
import { ReportingApiService } from '../../../../data-access/reporting/reporting-api.service';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { Budget, BudgetCategoryExecution, BudgetExecution, BudgetMonthSelection, ExpenseCategory } from '../../../../data-access/budgeting/budgeting-api.models';
import { BudgetSelectionComponent } from '../../components/budget-selection/budget-selection.component';
import { BudgetingApiService } from '../../../../data-access/budgeting/budgeting-api.service';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { formatAmount, isZeroAmount } from '@shared/money/money';
import { formatRate } from '@shared/money/rate-math';
import { formatMonthLabel, monthRange, shiftMonth, todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { BudgetsListComponent } from '../../components/budgets-list/budgets-list.component';
import { BudgetCategoryRowViewModel, BudgetExecutionViewModel, BudgetsListIntent, BudgetsListViewModel } from '../../view-models/budgets-list.view-model';
import { CategoryFormComponent, CategoryFormValue } from '../../components/category-form/category-form.component';
import { LimitFormComponent, LimitFormValue } from '../../components/limit-form/limit-form.component';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { TabDefinition, TabsComponent } from '@shared/ui/tabs/tabs.component';
import { ToastComponent } from '@shared/ui/toast/toast.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { meterWidth, percentOf } from '@shared/money/percent';

type BudgetsTab = 'budget' | 'categories';

/**
 * Monthly budgets and expense categories (#11, ADR-0010 §5, #13). The budget tab: a month switcher, the budget's
 * currency (one budget per month and currency), category limits and the execution table — limit, actual, remaining
 * or overspent, the «Без бюджета» row, totals, and a note on applied historical rates and expenses excluded for a
 * missing rate (В8). The categories tab edits the dictionary that groups expense operation types (В1).
 */
/** «Осталось · в день» of a category from the server (decimal strings in the budget currency). */
interface RemainingPace {
  readonly toSpend: string;
  readonly perDay: string | null;
}

@Component({
  selector: 'app-budgets',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    CategoryFormComponent,
    LimitFormComponent,
    BudgetSelectionComponent,
    BadgeComponent,
    ButtonComponent,
    DialogComponent,
    EmptyStateComponent,
    ErrorStateComponent,
    FieldComponent,
    IconComponent,
    SelectComponent,
    SelectOptionDirective,
    TabsComponent,
    ThemeSlotComponent,
    ToastComponent,
  ],
  templateUrl: './budgets-page.component.html',
  styleUrl: './budgets-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BudgetsComponent implements OnInit {
  private readonly budgetingService = inject(BudgetingApiService);
  private readonly reportingService = inject(ReportingApiService);
  private readonly referenceDataService = inject(ReferenceDataApiService);
  private readonly operationTypesStore = inject(OperationTypesStore);
  private readonly sortPreference = inject(OperationTypeSortPreference);
  private readonly formBuilder = inject(FormBuilder);
  private readonly route = inject(ActivatedRoute, { optional: true });

  /** Default renderer of slot `budgets.list` (ADR-0015 §4). */
  readonly budgetsListRenderer = BudgetsListComponent;

  protected readonly formatAmount = formatAmount;
  protected readonly formatMonthLabel = formatMonthLabel;

  readonly tabs: TabDefinition[] = [
    { id: 'budget', label: 'Бюджет месяца' },
    { id: 'categories', label: 'Категории расходов' },
  ];
  readonly activeTab = signal<BudgetsTab>('budget');

  readonly currencies = signal<Currency[]>([]);
  /** Expense operation types, inactive ones included (category membership may keep a deactivated type). */
  readonly expenseTypes = signal<OperationType[]>([]);
  readonly categories = signal<ExpenseCategory[]>([]);
  readonly lookupsError = signal<string | null>(null);

  readonly month = signal(todayIsoDate().slice(0, 7));
  readonly budgets = signal<Budget[]>([]);
  readonly selectedBudgetId = signal<string | null>(null);
  /** Switches between the month's budgets in different currencies. */
  readonly budgetSwitch = new FormControl('', { nonNullable: true });
  readonly execution = signal<BudgetExecution | null>(null);
  /** R1b: the budget choice of the month for the forecast (GET /budget-selections/{month}). */
  readonly monthSelection = signal<BudgetMonthSelection | null>(null);
  readonly selectionSubmitting = signal(false);
  readonly selectionError = signal<string | null>(null);
  /** The choice matters with two or more budgets, or when an explicit one is stored. */
  readonly showMonthSelection = computed(() => {
    const selection = this.monthSelection();
    return selection !== null && selection.month === this.month() && (selection.budgets.length > 1 || selection.mode === 'Explicit');
  });
  readonly budgetSelectionLabel = (budgetId: string, currencyId: string): string => this.currencyCode(currencyId) || budgetId;
  readonly categoryNameOf = (categoryId: string): string => this.categories().find((category) => category.id === categoryId)?.name ?? '—';
  /**
   * «осталось N · в день M» of the month's categories by the owner's rule (`budgets` of GET /reporting/financial-plan,
   * ADR-0017 §13): `remainingToSpend` = max(0, limit − fact) and `remainingPerDay` over the remaining days of the month,
   * both computed by the server, keyed `budgetId:categoryId`, in the budget currency. Only for the current and future
   * months (a past month has no days left); never computed here — only formatted.
   */
  readonly remainingPace = signal<ReadonlyMap<string, RemainingPace>>(new Map());
  private readonly remainingPaceLoad$ = new Subject<string>();
  readonly isLoading = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly executionError = signal<string | null>(null);

  readonly successMessage = signal<string | null>(null);
  readonly actionError = signal<string | null>(null);
  readonly isSubmitting = signal(false);
  readonly submitError = signal<string | null>(null);

  readonly createBudgetOpen = signal(false);
  readonly createBudgetForm = this.formBuilder.nonNullable.group({ currencyId: ['', Validators.required] });
  readonly limitState = signal<{ categoryId: string | null; limit: string } | null>(null);
  readonly confirmState = signal<
    { action: 'remove-limit'; row: BudgetCategoryExecution } | { action: 'delete-budget' } | { action: 'delete-category'; category: ExpenseCategory } | null
  >(null);
  readonly categoryFormState = signal<{ category: ExpenseCategory | null } | null>(null);

  readonly selectedBudget = computed(() => this.budgets().find((budget) => budget.id === this.selectedBudgetId()) ?? null);
  readonly budgetCurrencyCode = computed(() => this.currencyCode(this.selectedBudget()?.currencyId ?? ''));

  /** Currencies without a budget in the selected month — offered when creating one. */
  readonly creatableCurrencies = computed(() => {
    const used = new Set(this.budgets().map((budget) => budget.currencyId));
    return this.currencies().filter((currency) => !used.has(currency.id));
  });

  /** Active categories that have no limit in the selected budget — offered by «Добавить лимит». */
  readonly categoriesWithoutLimit = computed(() => {
    const limited = new Set(this.selectedBudget()?.limits.map((limit) => limit.expenseCategoryId) ?? []);
    return this.categories().filter((category) => category.isActive && !limited.has(category.id));
  });

  readonly limitFormCategories = computed(() => {
    const state = this.limitState();
    if (state?.categoryId) {
      const row = this.execution()?.categories.find((item) => item.expenseCategoryId === state.categoryId);
      const category = this.categories().find((item) => item.id === state.categoryId);
      return category ? [category] : row ? [{ id: row.expenseCategoryId, name: row.name, isActive: row.isActive, operationTypeIds: [] }] : [];
    }
    return this.categoriesWithoutLimit();
  });

  /** Active expense types that are not in any category — their expenses always land in «Без бюджета». */
  readonly uncategorizedTypes = computed(() => {
    const assigned = new Set(this.categories().flatMap((category) => category.operationTypeIds));
    return this.expenseTypes().filter((type) => type.isActive && !assigned.has(type.id));
  });

  readonly budgetsListVm = computed<BudgetsListViewModel>(() => {
    const execution = this.execution();
    const status = this.isLoading()
      ? 'loading'
      : this.loadError()
        ? 'error'
        : !this.selectedBudget()
          ? 'no-budget'
          : this.executionError()
            ? 'execution-error'
            : execution
              ? 'ready'
              : 'execution-loading';
    return {
      status,
      errorMessage: status === 'error' ? this.loadError() : status === 'execution-error' ? this.executionError() : null,
      noBudgetTitle: 'На ' + formatMonthLabel(this.month()).toLowerCase() + ' бюджета нет',
      currencyCode: this.budgetCurrencyCode(),
      canAddLimit: this.categoriesWithoutLimit().length > 0,
      noCategoriesHint: this.categoriesWithoutLimit().length === 0 && this.categories().length === 0,
      execution: status === 'ready' && execution ? this.executionVm(execution) : null,
    };
  });

  constructor() {
    this.subscribeRemainingPace();
    this.budgetSwitch.valueChanges.pipe(takeUntilDestroyed()).subscribe((id) => {
      if (id && id !== this.selectedBudgetId()) {
        this.selectBudget(id);
      }
    });
  }

  ngOnInit(): void {
    // «Открыть источник» of a budget category in a saved plan's month (#116, review S5 R7): `?month=YYYY-MM` opens that month.
    const month = this.route?.snapshot.queryParamMap.get('month') ?? null;
    if (month && /^\d{4}-(0[1-9]|1[0-2])$/.test(month)) {
      this.month.set(month);
    }
    this.loadLookups();
    this.loadBudgets();
  }

  selectTab(id: string): void {
    this.activeTab.set(id as BudgetsTab);
  }

  loadLookups(): void {
    this.lookupsError.set(null);
    forkJoin({
      currencies: this.referenceDataService.listCurrencies({ limit: 100 }),
      types: this.operationTypesStore.page(),
      categories: this.budgetingService.listCategories({ includeInactive: true, limit: 100 }),
    }).subscribe({
      next: ({ currencies, types, categories }) => {
        this.currencies.set(currencies.data);
        // ADR-0018 §1: the hierarchy is shown (tree order, full path), membership stays explicit per type.
        const index = this.operationTypesStore.index();
        const ordered = flattenOperationTypeTree(index, 'Expense', new Set(index.byId.keys()), () => true, this.sortPreference.mode());
        this.expenseTypes.set(ordered.map((row) => ({ ...row.type, name: operationTypePath(index, row.type.id) })));
        this.categories.set(categories.data);
      },
      error: (error: unknown) => this.lookupsError.set(extractErrorMessage(error, 'Не удалось загрузить категории и справочники.')),
    });
  }

  previousMonth(): void {
    this.month.update((month) => shiftMonth(month, -1));
    this.loadBudgets();
  }

  nextMonth(): void {
    this.month.update((month) => shiftMonth(month, 1));
    this.loadBudgets();
  }

  currentMonth(): void {
    this.month.set(todayIsoDate().slice(0, 7));
    this.loadBudgets();
  }

  isCurrentMonth(): boolean {
    return this.month() === todayIsoDate().slice(0, 7);
  }

  /** Loads the month's budgets; keeps the selected currency when the new month has a budget in it. */
  loadBudgets(preferredBudgetId?: string): void {
    const previousCurrency = this.selectedBudget()?.currencyId;
    const requestedMonth = this.month();
    this.isLoading.set(true);
    this.loadError.set(null);
    this.execution.set(null);
    this.budgetingService.listBudgets({ month: requestedMonth, limit: 100 }).subscribe({
      next: (page) => {
        // A response for a month the user has already navigated away from is stale.
        if (requestedMonth !== this.month()) {
          return;
        }
        this.budgets.set(page.data);
        const next =
          page.data.find((budget) => budget.id === preferredBudgetId) ??
          page.data.find((budget) => budget.currencyId === previousCurrency) ??
          page.data[0] ??
          null;
        this.selectedBudgetId.set(next?.id ?? null);
        this.budgetSwitch.setValue(next?.id ?? '', { emitEvent: false });
        this.isLoading.set(false);
        this.loadMonthSelection();
        if (next) {
          this.loadExecution();
        }
      },
      error: (error: unknown) => {
        if (requestedMonth !== this.month()) {
          return;
        }
        this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить бюджеты.'));
        this.isLoading.set(false);
      },
    });
  }

  /** R1b: the budget choice of the shown month; a failure only hides the block. */
  loadMonthSelection(): void {
    const month = this.month();
    this.selectionError.set(null);
    this.budgetingService.getMonthSelection(month).subscribe({
      next: (selection) => {
        if (month === this.month()) {
          this.monthSelection.set(selection);
        }
      },
      error: () => {
        if (month === this.month()) {
          this.monthSelection.set(null);
        }
      },
    });
  }

  saveMonthSelection(budgetIds: string[]): void {
    const month = this.month();
    if (this.selectionSubmitting()) {
      return;
    }
    this.selectionSubmitting.set(true);
    this.selectionError.set(null);
    this.budgetingService.setMonthSelection(month, budgetIds).subscribe({
      next: (selection) => {
        this.selectionSubmitting.set(false);
        if (month === this.month()) {
          this.monthSelection.set(selection);
        }
        this.successMessage.set(budgetIds.length === 0 ? 'В прогнозе — все бюджеты месяца' : 'Выбор бюджетов сохранён');
        this.loadRemainingPace();
      },
      error: (error: unknown) => {
        this.selectionSubmitting.set(false);
        this.selectionError.set(extractErrorMessage(error, 'Не удалось сохранить выбор бюджетов.'));
      },
    });
  }

  selectBudget(id: string): void {
    this.selectedBudgetId.set(id);
    this.loadExecution();
  }

  loadExecution(): void {
    const budgetId = this.selectedBudgetId();
    if (!budgetId) {
      return;
    }
    this.loadRemainingPace();
    this.executionError.set(null);
    this.budgetingService.getExecution(budgetId).subscribe({
      next: (execution) => {
        if (execution.budgetId === this.selectedBudgetId()) {
          this.execution.set(execution);
        }
      },
      error: (error: unknown) => this.executionError.set(extractErrorMessage(error, 'Не удалось рассчитать исполнение бюджета.')),
    });
  }

  /** Reloads «осталось · в день» of the selected month; a newer load cancels the one in flight. */
  loadRemainingPace(): void {
    this.remainingPace.set(new Map());
    this.remainingPaceLoad$.next(this.month());
  }

  private subscribeRemainingPace(): void {
    this.remainingPaceLoad$
      .pipe(
        switchMap((month) =>
          month < todayIsoDate().slice(0, 7)
            ? of(new Map<string, RemainingPace>())
            : this.reportingService.getFinancialPlan(monthRange(month)).pipe(
                map((plan) => {
                  const pace = new Map<string, RemainingPace>();
                  for (const budget of plan.budgets.months.find((entry) => entry.month === month)?.budgets ?? []) {
                    for (const category of budget.categories) {
                      pace.set(`${budget.budgetId}:${category.expenseCategoryId}`, {
                        toSpend: category.remainingToSpend.amount,
                        perDay: category.remainingPerDay?.amount ?? null,
                      });
                    }
                  }
                  return pace;
                }),
                // «Осталось · в день» is an addition to the execution: without it the table stays as it is.
                catchError(() => of(new Map<string, RemainingPace>())),
              ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((pace) => this.remainingPace.set(pace));
  }

  // ---- budget create / delete ----

  openCreateBudget(): void {
    this.submitError.set(null);
    this.createBudgetForm.reset({ currencyId: this.creatableCurrencies().length === 1 ? this.creatableCurrencies()[0].id : '' });
    this.createBudgetOpen.set(true);
  }

  closeCreateBudget(): void {
    if (!this.isSubmitting()) {
      this.createBudgetOpen.set(false);
    }
  }

  onDismissRequested(event: Event): void {
    if (this.isSubmitting()) {
      event.preventDefault();
    }
  }

  submitCreateBudget(): void {
    if (this.createBudgetForm.invalid) {
      this.createBudgetForm.markAllAsTouched();
      return;
    }
    const request = { month: this.month(), currencyId: this.createBudgetForm.getRawValue().currencyId };
    this.submit(this.budgetingService.createBudget(request), 'Не удалось создать бюджет.', (budget) => {
      this.createBudgetOpen.set(false);
      this.successMessage.set('Бюджет создан. Задайте лимиты по категориям');
      this.loadBudgets((budget as Budget).id);
    });
  }

  // ---- limits ----

  openAddLimit(): void {
    this.submitError.set(null);
    this.limitState.set({ categoryId: null, limit: '' });
  }

  openEditLimit(row: BudgetCategoryExecution): void {
    this.submitError.set(null);
    this.limitState.set({ categoryId: row.expenseCategoryId, limit: row.limit });
  }

  closeLimit(): void {
    if (!this.isSubmitting()) {
      this.limitState.set(null);
      this.submitError.set(null);
    }
  }

  saveLimit(value: LimitFormValue): void {
    const budget = this.selectedBudget();
    if (!budget) {
      return;
    }
    this.submit(this.budgetingService.setLimit(budget.id, value.categoryId, value.limit), 'Не удалось сохранить лимит.', (updated) => {
      this.limitState.set(null);
      this.replaceBudget(updated as Budget);
      this.successMessage.set('Лимит сохранён');
      this.loadExecution();
    });
  }

  requestRemoveLimit(row: BudgetCategoryExecution): void {
    this.submitError.set(null);
    this.confirmState.set({ action: 'remove-limit', row });
  }

  requestDeleteBudget(): void {
    this.submitError.set(null);
    this.confirmState.set({ action: 'delete-budget' });
  }

  closeConfirm(): void {
    if (!this.isSubmitting()) {
      this.confirmState.set(null);
      this.submitError.set(null);
    }
  }

  confirm(): void {
    const state = this.confirmState();
    const budget = this.selectedBudget();
    if (!state) {
      return;
    }
    if (state.action === 'remove-limit' && budget) {
      this.submit(this.budgetingService.removeLimit(budget.id, state.row.expenseCategoryId), 'Не удалось убрать лимит.', (updated) => {
        this.confirmState.set(null);
        this.replaceBudget(updated as Budget);
        this.successMessage.set('Лимит убран');
        this.loadExecution();
      });
    } else if (state.action === 'delete-budget' && budget) {
      this.submit(this.budgetingService.deleteBudget(budget.id), 'Не удалось удалить бюджет.', () => {
        this.confirmState.set(null);
        this.selectedBudgetId.set(null);
        this.successMessage.set('Бюджет удалён');
        this.loadBudgets();
      });
    } else if (state.action === 'delete-category') {
      this.submit(
        this.budgetingService.deleteCategory(state.category.id),
        'Не удалось удалить категорию: она используется в лимите бюджета. Её можно деактивировать.',
        () => {
          this.confirmState.set(null);
          this.categories.update((list) => list.filter((item) => item.id !== state.category.id));
          this.successMessage.set('Категория удалена');
        },
      );
    }
  }

  // ---- categories ----

  openCategoryForm(category: ExpenseCategory | null): void {
    this.submitError.set(null);
    this.categoryFormState.set({ category });
  }

  closeCategoryForm(): void {
    if (!this.isSubmitting()) {
      this.categoryFormState.set(null);
      this.submitError.set(null);
    }
  }

  saveCategory(value: CategoryFormValue): void {
    const state = this.categoryFormState();
    if (!state) {
      return;
    }
    const request$ = state.category
      ? this.budgetingService.updateCategory(state.category.id, value)
      : this.budgetingService.createCategory(value);
    this.submit(request$, 'Не удалось сохранить категорию.', (saved) => {
      const category = saved as ExpenseCategory;
      this.categoryFormState.set(null);
      this.categories.update((list) =>
        state.category ? list.map((item) => (item.id === category.id ? category : item)) : [...list, category],
      );
      this.successMessage.set(state.category ? 'Категория сохранена' : 'Категория добавлена');
      this.loadExecution();
    });
  }

  deactivateCategory(category: ExpenseCategory): void {
    this.actionError.set(null);
    this.budgetingService.deactivateCategory(category.id).subscribe({
      next: (updated) => {
        this.categories.update((list) => list.map((item) => (item.id === updated.id ? updated : item)));
        this.successMessage.set('Категория деактивирована');
      },
      error: (error: unknown) => this.actionError.set(extractErrorMessage(error, 'Не удалось деактивировать категорию.')),
    });
  }

  requestDeleteCategory(category: ExpenseCategory): void {
    this.submitError.set(null);
    this.confirmState.set({ action: 'delete-category', category });
  }

  // ---- slot `budgets.list` (ADR-0015 §4) ----

  onBudgetsListAction(intent: BudgetsListIntent): void {
    switch (intent.type) {
      case 'retry':
        this.loadBudgets();
        break;
      case 'retry-execution':
        this.loadExecution();
        break;
      case 'add-limit':
        this.openAddLimit();
        break;
      case 'delete-budget':
        this.requestDeleteBudget();
        break;
      case 'edit-limit':
      case 'remove-limit': {
        const row = this.execution()?.categories.find((item) => item.expenseCategoryId === intent.categoryId);
        if (row) {
          if (intent.type === 'edit-limit') {
            this.openEditLimit(row);
          } else {
            this.requestRemoveLimit(row);
          }
        }
        break;
      }
    }
  }

  private executionVm(exec: BudgetExecution): BudgetExecutionViewModel {
    const overspent = exec.totals.remaining.startsWith('-');
    const excluded = exec.excludedOperations.length;
    const budgetedPercent = percentOf(exec.totals.budgetedActual, exec.totals.limit);
    const budgetCode = this.budgetCurrencyCode();
    return {
      incompleteNotice:
        excluded > 0
          ? `Факт неполный: ${excluded} ${excluded === 1 ? 'расход не вошёл' : 'расходов не вошли'} в суммы — нет курса. Список — под таблицей.`
          : null,
      limitText: this.amount(exec.totals.limit),
      categoriesWithLimitCount: exec.categories.length,
      budgetedActualText: this.amount(exec.totals.budgetedActual),
      budgetedMeter: budgetedPercent ? { percentText: budgetedPercent, meterWidth: meterWidth(budgetedPercent) } : null,
      overspent,
      remainingTitle: overspent ? 'Перерасход' : 'Осталось',
      remainingText: `${overspent ? '−' : ''}${this.amount(overspent ? exec.totals.remaining.slice(1) : exec.totals.remaining)}`,
      remainingHint: overspent ? 'Лимиты превышены' : 'В пределах лимитов',
      remainingCellText: this.remainingLabel(exec.totals.remaining),
      actualText: this.amount(exec.totals.actual),
      unbudgetedActualText: this.amount(exec.unbudgeted.actual),
      categories: exec.categories.map((row) => this.categoryRowVm(row)),
      rateSource: exec.rateSource,
      appliedRates: exec.appliedRates.map((rate) => ({
        key: rate.fromCurrencyId + rate.operationDate,
        text: `${this.currencyCode(rate.fromCurrencyId)} → ${budgetCode} на ${rate.operationDate}: ${formatRate(rate.rate)}`,
        fallbackNote: rate.isFallback ? `(курс от ${rate.rateDate} — ближайший более ранний)` : null,
      })),
      excludedOperations: exec.excludedOperations.map((operation) => ({
        id: operation.operationId,
        text: `${operation.operationDate} · ${this.amount(operation.amount, operation.currencyId)} — ${operation.reason}`,
      })),
    };
  }

  private categoryRowVm(row: BudgetCategoryExecution): BudgetCategoryRowViewModel {
    const percent = percentOf(row.actual, row.limit);
    return {
      categoryId: row.expenseCategoryId,
      name: row.name,
      active: row.isActive,
      overspent: row.isOverspent,
      limitText: this.amount(row.limit),
      actualText: this.amount(row.actual),
      meter: percent ? { percentText: percent, meterWidth: meterWidth(percent) } : null,
      remainingText: this.remainingLabel(row.remaining),
      remainingPerDayText: this.remainingPaceLabel(row.expenseCategoryId),
      editLabel: 'Изменить лимит: ' + row.name,
      removeLabel: 'Убрать лимит: ' + row.name,
    };
  }

  // ---- display helpers ----

  /**
   * «осталось 400 USD · в день 15.38 USD» — the server amounts of the category, only formatted; null without them (past
   * month, nothing loaded) or when nothing is left (the row already says «Перерасход» or 0).
   */
  private remainingPaceLabel(categoryId: string): string | null {
    const pace = this.remainingPace().get(`${this.selectedBudgetId()}:${categoryId}`);
    if (pace === undefined || isZeroAmount(pace.toSpend)) {
      return null;
    }
    const left = `осталось ${this.amount(pace.toSpend)}`;
    return pace.perDay === null ? left : `${left} · в день ${this.amount(pace.perDay)}`;
  }

  currencyCode(id: string): string {
    return this.currencies().find((currency) => currency.id === id)?.code ?? '';
  }

  amount(value: string, currencyId?: string): string {
    const code = currencyId ? this.currencyCode(currencyId) : this.budgetCurrencyCode();
    return `${formatAmount(value, code)} ${code}`.trim();
  }

  /** «Осталось 120.00» or «Перерасход 30.00» — the sign is spelled out, not only colored. */
  remainingLabel(remaining: string): string {
    return remaining.startsWith('-') ? `Перерасход ${this.amount(remaining.slice(1))}` : this.amount(remaining);
  }

  typeNames(category: ExpenseCategory): string {
    const names = category.operationTypeIds.map((id) => this.expenseTypes().find((type) => type.id === id)?.name ?? '—');
    return names.length ? names.join(', ') : 'нет типов';
  }

  typeNameList(types: OperationType[]): string {
    return types.map((type) => type.name).join(', ');
  }

  private replaceBudget(updated: Budget): void {
    this.budgets.update((list) => list.map((budget) => (budget.id === updated.id ? updated : budget)));
  }

  private submit(request$: Observable<unknown>, fallback: string, onSuccess: (result: unknown) => void): void {
    if (this.isSubmitting()) {
      return;
    }
    this.isSubmitting.set(true);
    this.submitError.set(null);
    request$.subscribe({
      next: (result) => {
        this.isSubmitting.set(false);
        onSuccess(result);
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.submitError.set(extractErrorMessage(error, fallback));
      },
    });
  }
}
