import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { EMPTY, Observable, Subject, Subscription, catchError, map, of, switchMap } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import {
  SavedPlan,
  SavedPlanEntryWrite,
  SavedPlanItemStatus,
  SavedPlanMatrix,
  SavedPlanRevision,
} from '../../../../data-access/financial-plans/financial-plans-api.models';
import { FinancialPlansApiService } from '../../../../data-access/financial-plans/financial-plans-api.service';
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
import { SavedPlanLookups } from '../../saved/saved-plan-lookups.service';
import {
  SAVED_PLAN_ITEM_STATUS_LABELS,
  SAVED_PLAN_SCOPE_LABELS,
  SAVED_PLAN_STATUS_LABELS,
  monthLabel,
  periodLabel,
  savedPlanActions,
} from '../../saved/saved-plans.logic';

/** The plan a command acts on: the id and the version of the plan shown when the command was asked. */
interface PlanTarget {
  id: string;
  version: number;
}

type Confirm =
  | { kind: 'replace'; activeName: string; target: PlanTarget }
  | { kind: 'archive'; target: PlanTarget }
  | { kind: 'delete'; target: PlanTarget };

/** What a matrix is asked for: the plan (id + version) and the baseline revision (null — the latest). */
interface MatrixKey {
  id: string;
  version: number;
  revision: number | null;
}

type MatrixResult = { key: MatrixKey; matrix: SavedPlanMatrix } | { key: MatrixKey; error: string };

type CabinetTab = 'matrix' | 'editor' | 'revisions';

const CABINET_TABS: readonly TabDefinition[] = [
  { id: 'matrix', label: 'Матрица' },
  { id: 'editor', label: 'Редактор' },
  { id: 'revisions', label: 'Ревизии' },
];

/** `?revision=N` of the URL: a positive whole number, anything else — the latest revision. */
function parseRevision(value: string | null): number | null {
  const number = value !== null && /^\d+$/.test(value) ? Number(value) : 0;
  return number > 0 ? number : null;
}

