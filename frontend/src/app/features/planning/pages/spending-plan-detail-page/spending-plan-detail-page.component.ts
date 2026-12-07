import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable, Subscription, map } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { SpendingPlanPacing, SpendingPlanUpdateRequest } from '../../../../data-access/spending-plans/spending-plans-api.models';
import { SpendingPlansApiService } from '../../../../data-access/spending-plans/spending-plans-api.service';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { ToastComponent } from '@shared/ui/toast/toast.component';
import { SpendingPlanDetailComponent } from '../../components/spending-plan-detail/spending-plan-detail.component';
import { SpendingAvailableRequest, SpendingPlanFormComponent } from '../../components/spending-plan-form/spending-plan-form.component';
import { SpendingAvailableLoader } from '../../spending/spending-available-loader';
import { SpendingPlanFormValue, buildSpendingPlanUpdate } from '../../spending/spending-plan-form.logic';
import { SpendingPlanLookups } from '../../spending/spending-plan-lookups.service';
import { buildSpendingPlanDetailViewModel } from '../../spending/spending-plans.builder';
import { SpendingPlanDetailIntent, SpendingPlanDetailViewModel } from '../../view-models/spending-plan-detail.view-model';

/** Confirmation the page is waiting for. */
type Confirm =
  | { readonly kind: 'recalculate'; readonly request: SpendingPlanUpdateRequest }
  | { readonly kind: 'finish' }
  | { readonly kind: 'delete' };

/**
 * Detail of a spending plan (`/planning/spending/:id`, issue #67, ADR-0019 §8, §11): the read model in slot
 * `planning.spending-detail`, and the actions — edit (a change of anything but the name asks to confirm the
 * recalculation and sends `confirmRecalculation`), early finish of an active plan, delete; each with a confirmation.
 */
@Component({
  selector: 'app-spending-plan-detail-page',
  standalone: true,
  imports: [RouterLink, ThemeSlotComponent, ButtonComponent, DialogComponent, IconComponent, SpendingPlanFormComponent, ToastComponent],
  providers: [SpendingPlanLookups, SpendingAvailableLoader],
  templateUrl: './spending-plan-detail-page.component.html',
  styleUrl: './spending-plan-detail-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpendingPlanDetailPageComponent {
  private readonly api = inject(SpendingPlansApiService);
  private readonly router = inject(Router);
  protected readonly lookups = inject(SpendingPlanLookups);
  protected readonly available = inject(SpendingAvailableLoader);

  /** Default renderer of slot `planning.spending-detail` (ADR-0015 §4). */
  readonly detailRenderer = SpendingPlanDetailComponent;

  private planId = '';
  private request: Subscription | null = null;
  readonly pacing = signal<SpendingPlanPacing | null>(null);
  private readonly loading = signal(false);
  private readonly loadError = signal<string | null>(null);

  readonly editOpen = signal(false);
  readonly confirm = signal<Confirm | null>(null);
  readonly isSubmitting = signal(false);
  readonly submitError = signal<string | null>(null);
  readonly successMessage = signal<string | null>(null);

  readonly plan = computed(() => this.pacing()?.summary.plan ?? null);
  readonly title = computed(() => this.plan()?.name ?? 'План расходов');

  readonly vm = computed<SpendingPlanDetailViewModel>(() =>
    buildSpendingPlanDetailViewModel({ loading: this.loading(), error: this.loadError(), pacing: this.pacing() }, { codeOf: this.lookups.currencyCode }),
  );

  constructor() {
    this.lookups.loadCurrencies();
    inject(ActivatedRoute)
      .paramMap.pipe(
        map((params) => params.get('id') ?? ''),
        takeUntilDestroyed(),
      )
      .subscribe((id) => {
        if (id !== this.planId) {
          this.planId = id;
          this.pacing.set(null);
          this.load();
        }
      });
  }

  load(): void {
    this.request?.unsubscribe();
    this.loading.set(true);
    this.loadError.set(null);
    this.request = this.api.getPacing(this.planId).subscribe({
      next: (pacing) => {
        this.pacing.set(pacing);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.loadError.set(extractErrorMessage(error, 'Не удалось загрузить план.'));
        this.loading.set(false);
      },
    });
  }

  onAction(intent: SpendingPlanDetailIntent): void {
    if (intent.type === 'retry') {
      this.load();
    }
  }

  openEdit(): void {
    this.lookups.ensureWallets();
    this.available.reset();
    this.submitError.set(null);
    this.editOpen.set(true);
  }

  closeEdit(): void {
    if (!this.isSubmitting()) {
      this.editOpen.set(false);
    }
  }

  requestAvailable(request: SpendingAvailableRequest): void {
    this.available.load(request);
  }

  /** Name only — saved at once; a base change — after «Показатели плана будут пересчитаны…» (ADR-0019 §8). */
  save(value: SpendingPlanFormValue): void {
    const plan = this.plan();
    if (!plan) {
      return;
    }
    const request = buildSpendingPlanUpdate(plan, value);
    if (!request) {
      this.editOpen.set(false);
      return;
    }
    if (request.confirmRecalculation) {
      this.submitError.set(null);
      this.confirm.set({ kind: 'recalculate', request });
      return;
    }
    this.update(request, () => this.editOpen.set(false));
  }

  requestFinish(): void {
    this.submitError.set(null);
    this.confirm.set({ kind: 'finish' });
  }

  requestDelete(): void {
    this.submitError.set(null);
    this.confirm.set({ kind: 'delete' });
  }

  closeConfirm(): void {
    if (!this.isSubmitting()) {
      this.confirm.set(null);
    }
  }

  onDismissRequested(event: Event): void {
    if (this.isSubmitting()) {
      event.preventDefault();
    }
  }

  confirmAction(): void {
    const confirm = this.confirm();
    if (!confirm) {
      return;
    }
    switch (confirm.kind) {
      case 'recalculate':
        this.update(confirm.request, () => {
          this.confirm.set(null);
          this.editOpen.set(false);
        });
        break;
      case 'finish':
        this.run(this.api.finish(this.planId), 'Не удалось завершить план.', () => {
          this.confirm.set(null);
          this.successMessage.set('План завершён');
          this.load();
        });
        break;
      case 'delete':
        this.run(this.api.delete(this.planId), 'Не удалось удалить план.', () => {
          this.confirm.set(null);
          void this.router.navigate(['/planning/spending']);
        });
        break;
    }
  }

  private update(request: SpendingPlanUpdateRequest, done: () => void): void {
    this.run(this.api.update(this.planId, request), 'Не удалось сохранить план.', () => {
      done();
      this.successMessage.set('План сохранён');
      this.load();
    });
  }

  private run<T>(source: Observable<T>, errorText: string, done: () => void): void {
    this.isSubmitting.set(true);
    this.submitError.set(null);
    source.subscribe({
      next: () => {
        this.isSubmitting.set(false);
        done();
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.submitError.set(extractErrorMessage(error, errorText));
      },
    });
  }
}
