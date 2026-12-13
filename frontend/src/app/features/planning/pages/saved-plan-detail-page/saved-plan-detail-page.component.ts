import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NgTemplateOutlet } from '@angular/common';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { EMPTY, Observable, catchError } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import {
  SavedPlan,
  SavedPlanEntryWrite,
  SavedPlanExpansion,
  SavedPlanItemStatus,
  SavedPlanRevision,
} from '../../../../data-access/financial-plans/financial-plans-api.models';
import { FinancialPlansApiService } from '../../../../data-access/financial-plans/financial-plans-api.service';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { amountValidator, formatAmount, parseAmountInput, positiveAmountValidator } from '@shared/money/money';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import {
  SAVED_PLAN_ITEM_STATUS_LABELS,
  SAVED_PLAN_SCOPE_LABELS,
  SAVED_PLAN_STATUS_LABELS,
  monthLabel,
  periodLabel,
  savedPlanActions,
  withEveryday,
  withoutEntry,
} from '../../saved/saved-plans.logic';

type Confirm = { kind: 'replace'; activeName: string } | { kind: 'archive' } | { kind: 'delete' };

/**
 * A saved financial plan (`/planning/saved/:id`, issue #80, ADR-0020 §5): parameters, lifecycle (activate with an explicit
 * replacement of the active plan, archive, approve, delete), everyday assignments of the working template, the rolling
 * forecast by month and the approved revisions. The full editor of months and links is R5 (#81).
 */
@Component({
  selector: 'app-saved-plan-detail-page',
  standalone: true,
  imports: [
    NgTemplateOutlet,
    ReactiveFormsModule,
    RouterLink,
    BadgeComponent,
    ButtonComponent,
    DialogComponent,
    EmptyStateComponent,
    ErrorStateComponent,
    FieldComponent,
    FieldControlDirective,
    IconComponent,
    LoadingStateComponent,
    SkeletonComponent,
  ],
  templateUrl: './saved-plan-detail-page.component.html',
  styleUrl: './saved-plan-detail-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SavedPlanDetailPageComponent implements OnInit {
  private readonly api = inject(FinancialPlansApiService);
  private readonly referenceData = inject(ReferenceDataApiService);
  private readonly router = inject(Router);
  private readonly formBuilder = inject(FormBuilder);

  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  /** Route param `:id`. */
  readonly id = signal('');

  readonly statusLabels = SAVED_PLAN_STATUS_LABELS;
  readonly scopeLabels = SAVED_PLAN_SCOPE_LABELS;
  readonly itemStatusLabels = SAVED_PLAN_ITEM_STATUS_LABELS;
  readonly monthLabel = monthLabel;

  readonly plan = signal<SavedPlan | null>(null);
  readonly loadError = signal<string | null>(null);
  readonly forecast = signal<SavedPlanExpansion | null>(null);
  readonly forecastError = signal<string | null>(null);
  readonly revision = signal<SavedPlanRevision | null>(null);
  readonly currencies = signal<readonly Currency[]>([]);
  readonly expenseTypes = signal<readonly OperationType[]>([]);

  readonly busy = signal(false);
  readonly actionError = signal<string | null>(null);
  readonly confirm = signal<Confirm | null>(null);
  readonly assignmentOpen = signal(false);
  readonly selectedTypes = signal<readonly string[]>([]);

  readonly actions = computed(() => savedPlanActions(this.plan()?.status ?? 'Archived'));
  readonly period = computed(() => {
    const plan = this.plan();
    return plan ? periodLabel(plan) : '';
  });
  readonly everyday = computed(() => (this.plan()?.template ?? []).filter((entry) => entry.kind === 'Everyday'));
  readonly links = computed(() => (this.plan()?.template ?? []).filter((entry) => entry.kind !== 'Everyday'));

  readonly assignmentForm = this.formBuilder.nonNullable.group({
    name: ['', [Validators.required, Validators.maxLength(200)]],
    amount: ['', [Validators.required, amountValidator, positiveAmountValidator]],
  });

  ngOnInit(): void {
    this.referenceData
      .listCurrencies({ limit: 100 })
      .pipe(catchError(() => EMPTY))
      .subscribe((page) => this.currencies.set(page.data));
    this.referenceData
      .listOperationTypes({ behaviorKind: 'Expense', limit: 100 })
      .pipe(catchError(() => EMPTY))
      .subscribe((page) => this.expenseTypes.set(page.data.filter((type) => type.isActive)));
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      this.id.set(params.get('id') ?? '');
      this.plan.set(null);
      this.forecast.set(null);
      this.revision.set(null);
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

  currencyCode(currencyId: string): string {
    return this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
  }

  money(amount: string | null): string {
    return amount === null ? '—' : formatAmount(amount, this.currencyCode(this.plan()?.currencyId ?? ''));
  }

  itemStatus(status: SavedPlanItemStatus): string {
    return this.itemStatusLabels[status] ?? status;
  }

  typeNames(ids: readonly string[]): string {
    return ids.map((id) => this.expenseTypes().find((type) => type.id === id)?.name ?? 'Тип удалён').join(', ');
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

  // ---- Everyday assignments of the template ----

  openAssignment(): void {
    this.assignmentForm.reset({ name: '', amount: '' });
    this.selectedTypes.set([]);
    this.actionError.set(null);
    this.assignmentOpen.set(true);
  }

  closeAssignment(): void {
    if (!this.busy()) {
      this.assignmentOpen.set(false);
    }
  }

  toggleType(id: string, checked: boolean): void {
    this.selectedTypes.update((ids) => (checked ? [...ids.filter((other) => other !== id), id] : ids.filter((other) => other !== id)));
  }

  addAssignment(): void {
    const plan = this.plan();
    const value = this.assignmentForm.getRawValue();
    if (!plan || this.assignmentForm.invalid || this.selectedTypes().length === 0) {
      this.assignmentForm.markAllAsTouched();
      this.actionError.set('Укажите название, сумму и хотя бы один тип расхода.');
      return;
    }
    const amount = parseAmountInput(value.amount) ?? value.amount;
    this.saveTemplate(withEveryday(plan.template, { name: value.name, amount, operationTypeIds: this.selectedTypes() }), true);
  }

  removeEntry(sourceId: string): void {
    const plan = this.plan();
    if (plan) {
      this.saveTemplate(withoutEntry(plan.template, sourceId), false);
    }
  }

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

  private saveTemplate(entries: SavedPlanEntryWrite[], closeDialog: boolean): void {
    const plan = this.plan();
    if (!plan) {
      return;
    }
    this.busy.set(true);
    this.actionError.set(null);
    this.api.setTemplate(plan.id, plan.version, entries).subscribe({
      next: (updated) => {
        this.busy.set(false);
        if (closeDialog) {
          this.assignmentOpen.set(false);
        }
        this.show(updated);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.actionError.set(extractErrorMessage(error, 'Не удалось сохранить назначения.'));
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
    this.forecastError.set(null);
    this.api.getRollingForecast(plan.id).subscribe({
      next: (forecast) => this.forecast.set(forecast),
      error: (error: unknown) => this.forecastError.set(extractErrorMessage(error, 'Не удалось рассчитать прогноз плана.')),
    });
  }
}
