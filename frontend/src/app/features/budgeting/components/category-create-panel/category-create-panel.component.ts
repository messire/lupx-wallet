import { ChangeDetectionStrategy, Component, OnInit, inject, output, signal } from '@angular/core';
import { forkJoin } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { ExpenseCategory } from '../../../../data-access/budgeting/budgeting-api.models';
import { BudgetingApiService } from '../../../../data-access/budgeting/budgeting-api.service';
import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import { OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { PlanSourceCreatePanel, PlanSourceCreated } from '@shared/plan-sources/plan-source-create';
import { readAllPages } from '@shared/pagination/cursor-page';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { CategoryFormComponent, CategoryFormValue } from '../category-form/category-form.component';

/**
 * «Новая категория бюджета» inside the saved plan's dialog (#116, ADR-0025 §4): the budgets page's own category form and
 * `POST /expense-categories`. The limit of a month is set afterwards by the existing budget command of that month (the
 * plan links the category by its id — `BudgetCategory`, resolved per month by R1b).
 */
@Component({
  selector: 'app-category-create-panel',
  standalone: true,
  imports: [ErrorStateComponent, LoadingStateComponent, SkeletonComponent, CategoryFormComponent],
  template: `
    @if (lookupsError(); as error) {
      <app-error-state [message]="error" (retry)="load()" />
    } @else if (!ready()) {
      <app-loading-state label="Загрузка…"><app-skeleton height="160px" /></app-loading-state>
    } @else {
      <app-category-form
        [expenseTypes]="expenseTypes()"
        [categories]="categories()"
        [isSubmitting]="submitting()"
        [errorMessage]="error()"
        (save)="create($event)"
        (cancel)="cancelled.emit()"
      />
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CategoryCreatePanelComponent implements OnInit, PlanSourceCreatePanel {
  private readonly budgeting = inject(BudgetingApiService);
  private readonly operationTypes = inject(OperationTypesStore);

  readonly created = output<PlanSourceCreated>();
  readonly outcomeUnknown = output<string>();
  readonly cancelled = output<void>();

  readonly ready = signal(false);
  readonly lookupsError = signal<string | null>(null);
  readonly expenseTypes = signal<OperationType[]>([]);
  readonly categories = signal<ExpenseCategory[]>([]);
  readonly submitting = signal(false);
  readonly error = signal<string | null>(null);

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.lookupsError.set(null);
    forkJoin({
      categories: readAllPages((cursor) => this.budgeting.listCategories({ includeInactive: true, limit: 100, cursor })),
      types: this.operationTypes.page(),
    }).subscribe({
      next: ({ categories, types }) => {
        this.categories.set(categories);
        this.expenseTypes.set(types.data.filter((type) => type.behaviorKind === 'Expense'));
        this.ready.set(true);
      },
      error: (error: unknown) => this.lookupsError.set(extractErrorMessage(error, 'Не удалось загрузить категории и типы расходов.')),
    });
  }

  create(value: CategoryFormValue): void {
    if (this.submitting()) {
      return;
    }
    this.submitting.set(true);
    this.error.set(null);
    this.budgeting.createCategory(value).subscribe({
      next: (category) => {
        this.submitting.set(false);
        this.created.emit({ id: category.id, name: category.name });
      },
      error: (error: unknown) => {
        this.submitting.set(false);
        const status = (error as { status?: number } | null)?.status;
        if (status === 0 || status === 502 || status === 503 || status === 504) {
          this.outcomeUnknown.emit('Ответ не получен');
        } else {
          this.error.set(extractErrorMessage(error, 'Не удалось сохранить категорию.'));
        }
      },
    });
  }
}
