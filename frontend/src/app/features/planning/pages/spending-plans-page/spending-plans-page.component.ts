import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { SpendingPlansReport } from '../../../../data-access/spending-plans/spending-plans-api.models';
import { SpendingPlansApiService } from '../../../../data-access/spending-plans/spending-plans-api.service';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { SpendingPlansListComponent } from '../../components/spending-plans-list/spending-plans-list.component';
import {
  SpendingAvailableRequest,
  SpendingPlanFormComponent,
} from '../../components/spending-plan-form/spending-plan-form.component';
import { SpendingPlanFormValue, buildSpendingPlanCreate } from '../../spending/spending-plan-form.logic';
import { SpendingAvailableLoader } from '../../spending/spending-available-loader';
import { SpendingPlanLookups } from '../../spending/spending-plan-lookups.service';
import { buildSpendingPlansListViewModel } from '../../spending/spending-plans.builder';
import { SpendingPlansListIntent, SpendingPlansListViewModel } from '../../view-models/spending-plans-list.view-model';

/**
 * «Планирование → Планы расходов» (`/planning/spending`, issue #67, ADR-0019 §11): the plans by status (slot
 * `planning.spending-list`) and «Новый план». A created plan opens on its detail page.
 */
@Component({
  selector: 'app-spending-plans-page',
  standalone: true,
  imports: [ThemeSlotComponent, ButtonComponent, DialogComponent, IconComponent, SpendingPlanFormComponent],
  providers: [SpendingPlanLookups, SpendingAvailableLoader],
  template: `
    <div class="page">
      <header class="screen-header">
        <div class="screen-header__text">
          <h1 class="screen-header__title">Планы расходов</h1>
        </div>
        <div class="screen-header__actions">
          <app-button variant="primary" (click)="openCreate()"><app-icon name="plus" [size]="18" /> Новый план</app-button>
        </div>
      </header>

      <lw-theme-slot name="planning.spending-list" [fallback]="listRenderer" [vm]="vm()" (action)="onAction($event)" />

      <app-dialog [open]="createOpen()" titleText="Новый план расходов" size="md" (dismissRequested)="onDismissRequested($event)" (closed)="closeCreate()">
        @if (createOpen()) {
          <app-spending-plan-form
            [currencies]="lookups.currencies()"
            [wallets]="lookups.wallets()"
            [available]="available.state()"
            [isSubmitting]="isSubmitting()"
            [errorMessage]="submitError()"
            (availableRequested)="requestAvailable($event)"
            (save)="create($event)"
            (cancel)="closeCreate()"
          />
        }
      </app-dialog>
    </div>
  `,
  styleUrl: './spending-plans-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpendingPlansPageComponent implements OnInit {
  private readonly api = inject(SpendingPlansApiService);
  private readonly router = inject(Router);
  protected readonly lookups = inject(SpendingPlanLookups);
  protected readonly available = inject(SpendingAvailableLoader);

  /** Default renderer of slot `planning.spending-list` (ADR-0015 §4). */
  readonly listRenderer = SpendingPlansListComponent;

  private readonly report = signal<SpendingPlansReport | null>(null);
  private readonly loading = signal(false);
  private readonly loadError = signal<string | null>(null);

  readonly createOpen = signal(false);
  readonly isSubmitting = signal(false);
  readonly submitError = signal<string | null>(null);

  readonly vm = computed<SpendingPlansListViewModel>(() =>
    buildSpendingPlansListViewModel({ loading: this.loading(), error: this.loadError(), report: this.report() }, this.lookups.currencyCode),
  );

  ngOnInit(): void {
    this.lookups.loadCurrencies();
    this.load();
  }

  load(): void {
    this.loading.set(true);
    this.loadError.set(null);
    this.api.getReport().subscribe({
      next: (report) => {
        this.report.set(report);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить планы расходов.'));
        this.loading.set(false);
      },
    });
  }

  onAction(intent: SpendingPlansListIntent): void {
    if (intent.type === 'retry') {
      this.load();
    } else {
      this.openCreate();
    }
  }

  openCreate(): void {
    this.lookups.ensureWallets();
    this.available.reset();
    this.submitError.set(null);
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

  requestAvailable(request: SpendingAvailableRequest): void {
    this.available.load(request);
  }

  create(value: SpendingPlanFormValue): void {
    this.isSubmitting.set(true);
    this.submitError.set(null);
    this.api.create(buildSpendingPlanCreate(value)).subscribe({
      next: (plan) => {
        this.isSubmitting.set(false);
        this.createOpen.set(false);
        void this.router.navigate(['/planning/spending', plan.id]);
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.submitError.set(extractErrorMessage(error, 'Не удалось создать план.'));
      },
    });
  }
}
