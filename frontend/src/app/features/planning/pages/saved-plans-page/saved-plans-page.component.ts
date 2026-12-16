import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { EMPTY, catchError } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { SavedPlan, SavedPlanScope } from '../../../../data-access/financial-plans/financial-plans-api.models';
import { FinancialPlansApiService } from '../../../../data-access/financial-plans/financial-plans-api.service';
import { Currency } from '../../../../data-access/reference-data/reference-data-api.models';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { EmptyStateComponent } from '@shared/ui/empty-state/empty-state.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { overlapConflicts } from '../../saved/saved-plan-cabinet.logic';
import { SavedPlanOverlap } from '../../../../data-access/financial-plans/financial-plans-api.models';
import { monthLabel } from '../../saved/saved-plans.logic';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { SAVED_PLAN_SCOPE_LABELS, SAVED_PLAN_STATUS_LABELS, periodFromMonths, periodLabel } from '../../saved/saved-plans.logic';

/**
 * «Планирование → Сохранённые планы» (`/planning/saved`, issue #80, ADR-0020 §5): the saved financial plans with their
 * status and «Новый план» (name, months, currency, scope). A created plan opens on its page. Without a plan every other
 * screen works as before.
 */
@Component({
  selector: 'app-saved-plans-page',
  standalone: true,
  imports: [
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
    SelectComponent,
    SelectOptionDirective,
    SkeletonComponent,
  ],
  template: `
    <div class="page">
      <header class="screen-header">
        <div class="screen-header__text">
          <h1 class="screen-header__title">Сохранённые планы</h1>
        </div>
        <div class="screen-header__actions">
          <app-button variant="primary" (click)="openCreate()"><app-icon name="plus" [size]="18" /> Новый план</app-button>
        </div>
      </header>

      @if (loading() && plans() === null) {
        <app-loading-state label="Загрузка планов…">
          <app-skeleton height="56px" />
          <app-skeleton height="56px" />
        </app-loading-state>
      } @else if (loadError(); as error) {
        <app-error-state [message]="error" (retry)="load()" />
      } @else if (plans(); as list) {
        @if (list.length === 0) {
          <app-empty-state title="Сохранённых планов нет" />
        } @else {
          <ul class="saved-list" aria-label="Сохранённые планы">
            @for (plan of list; track plan.id) {
              <li>
                <a class="saved-item" [routerLink]="['/planning/saved', plan.id]" [attr.data-plan-id]="plan.id">
                  <span class="saved-item__name">{{ plan.name }}</span>
                  <app-badge [tone]="plan.status === 'Open' ? 'success' : 'neutral'">{{ statusLabels[plan.status] }}</app-badge>
                  @if (plan.overlaps.length > 0) {
                    <app-badge tone="danger" data-plan-overlap>Пересечение</app-badge>
                  }
                  <span class="saved-item__meta muted small">
                    {{ period(plan) }} · {{ currencyCode(plan.currencyId) }} · {{ scopeLabels[plan.scope] }}
                  </span>
                </a>
              </li>
            }
          </ul>
        }
      }

      <app-dialog [open]="createOpen()" titleText="Новый финансовый план" size="md" (dismissRequested)="onDismissRequested($event)" (closed)="closeCreate()">
        @if (createOpen()) {
          <form class="entity-form" [formGroup]="form" (ngSubmit)="create()" novalidate>
            <app-field label="Название" [required]="true">
              <input appFieldControl type="text" maxlength="200" formControlName="name" />
            </app-field>
            <div class="form-row">
              <app-field label="С месяца" [required]="true">
                <input appFieldControl type="month" formControlName="fromMonth" />
              </app-field>
              <app-field label="По месяц" [required]="true">
                <input appFieldControl type="month" formControlName="toMonth" />
              </app-field>
            </div>
            <app-field label="Валюта" [required]="true">
              <app-select formControlName="currencyId" placeholder="— выберите валюту —">
                @for (currency of currencies(); track currency.id) {
                  <app-select-option [value]="currency.id" [label]="currency.code" />
                }
              </app-select>
            </app-field>
            <app-field label="Область">
              <app-select formControlName="scope">
                <app-select-option value="SpendableIncluded" [label]="scopeLabels.SpendableIncluded" />
                <app-select-option value="IncludedInTotal" [label]="scopeLabels.IncludedInTotal" />
              </app-select>
            </app-field>
            @if (submitConflicts(); as conflicts) {
              <ul class="overlap" role="alert" data-overlap>
                @for (conflict of conflicts; track conflict.planId) {
                  <li>
                    Пересекается с «{{ conflict.name }}» за {{ monthsText(conflict.months) }}
                    <a [routerLink]="['/planning/saved', conflict.planId]" data-overlap-open>Открыть план</a>
                  </li>
                }
              </ul>
            } @else if (submitError()) {
              <p class="form-error" role="alert">{{ submitError() }}</p>
            }
            <div class="form-actions">
              <app-button type="submit" variant="primary" [loading]="isSubmitting()" loadingText="Сохранение…">Создать</app-button>
              <app-button type="button" variant="secondary" (click)="closeCreate()">Отмена</app-button>
            </div>
          </form>
        }
      </app-dialog>
    </div>
  `,
  styleUrl: './saved-plans-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SavedPlansPageComponent implements OnInit {
  private readonly api = inject(FinancialPlansApiService);
  private readonly referenceData = inject(ReferenceDataApiService);
  private readonly router = inject(Router);
  private readonly formBuilder = inject(FormBuilder);

  readonly statusLabels = SAVED_PLAN_STATUS_LABELS;
  readonly scopeLabels = SAVED_PLAN_SCOPE_LABELS;
  readonly period = periodLabel;

  readonly plans = signal<SavedPlan[] | null>(null);
  readonly loading = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly currencies = signal<readonly Currency[]>([]);

  readonly createOpen = signal(false);
  readonly isSubmitting = signal(false);
  readonly submitError = signal<string | null>(null);
  /** `409 financial-plan-period-overlap` of the create: the conflicting plans and their months (ADR-0025 §1). */
  readonly submitConflicts = signal<SavedPlanOverlap[] | null>(null);

  readonly form = this.formBuilder.nonNullable.group({
    name: ['', [Validators.required, Validators.maxLength(200)]],
    fromMonth: ['', Validators.required],
    toMonth: ['', Validators.required],
    currencyId: ['', Validators.required],
    scope: ['SpendableIncluded' as SavedPlanScope],
  });

  ngOnInit(): void {
    this.referenceData
      .listCurrencies({ limit: 100 })
      .pipe(catchError(() => EMPTY))
      .subscribe((page) => this.currencies.set(page.data));
    this.load();
  }

  load(): void {
    this.loading.set(true);
    this.loadError.set(null);
    this.api.list().subscribe({
      next: (plans) => {
        this.plans.set(plans);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить планы.'));
        this.loading.set(false);
      },
    });
  }

  currencyCode(currencyId: string): string {
    return this.currencies().find((currency) => currency.id === currencyId)?.code ?? '';
  }

  openCreate(): void {
    this.form.reset({ name: '', fromMonth: '', toMonth: '', currencyId: this.currencies()[0]?.id ?? '', scope: 'SpendableIncluded' });
    this.submitError.set(null);
    this.submitConflicts.set(null);
    this.createOpen.set(true);
  }

  closeCreate(): void {
    if (!this.isSubmitting()) {
      this.createOpen.set(false);
    }
  }

  onDismissRequested(event: Event): void {
    if (this.isSubmitting()) {
      event.preventDefault();
    }
  }

  monthsText(months: readonly string[]): string {
    return months.length === 1 ? monthLabel(months[0]) : `${monthLabel(months[0])} – ${monthLabel(months[months.length - 1])}`;
  }

  create(): void {
    const value = this.form.getRawValue();
    const period = periodFromMonths(value.fromMonth, value.toMonth);
    if (this.form.invalid || period === null || value.name.trim().length === 0) {
      this.form.markAllAsTouched();
      this.submitError.set('Заполните название, месяцы и валюту.');
      return;
    }
    this.isSubmitting.set(true);
    this.submitError.set(null);
    this.submitConflicts.set(null);
    this.api.create({ name: value.name.trim(), ...period, currencyId: value.currencyId, scope: value.scope }).subscribe({
      next: (plan) => {
        this.isSubmitting.set(false);
        this.createOpen.set(false);
        // A new plan is empty — its cabinet starts in the editor (#116).
        void this.router.navigate(['/planning/saved', plan.id], { queryParams: { tab: 'editor' } });
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.submitConflicts.set(overlapConflicts(error));
        this.submitError.set(extractErrorMessage(error, 'Не удалось создать план.'));
      },
    });
  }
}