/**
 * The cabinet of a saved financial plan (`/planning/saved/:id`, issues #80/#81, ADR-0020 §5–6): parameters and lifecycle
 * (activate with an explicit replacement of the active plan, approve, archive, delete), and three views — «Матрица» (plan/fact
 * matrix of every month with the baseline revision, drill-down and the reconciliation with the main page), «Редактор» (the month
 * template and the overrides of a month, links to existing sources) and «Ревизии» (the approved revisions). Every amount comes
 * from the API (ADR-0011 p.9).
 *
 * Consistency with the route (release blocker #100): the URL is the source of truth — `:id` the plan, `?revision` the baseline.
 * Every load goes through `switchMap` (a newer request cancels the older one) and an answer is applied only when it is for
 * the plan and the baseline of the route at that moment; a matrix of another plan, period or baseline is never shown. A
 * command is offered only for the plan of the route once it is loaded (`ready`), carries that plan's id and version, and its
 * answer is applied only to the same plan; a switch of the plan cancels the commands and the confirmation of the previous one.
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
  providers: [SavedPlanLookups],
  templateUrl: './saved-plan-detail-page.component.html',
  styleUrl: './saved-plan-detail-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SavedPlanDetailPageComponent implements OnInit {
  private readonly api = inject(FinancialPlansApiService);
  private readonly lookups = inject(SavedPlanLookups);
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
  /** A load of the plan of the route is in flight (the first one or a reload after a command). */
  readonly planLoading = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly matrix = signal<SavedPlanMatrix | null>(null);
  readonly matrixError = signal<string | null>(null);
  /** The baseline revision of the URL (`?revision`); null — the latest. */
  readonly baselineRevision = signal<number | null>(null);
  readonly revision = signal<SavedPlanRevision | null>(null);

  readonly currencies = this.lookups.currencies;
  readonly expenseTypes = this.lookups.expenseTypes;
  readonly sources = this.lookups.sources;
  readonly sourcesState = this.lookups.status;

  readonly busy = signal(false);
  readonly actionError = signal<string | null>(null);
  readonly editorError = signal<string | null>(null);
  readonly editorSaved = signal(0);
  readonly confirm = signal<Confirm | null>(null);

  /** The plan shown is the plan of the route and no load of it is in flight — only then a command can be sent. */
  readonly ready = computed(() => {
    const plan = this.plan();
    return plan !== null && plan.id === this.id() && !this.planLoading();
  });
  /** Commands are unavailable: one is running, or the plan is not the consistent plan of the route. */
  readonly locked = computed(() => this.busy() || !this.ready());

  readonly actions = computed(() => savedPlanActions(this.plan()?.status ?? 'Archived'));
  readonly period = computed(() => {
    const plan = this.plan();
    return plan ? periodLabel(plan) : '';
  });
  readonly planCurrencyCode = computed(() => this.currencyCode(this.plan()?.currencyId ?? ''));

  private readonly planRequests = new Subject<string>();
  private readonly matrixRequests = new Subject<MatrixKey | null>();
  private readonly revisionRequests = new Subject<{ id: string; number: number } | null>();
  /** The commands of the plan shown; cancelled when the route switches to another plan. */
  private commands = new Subscription();
  /** The last matrix did not match the plan (another period/baseline): its retry reloads the plan as well. */
  private matrixMismatch = false;

  ngOnInit(): void {
    this.lookups.load();
    this.destroyRef.onDestroy(() => this.commands.unsubscribe());

    this.planRequests
      .pipe(
        switchMap((id) =>
          this.api.get(id).pipe(
            map((plan) => ({ id, plan, error: null as string | null })),
            catchError((error: unknown) => of({ id, plan: null, error: extractErrorMessage(error, 'Не удалось загрузить план.') })),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(({ id, plan, error }) => {
        if (id !== this.id()) {
          return;
        }
        this.planLoading.set(false);
        if (plan && plan.id === id) {
          this.show(plan);
        } else {
          this.plan.set(null);
          this.matrix.set(null);
          this.loadError.set(error ?? 'Не удалось загрузить план.');
        }
      });

    this.matrixRequests
      .pipe(
        switchMap((key) =>
          key === null
            ? EMPTY
            : this.api.getMatrix(key.id, key.revision).pipe(
                map((matrix): MatrixResult => ({ key, matrix })),
                catchError((error: unknown) => of<MatrixResult>({ key, error: extractErrorMessage(error, 'Не удалось рассчитать матрицу плана.') })),
              ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => this.applyMatrix(result));

    this.revisionRequests
      .pipe(
        switchMap((request) =>
          request === null
            ? EMPTY
            : this.api.getRevision(request.id, request.number).pipe(
                map((revision) => ({ id: request.id, revision })),
                catchError((error: unknown) => {
                  this.actionError.set(extractErrorMessage(error, 'Не удалось загрузить ревизию.'));
                  return EMPTY;
                }),
              ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(({ id, revision }) => {
        if (id === this.id() && revision.financialPlanId === id) {
          this.revision.set(revision);
        }
      });

    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((query) => {
      const tab = query.get('tab');
      this.activeTab.set(tab === 'editor' || tab === 'revisions' ? tab : 'matrix');
      this.useBaseline(parseRevision(query.get('revision')));
    });
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const id = params.get('id') ?? '';
      if (id !== this.id() || (this.plan() === null && !this.planLoading())) {
        this.switchTo(id);
      }
    });
  }

  /** (Re)loads the plan of the route; the matrix follows the loaded plan. */
  load(): void {
    this.loadError.set(null);
    this.planLoading.set(true);
    this.planRequests.next(this.id());
  }

  /** Retry of the matrix: a matrix that did not match the plan reloads the plan too. */
  loadMatrix(): void {
    if (this.matrixMismatch) {
      this.matrixMismatch = false;
      this.matrixError.set(null);
      this.load();
    } else {
      this.requestMatrix();
    }
  }

  retryLookups(): void {
    this.lookups.load();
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

  /** The baseline is the URL's: the choice goes to the history (back/forward, reload keep it). */
  chooseBaseline(number: number | null): void {
    this.useBaseline(number);
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { revision: number },
      queryParamsHandling: 'merge',
    });
  }

  currencyCode(currencyId: string): string {
    return this.lookups.currencyCode(currencyId);
  }

  money(amount: string | null): string {
    return amount === null ? '—' : formatAmount(amount, this.planCurrencyCode());
  }

  itemStatus(status: SavedPlanItemStatus): string {
    return this.itemStatusLabels[status] ?? status;
  }

  // ---- Lifecycle ----

  activate(): void {
    const target = this.target();
    if (!target) {
      return;
    }
    this.actionError.set(null);
    this.busy.set(true);
    // Another active plan is replaced only after an explicit confirmation (ADR-0020 §5).
    this.track(
      this.api.list().subscribe({
        next: (plans) => {
          this.busy.set(false);
          if (!this.isCurrent(target)) {
            return;
          }
          const active = plans.find((other) => other.status === 'Active' && other.id !== target.id);
          if (active) {
            this.confirm.set({ kind: 'replace', activeName: active.name, target });
          } else {
            this.run(this.api.activate(target.id, target.version));
          }
        },
        error: (error: unknown) => {
          this.busy.set(false);
          this.actionError.set(extractErrorMessage(error, 'Не удалось активировать план.'));
        },
      }),
    );
  }

  approve(): void {
    const target = this.target();
    if (!target) {
      return;
    }
    this.busy.set(true);
    this.actionError.set(null);
    this.track(
      this.api.approve(target.id, target.version).subscribe({
        next: (revision) => {
          this.busy.set(false);
          if (revision.financialPlanId !== this.id()) {
            return;
          }
          // The baseline stays the URL's: «latest» moves to the new revision by itself, a chosen one is kept.
          this.revision.set(revision);
          this.load();
        },
        error: (error: unknown) => {
          this.busy.set(false);
          this.actionError.set(extractErrorMessage(error, 'Не удалось утвердить план.'));
        },
      }),
    );
  }

  /** Asks to confirm archiving or deleting the plan shown. */
  ask(kind: 'archive' | 'delete'): void {
    const target = this.target();
    if (target) {
      this.actionError.set(null);
      this.confirm.set({ kind, target });
    }
  }

  confirmAction(): void {
    const confirm = this.confirm();
    if (!confirm || this.busy()) {
      return;
    }
    const { target } = confirm;
    if (!this.isCurrent(target)) {
      // The plan changed since the question was asked (another plan, a newer version): ask again.
      this.confirm.set(null);
      return;
    }
    if (confirm.kind === 'replace') {
      this.run(this.api.activate(target.id, target.version, true));
    } else if (confirm.kind === 'archive') {
      this.run(this.api.archive(target.id, target.version));
    } else {
      this.busy.set(true);
      this.actionError.set(null);
      this.track(
        this.api.delete(target.id, target.version).subscribe({
          next: () => {
            this.busy.set(false);
            this.confirm.set(null);
            if (target.id === this.id()) {
              void this.router.navigate(['/planning/saved']);
            }
          },
          error: (error: unknown) => {
            this.busy.set(false);
            this.actionError.set(extractErrorMessage(error, 'Не удалось удалить план.'));
          },
        }),
      );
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
    const target = this.target();
    if (target) {
      this.save(this.api.setTemplate(target.id, target.version, entries));
    }
  }

  saveMonth(write: SavedPlanMonthWrite): void {
    const target = this.target();
    if (target) {
      this.save(this.api.setMonth(target.id, write.month, target.version, write.entries));
    }
  }

  // ---- Revisions ----

  dismissRevision(): void {
    this.revision.set(null);
  }

  openRevision(number: number): void {
    const plan = this.plan();
    if (plan && plan.id === this.id()) {
      this.revisionRequests.next({ id: plan.id, number });
    }
  }

  private save(command: Observable<SavedPlan>): void {
    this.busy.set(true);
    this.editorError.set(null);
    this.track(
      command.subscribe({
        next: (updated) => {
          this.busy.set(false);
          if (updated.id !== this.id()) {
            return;
          }
          this.editorSaved.update((count) => count + 1);
          this.show(updated);
        },
        error: (error: unknown) => {
          this.busy.set(false);
          this.editorError.set(extractErrorMessage(error, 'Не удалось сохранить план.'));
        },
      }),
    );
  }

  private run(command: Observable<SavedPlan>): void {
    this.busy.set(true);
    this.actionError.set(null);
    this.track(
      command.subscribe({
        next: (plan) => {
          this.busy.set(false);
          this.confirm.set(null);
          if (plan.id === this.id()) {
            this.show(plan);
          }
        },
        error: (error: unknown) => {
          this.busy.set(false);
          this.actionError.set(extractErrorMessage(error, 'Не удалось выполнить действие.'));
        },
      }),
    );
  }

  /** The route switched to another plan (or back): nothing of the previous one stays, its commands are cancelled. */
  private switchTo(id: string): void {
    this.commands.unsubscribe();
    this.commands = new Subscription();
    this.id.set(id);
    this.plan.set(null);
    this.matrix.set(null);
    this.matrixError.set(null);
    this.matrixMismatch = false;
    this.revision.set(null);
    this.confirm.set(null);
    this.busy.set(false);
    this.actionError.set(null);
    this.editorError.set(null);
    this.matrixRequests.next(null);
    this.revisionRequests.next(null);
    this.load();
  }

  private useBaseline(number: number | null): void {
    if (number === this.baselineRevision()) {
      return;
    }
    this.baselineRevision.set(number);
    if (this.ready()) {
      this.requestMatrix();
    }
  }

  private show(plan: SavedPlan): void {
    this.plan.set(plan);
    this.requestMatrix();
  }

  /** Asks for the matrix of the plan shown and the baseline of the URL; the stale one is hidden at once. */
  private requestMatrix(): void {
    const plan = this.plan();
    if (!plan || plan.id !== this.id()) {
      return;
    }
    this.matrix.set(null);
    this.matrixError.set(null);
    this.matrixMismatch = false;
    this.matrixRequests.next({ id: plan.id, version: plan.version, revision: this.baselineRevision() });
  }

  private applyMatrix(result: MatrixResult): void {
    const plan = this.plan();
    const { key } = result;
    if (!plan || key.id !== this.id() || key.id !== plan.id || key.version !== plan.version || key.revision !== this.baselineRevision()) {
      return;
    }
    if ('error' in result) {
      this.matrixError.set(result.error);
      return;
    }
    const { matrix } = result;
    const expectedBaseline = key.revision ?? (plan.latestRevision > 0 ? plan.latestRevision : null);
    const consistent =
      matrix.planId === plan.id && matrix.from === plan.from && matrix.to === plan.to && (matrix.baseline?.number ?? null) === expectedBaseline;
    if (consistent) {
      this.matrix.set(matrix);
    } else {
      this.matrixMismatch = true;
      this.matrixError.set('Матрица рассчитана для другой версии плана.');
    }
  }

  /** The plan a command may act on now: the loaded plan of the route, no command running. */
  private target(): PlanTarget | null {
    const plan = this.plan();
    return plan && this.ready() && !this.busy() ? { id: plan.id, version: plan.version } : null;
  }

  private isCurrent(target: PlanTarget): boolean {
    const plan = this.plan();
    return this.ready() && plan !== null && plan.id === target.id && plan.version === target.version;
  }

  private track(subscription: Subscription): void {
    this.commands.add(subscription);
  }
}
