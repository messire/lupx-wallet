import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { EMPTY, Observable, Subject, Subscription, catchError, map, of, switchMap, tap } from 'rxjs';
import { extractErrorMessage } from '../../../../core/http/problem-details';
import {
  SavedPlan,
  SavedPlanEntryKind,
  SavedPlanEntryWrite,
  SavedPlanMatrix,
  SavedPlanMatrixGroupName,
  SavedPlanMatrixRow,
  SavedPlanOverlap,
  SavedPlanRevision,
  SavedPlanScope,
} from '../../../../data-access/financial-plans/financial-plans-api.models';
import { FinancialPlansApiService } from '../../../../data-access/financial-plans/financial-plans-api.service';
import { PlannedTransactionWriteRequest } from '../../../../data-access/planning/planning-api.models';
import { PlanningApiService } from '../../../../data-access/planning/planning-api.service';
import { formatAmount } from '@shared/money/money';
import { BadgeComponent } from '@shared/ui/badge/badge.component';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { DialogComponent } from '@shared/ui/dialog/dialog.component';
import { ErrorStateComponent } from '@shared/ui/error-state/error-state.component';
import { FieldComponent } from '@shared/ui/field/field.component';
import { FieldControlDirective } from '@shared/ui/field/field-control.directive';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { LoadingStateComponent } from '@shared/ui/loading-state/loading-state.component';
import { SelectComponent } from '@shared/ui/select/select.component';
import { SelectOptionDirective } from '@shared/ui/select/select-option.directive';
import { SkeletonComponent } from '@shared/ui/skeleton/skeleton.component';
import { SavedPlanCellRef, SavedPlanEditorComponent, SavedPlanSaveState } from '../../components/saved-plan-editor/saved-plan-editor.component';
import { EntryDialogTarget, EverydayCreate, FundBudgetCreate, SavedPlanEntryDialogComponent } from '../../components/saved-plan-entry-dialog/saved-plan-entry-dialog.component';
import { SavedPlanHistoryComponent } from '../../components/saved-plan-history/saved-plan-history.component';
import { ItemCommand, ItemDialogContext, SavedPlanItemDialogComponent } from '../../components/saved-plan-item-dialog/saved-plan-item-dialog.component';
import { SavedPlanMatrixComponent } from '../../components/saved-plan-matrix/saved-plan-matrix.component';
import { CreateAttachFlow, CreateAttachState, CreatedSource, EntryWhere } from '../../saved/create-attach.flow';
import {
  CabinetTab,
  defaultCabinetTab,
  isVersionConflict,
  monthItem,
  normalizedCabinetQuery,
  overlapConflicts,
  readCabinetRoute,
  selectedMonth,
  sign,
} from '../../saved/saved-plan-cabinet.logic';
import { SavedPlanLookups } from '../../saved/saved-plan-lookups.service';
import { buildSavedPlanIssueView } from '../../saved/saved-plan-issues';
import { PlanRateActions } from '../../state/plan-rate-actions.service';
import { PlanIssueNames } from '../../view-models/plan-issues.view-model';
import { ManualRateDialogComponent } from '../../components/manual-rate-dialog/manual-rate-dialog.component';
import { IssueListActionEvent } from '@shared/ui/issue-list/issue-list.component';
import { NoOccurrenceError, SavedPlanSourceCommands } from '../../saved/saved-plan-source-commands.service';
import {
  SAVED_PLAN_SCOPE_LABELS,
  SAVED_PLAN_STATUS_LABELS,
  attachWrite,
  inTemplate,
  monthLabel,
  periodFromMonths,
  periodLabel,
  planEntry,
  savedPlanActions,
  isFundBudgetKind,
  withEveryday,
  withEverydayAmount,
  withFundBudget,
  withLimitAmount,
  withMonthLimitAmount,
  withMonthFundBudget,
  withEverydayChanged,
  withMonthAmount,
  withMonthEveryday,
  withMonthExcluded,
  withMonthLink,
  withoutEntry,
  withoutMonthOverride,
} from '../../saved/saved-plans.logic';

/** The plan a command acts on: the id and the version of the plan shown when the command was asked. */
interface PlanTarget {
  id: string;
  version: number;
}

type Confirm = { kind: 'archive'; target: PlanTarget } | { kind: 'delete'; target: PlanTarget };

/** What a matrix is asked for: the plan (id + version); #115 — against the current version, no baseline. */
interface MatrixKey {
  id: string;
  version: number;
}

type MatrixResult = { key: MatrixKey; matrix: SavedPlanMatrix } | { key: MatrixKey; error: string };

/**
 * The cabinet of a saved financial plan (`/planning/saved/:id`, #114/#115/#116, ADR-0025 §4–§5): a compact header (name,
 * period, currency, scope, status, why the plan does not apply to the common forecast), the KPIs of the selected month, two
 * modes — «Редактор» (one editable matrix) and «План/факт» — and the read-only «История изменений». No draft, activation,
 * approval or revision choice. Every amount comes from the API (ADR-0011 p.9).
 *
 * Consistency with the route (release blocker #100): the URL is the source of truth — `:id` the plan, `?tab=` the mode,
 * `?month=` the month, `?entry=` the history record. Every load goes through `switchMap` and an answer is applied only when it
 * is for the plan of the route; a command is offered only for the loaded plan of the route, carries its id and version, and a
 * switch of the plan cancels the commands (create + attach included) of the previous one.
 */
@Component({
  selector: 'app-saved-plan-detail-page',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    RouterLink,
    BadgeComponent,
    ButtonComponent,
    DialogComponent,
    ErrorStateComponent,
    FieldComponent,
    FieldControlDirective,
    IconComponent,
    LoadingStateComponent,
    SelectComponent,
    SelectOptionDirective,
    SkeletonComponent,
    SavedPlanMatrixComponent,
    SavedPlanEditorComponent,
    SavedPlanEntryDialogComponent,
    SavedPlanHistoryComponent,
    SavedPlanItemDialogComponent,
    ManualRateDialogComponent,
  ],
  providers: [SavedPlanLookups, SavedPlanSourceCommands, PlanRateActions],
  templateUrl: './saved-plan-detail-page.component.html',
  styleUrl: './saved-plan-detail-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SavedPlanDetailPageComponent implements OnInit {
  private readonly api = inject(FinancialPlansApiService);
  private readonly planning = inject(PlanningApiService);
  private readonly lookups = inject(SavedPlanLookups);
  private readonly sourceCommands = inject(SavedPlanSourceCommands);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  private readonly formBuilder = inject(FormBuilder);

  readonly statusLabels = SAVED_PLAN_STATUS_LABELS;
  readonly scopeLabels = SAVED_PLAN_SCOPE_LABELS;
  readonly monthLabel = monthLabel;

  /** Route param `:id`. */
  readonly id = signal('');
  /** The mode shown; an address without `?tab` gets the default of the plan once it is loaded. */
  readonly activeTab = signal<CabinetTab | null>(null);
  private explicitTab: CabinetTab | null = null;
  readonly routeMonth = signal<string | null>(null);
  readonly entry = signal<number | null>(null);

  readonly plan = signal<SavedPlan | null>(null);
  readonly planLoading = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly matrix = signal<SavedPlanMatrix | null>(null);
  /** #142: a recalculation asked by a command of an issue is in flight (the shown matrix is the previous answer). */
  private readonly issueRecalculating = signal(false);
  readonly rateActions = inject(PlanRateActions);
  /** #142 (ADR-0031): the real gaps of the projection with their actions and the notes of the free balance forecast. */
  readonly issueView = computed(() => {
    const matrix = this.matrix();
    if (!matrix) {
      return { issues: [], freeNotes: new Map() };
    }
    const sources = this.sources();
    const wallets = this.planWallets();
    const nameIn = (list: readonly { id: string; name: string }[], id: string): string | null => list.find((item) => item.id === id)?.name ?? null;
    const names: PlanIssueNames = {
      currencyCode: (id) => this.lookups.currencyCode(id),
      wallet: (id) => nameIn(wallets, id),
      plannedTransaction: (id) => nameIn(sources.PlannedTransaction, id),
      loan: (id) => nameIn(sources.Loan, id),
      fund: (id) => nameIn(sources.Fund, id),
      category: (id) => nameIn(sources.BudgetCategory, id),
    };
    return buildSavedPlanIssueView(matrix, names, this.rateActions.state(this.issueRecalculating()));
  });
  /** The recalculation after a command of an issue: the matrix of the same plan and version is read again. */
  readonly recalculateIssues = (): void => {
    this.issueRecalculating.set(true);
    this.loadMatrix();
  };
  readonly matrixError = signal<string | null>(null);
  readonly revision = signal<SavedPlanRevision | null>(null);
  readonly revisionError = signal<string | null>(null);

  readonly currencies = this.lookups.currencies;
  readonly sources = this.lookups.sources;
  readonly sourcesState = this.lookups.status;
  readonly types = this.lookups.types;
  readonly planTypes = this.lookups.planTypes;
  readonly planWallets = this.lookups.planWallets;

  readonly busy = signal(false);
  readonly actionError = signal<string | null>(null);
  readonly confirm = signal<Confirm | null>(null);
  readonly saveState = signal<SavedPlanSaveState>({ status: 'idle' });

  readonly entryTarget = signal<EntryDialogTarget | null>(null);
  readonly entryError = signal<string | null>(null);
  readonly itemContext = signal<ItemDialogContext | null>(null);
  readonly itemError = signal<string | null>(null);

  readonly paramsOpen = signal(false);
  readonly paramsError = signal<string | null>(null);
  readonly paramsConflicts = signal<SavedPlanOverlap[] | null>(null);
  readonly paramsForm = this.formBuilder.nonNullable.group({
    name: ['', [Validators.required, Validators.maxLength(200)]],
    fromMonth: ['', Validators.required],
    toMonth: ['', Validators.required],
    currencyId: ['', Validators.required],
    scope: ['SpendableIncluded' as SavedPlanScope],
  });

  readonly flow = new CreateAttachFlow({
    getPlan: (id) => this.api.get(id),
    attach: (plan, kind, sourceId, where, amount) => this.attach(plan, kind, sourceId, where, amount ?? null),
    currentPlan: () => (this.ready() ? this.plan() : null),
    attached: (plan) => {
      this.entryTarget.set(null);
      this.saveState.set({ status: 'saved' });
      this.show(plan);
    },
    changed: (state) => this.flowChanged(state),
  });
  readonly flowState = this.flow.state;

  /** The plan shown is the plan of the route and no load of it is in flight — only then a command can be sent. */
  readonly ready = computed(() => {
    const plan = this.plan();
    return plan !== null && plan.id === this.id() && !this.planLoading();
  });
  /** Commands are unavailable: one is running, or the plan is not the consistent plan of the route. */
  readonly locked = computed(() => this.busy() || !this.ready());
  /** The editor waits for the matrix of the plan's current version (no edit against stale numbers). */
  readonly editorLocked = computed(() => this.locked() || this.matrixVersion() !== this.plan()?.version);
  private readonly matrixVersion = signal<number | null>(null);

  readonly actions = computed(() => savedPlanActions(this.plan()?.status ?? 'Archived'));
  readonly period = computed(() => {
    const plan = this.plan();
    return plan ? periodLabel(plan) : '';
  });
  readonly planCurrencyCode = computed(() => this.lookups.currencyCode(this.plan()?.currencyId ?? ''));
  readonly month = computed(() => {
    const matrix = this.matrix();
    return matrix ? selectedMonth(matrix, this.routeMonth()) : null;
  });
  readonly kpiMonth = computed(() => this.matrix()?.months.find((m) => m.month === this.month()) ?? null);
  readonly openMonths = computed(() => (this.plan()?.months ?? []).filter((m) => !m.closed).map((m) => m.month.slice(0, 7)));
  /** Keys of the template entries: a month-only entry shows no template amount in the editor. */
  readonly templateKeys = computed<ReadonlySet<string> | null>(() => {
    const plan = this.plan();
    return plan ? new Set(plan.template.map((entry) => `${entry.kind}:${entry.sourceId}`)) : null;
  });

  readonly linkedKeys = computed(() => new Set((this.matrix()?.rows ?? []).map((row) => `${row.kind}:${row.sourceId}`)));
  readonly everydayTypes = computed(() => {
    const plan = this.plan();
    const map = new Map<string, readonly string[]>();
    for (const entry of [...(plan?.template ?? []), ...(plan?.months ?? []).flatMap((m) => m.entries)]) {
      if (entry.kind === 'Everyday' && !map.has(entry.sourceId)) {
        map.set(entry.sourceId, entry.operationTypeIds);
      }
    }
    return map;
  });
  /** Why the plan does not apply to the common forecast in some months (#114): the conflicting plans with their months. */
  readonly conflicts = computed(() => {
    const matrix = this.matrix();
    const byPlan = new Map<string, { planId: string; name: string; months: string[] }>();
    for (const month of matrix?.applicability ?? []) {
      for (const other of month.conflictingPlans) {
        const found = byPlan.get(other.planId) ?? { planId: other.planId, name: other.name, months: [] };
        found.months.push(month.month);
        byPlan.set(other.planId, found);
      }
    }
    return [...byPlan.values()];
  });

  private readonly planRequests = new Subject<string>();
  private readonly matrixRequests = new Subject<MatrixKey | null>();
  private readonly revisionRequests = new Subject<{ id: string; number: number } | null>();
  /** The commands of the plan shown; cancelled when the route switches to another plan. */
  private commands = new Subscription();
  private matrixMismatch = false;

  ngOnInit(): void {
    this.lookups.load();
    this.destroyRef.onDestroy(() => {
      this.commands.unsubscribe();
      this.flow.cancel();
    });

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
          if (this.activeTab() === null) {
            const tab = this.explicitTab ?? defaultCabinetTab(plan.isEmpty);
            this.activeTab.set(tab);
            if (this.explicitTab === null) {
              // Review S5 №14: the default mode goes to the address, so a reload after an edit keeps it.
              this.navigate({ tab });
            }
          }
          this.show(plan);
        } else {
          this.plan.set(null);
          this.matrix.set(null);
          this.loadError.set(error ?? 'Не удалось загрузить план.');
          // #142: no matrix will be asked for — a recalculation of an issue command ends here.
          this.issueRecalculating.set(false);
        }
      });

    this.matrixRequests
      .pipe(
        switchMap((key) =>
          key === null
            ? EMPTY
            : this.api.getMatrix(key.id).pipe(
                map((matrix): MatrixResult => ({ key, matrix })),
                catchError((error: unknown) => of<MatrixResult>({ key, error: extractErrorMessage(error, 'Не удалось рассчитать план.') })),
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
                map((revision) => ({ id: request.id, revision, error: null as string | null })),
                catchError((error: unknown) => of({ id: request.id, revision: null, error: extractErrorMessage(error, 'Не удалось загрузить запись истории.') })),
              ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(({ id, revision, error }) => {
        if (id !== this.id()) {
          return;
        }
        if (revision && revision.financialPlanId === id) {
          this.revision.set(revision);
        } else {
          this.revisionError.set(error);
        }
      });

    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((query) => {
      const state = readCabinetRoute(query);
      if (state.legacy) {
        void this.router.navigate([], { relativeTo: this.route, queryParams: normalizedCabinetQuery(state), queryParamsHandling: 'merge', replaceUrl: true });
      }
      this.explicitTab = state.tab;
      if (state.tab !== null) {
        this.activeTab.set(state.tab);
      }
      this.routeMonth.set(state.month);
      if (state.entry !== this.entry()) {
        this.entry.set(state.entry);
        this.requestRevision();
      }
    });
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const id = params.get('id') ?? '';
      if (id !== this.id() || (this.plan() === null && !this.planLoading())) {
        this.switchTo(id);
      }
    });
  }

  load(): void {
    this.loadError.set(null);
    this.planLoading.set(true);
    this.planRequests.next(this.id());
  }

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

  selectTab(tab: CabinetTab): void {
    this.activeTab.set(tab);
    this.navigate({ tab, entry: tab === 'history' ? this.entry() : null });
  }

  selectMonth(month: string): void {
    this.navigate({ month });
  }

  selectEntry(number: number | null): void {
    this.navigate({ tab: 'history', entry: number });
  }

  money(amount: string | null | undefined): string {
    return amount === null || amount === undefined ? '—' : formatAmount(amount, this.planCurrencyCode());
  }

  negative(amount: string | null | undefined): boolean {
    return sign(amount) === -1;
  }

  monthsText(months: string[]): string {
    return months.length === 1 ? monthLabel(months[0]) : `${monthLabel(months[0])} – ${monthLabel(months[months.length - 1])}`;
  }

  // ---- Lifecycle ----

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
      this.confirm.set(null);
      return;
    }
    if (confirm.kind === 'archive') {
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

  // ---- Parameters (#114: period/currency/scope only of an empty plan; 409 of an overlap names the other plan) ----

  openParams(): void {
    const plan = this.plan();
    if (!plan || !this.ready()) {
      return;
    }
    this.paramsForm.reset({
      name: plan.name,
      fromMonth: plan.from.slice(0, 7),
      toMonth: plan.to.slice(0, 7),
      currencyId: plan.currencyId,
      scope: plan.scope,
    });
    this.paramsError.set(null);
    this.paramsConflicts.set(null);
    this.paramsOpen.set(true);
  }

  closeParams(): void {
    if (!this.busy()) {
      this.paramsOpen.set(false);
    }
  }

  saveParams(): void {
    const target = this.target();
    const plan = this.plan();
    if (!target || !plan) {
      return;
    }
    const value = this.paramsForm.getRawValue();
    if (value.name.trim().length === 0) {
      this.paramsError.set('Укажите название');
      return;
    }
    const request = plan.parametersEditable
      ? (() => {
          const period = periodFromMonths(value.fromMonth, value.toMonth);
          return period ? { version: target.version, name: value.name.trim(), ...period, currencyId: value.currencyId, scope: value.scope } : null;
        })()
      : { version: target.version, name: value.name.trim() };
    if (request === null) {
      this.paramsError.set('Укажите месяцы');
      return;
    }
    this.busy.set(true);
    this.paramsError.set(null);
    this.paramsConflicts.set(null);
    this.track(
      this.api.update(target.id, request).subscribe({
        next: (updated) => {
          this.busy.set(false);
          if (updated.id === this.id()) {
            this.paramsOpen.set(false);
            this.show(updated);
          }
        },
        error: (error: unknown) => {
          this.busy.set(false);
          this.paramsConflicts.set(overlapConflicts(error));
          this.paramsError.set(extractErrorMessage(error, 'Не удалось сохранить параметры.'));
        },
      }),
    );
  }

  // ---- Editor: add an entry (create + attach / link / everyday) ----

  openEntry(group: SavedPlanMatrixGroupName | null): void {
    const plan = this.plan();
    if (!plan || !this.ready() || group === 'Unknown') {
      return;
    }
    this.flow.cancel();
    this.entryError.set(null);
    this.entryTarget.set({ group, where: { scope: 'template' } });
  }

  closeEntry(): void {
    // A record created without its link (a loan before its schedule) is not lost silently: the dialog shows it first (R8).
    if (this.flow.abandon()) {
      return;
    }
    // A command in flight is dropped: a record already created stays a standalone source, found by «Связать» without a reload.
    const { phase, created } = this.flow.state();
    if (created && (phase === 'attachFailed' || phase === 'attaching')) {
      this.lookups.reload(created.kind);
    }
    this.flow.cancel();
    this.entryTarget.set(null);
    this.entryError.set(null);
  }

  linkSource(event: { source: CreatedSource; where: EntryWhere }): void {
    const plan = this.plan();
    if (plan && this.ready()) {
      this.flow.link(plan, event.source, event.where);
    }
  }

  createPlanned(event: { request: PlannedTransactionWriteRequest; where: EntryWhere }): void {
    const plan = this.plan();
    if (!plan || !this.ready()) {
      return;
    }
    this.flow.create(
      plan.id,
      event.where,
      this.planning.create(event.request).pipe(map((created): CreatedSource => ({ kind: 'PlannedTransaction', id: created.id, name: created.description?.trim() || 'Плановая операция' }))),
      'PlannedTransaction',
    );
  }

  panelCreated(event: { source: CreatedSource; where: EntryWhere }): void {
    const plan = this.plan();
    if (plan) {
      this.flow.created(plan.id, event.source, event.where);
    }
  }

  /** A module panel created the record and continues with its own step (a loan's schedule): the id is kept (R8). */
  panelRecordCreated(event: { source: CreatedSource; where: EntryWhere }): void {
    const plan = this.plan();
    if (plan) {
      this.flow.recordCreated(plan.id, event.source, event.where);
    }
  }

  panelStepFailed(message: string): void {
    const plan = this.plan();
    if (plan) {
      this.flow.stepFailed(plan.id, message);
    }
  }

  /**
   * A module panel sent its create and got no answer (Codex review of PR #119): the flow is still idle — a panel reports only
   * its outcome — so the context of the create (plan, kind, where) is set here; the dialog warns and switches to «Связать».
   */
  panelUnknown(event: { kind: CreatedSource['kind']; where: EntryWhere }): void {
    const plan = this.plan();
    if (plan) {
      this.flow.panelOutcomeUnknown(plan.id, event.kind, event.where);
      this.lookups.load();
    }
  }

  retryAttach(): void {
    // Nothing to retry (no created record, another plan): no command — the state stays as it is.
    this.flow.retryAttach();
  }

  createEveryday(event: EverydayCreate): void {
    const target = this.target();
    const plan = this.plan();
    if (!target || !plan) {
      return;
    }
    const assignment = { name: event.name, amount: event.amount, operationTypeIds: event.operationTypeIds };
    const command =
      event.where.scope === 'template'
        ? this.api.setTemplate(target.id, target.version, withEveryday(plan.template, assignment))
        : this.api.setMonth(target.id, event.where.month, target.version, withMonthEveryday(plan, event.where.month, assignment));
    this.save(command, (error) => this.entryError.set(error), () => this.entryTarget.set(null));
  }

  /**
   * #126/#127: a goal saving or the debt repayment budget into the template or one month. The debt repayment is one a month:
   * an existing one anywhere in the plan lends its key, so the new amount replaces it instead of adding a second item.
   */
  addFundBudget(event: FundBudgetCreate): void {
    const target = this.target();
    const plan = this.plan();
    if (!target || !plan) {
      return;
    }
    const sourceId =
      event.kind === 'DebtRepayment'
        ? ([...plan.template, ...plan.months.flatMap((m) => m.entries)].find((entry) => entry.kind === 'DebtRepayment')?.sourceId ?? null)
        : event.sourceId;
    const item = { kind: event.kind, sourceId, amount: event.amount, currencyId: event.currencyId };
    const command =
      event.where.scope === 'template'
        ? this.api.setTemplate(target.id, target.version, withFundBudget(plan.template, item))
        : this.api.setMonth(target.id, event.where.month, target.version, withMonthFundBudget(plan, event.where.month, item));
    this.save(command, (error) => this.entryError.set(error), () => this.entryTarget.set(null));
  }

  // ---- Editor: a row or an amount ----

  editRow(row: SavedPlanMatrixRow): void {
    const plan = this.plan();
    if (!plan) {
      return;
    }
    this.itemError.set(null);
    this.itemContext.set({
      mode: 'row',
      row,
      month: null,
      item: null,
      closed: false,
      action: row.editAction.template,
      inTemplate: inTemplate(plan, row.kind, row.sourceId),
      entry: planEntry(plan, row.kind, row.sourceId),
      amount: row.template.amount,
    });
  }

  editCell(cell: SavedPlanCellRef): void {
    const plan = this.plan();
    const matrix = this.matrix();
    if (!plan || !matrix) {
      return;
    }
    const month = cell.month ? (matrix.months.find((m) => m.month === cell.month) ?? null) : null;
    const item = month ? monthItem(month, cell.row) : null;
    const action = cell.month ? cell.row.editAction.month : cell.row.editAction.template;
    const entry = cell.month
      ? (plan.months.find((m) => m.month.slice(0, 7) === cell.month)?.entries.find((e) => e.kind === cell.row.kind && e.sourceId === cell.row.sourceId) ??
        planEntry(plan, cell.row.kind, cell.row.sourceId))
      : planEntry(plan, cell.row.kind, cell.row.sourceId);
    this.itemError.set(null);
    const context: ItemDialogContext = {
      mode: 'cell',
      row: cell.row,
      month: cell.month,
      item,
      closed: month?.closed ?? false,
      action,
      inTemplate: inTemplate(plan, cell.row.kind, cell.row.sourceId),
      entry,
      // #126/#127: a budget item is edited in its own currency — start from the entry's amount, not the plan-currency planned.
      amount:
        cell.month && isFundBudgetKind(cell.row.kind) && entry?.amount != null
          ? entry.amount
          : cell.month
            ? (item?.amounts.planned ?? null)
            : cell.row.template.amount,
      editFrom: plan.editFrom,
    };
    this.itemContext.set(context);
  }

  closeItem(): void {
    if (!this.busy()) {
      this.itemContext.set(null);
      this.itemError.set(null);
    }
  }

  runItem(command: ItemCommand): void {
    const context = this.itemContext();
    const target = this.target();
    const plan = this.plan();
    if (!context || !target || !plan) {
      return;
    }
    const { row, month } = context;
    const onError = (error: string): void => this.itemError.set(error);
    const onDone = (): void => this.itemContext.set(null);
    switch (command.type) {
      case 'amount':
        this.runAmount(context, command.amount, target, plan, onError, onDone);
        return;
      case 'exclude':
        if (month) {
          this.save(this.api.setMonth(target.id, month, target.version, withMonthExcluded(plan, month, row.kind, row.sourceId)), onError, onDone);
        }
        return;
      case 'reset':
        if (month) {
          this.save(this.api.setMonth(target.id, month, target.version, withoutMonthOverride(plan, month, row.kind, row.sourceId)), onError, onDone);
        }
        return;
      case 'include':
        if (month) {
          this.save(this.api.setMonth(target.id, month, target.version, this.includeWrite(plan, month, row.kind, row.sourceId, context)), onError, onDone);
        }
        return;
      case 'remove':
        this.remove(plan, row.kind, row.sourceId, onError, onDone);
        return;
      case 'everyday':
        this.save(
          this.api.setTemplate(target.id, target.version, withEverydayChanged(plan.template, row.sourceId, command)),
          onError,
          onDone,
        );
        return;
    }
  }

  private runAmount(
    context: ItemDialogContext,
    amount: string,
    target: PlanTarget,
    plan: SavedPlan,
    onError: (e: string) => void,
    onDone: () => void,
  ): void {
    const { row, month } = context;
    switch (context.action.action) {
      case 'EditEverydayAmount':
        if (month === null) {
          this.save(this.api.setTemplate(target.id, target.version, withEverydayAmount(plan.template, row.sourceId, amount)), onError, onDone);
        } else if (context.entry) {
          this.save(this.api.setMonth(target.id, month, target.version, withMonthAmount(plan, month, context.entry, amount)), onError, onDone);
        }
        return;
      case 'EditItemAmount': {
        // #126/#127: the amount of a goal saving / the debt budget — the template or only this month (0 — the month skipped).
        const entry = context.entry ?? planEntry(plan, row.kind, row.sourceId);
        if (!entry || !isFundBudgetKind(entry.kind)) {
          onError('Статья не найдена в плане — обновите страницу');
          return;
        }
        const item = { kind: entry.kind, sourceId: entry.sourceId, amount, currencyId: entry.currencyId ?? context.action.sourceCurrencyId ?? plan.currencyId };
        this.save(
          month === null
            ? this.api.setTemplate(target.id, target.version, withFundBudget(plan.template, item))
            : this.api.setMonth(target.id, month, target.version, withMonthFundBudget(plan, month, item)),
          onError,
          onDone,
        );
        return;
      }
      case 'EditOccurrenceAmount':
        if (month) {
          this.sourceSave(this.sourceCommands.changeOccurrence(row.sourceId, month, amount), onError, onDone, 'PlannedTransaction');
        }
        return;
      case 'EditAmountFrom':
        this.sourceSave(this.sourceCommands.changeAmountFrom(row.sourceId, month ?? plan.editFrom, plan.to.slice(0, 7), amount), onError, onDone, 'PlannedTransaction');
        return;
      case 'EditLimitAmount':
        // #143: the amount of a category limit is the plan's own — the template or only this month; no budget is written.
        this.save(
          month === null
            ? this.api.setTemplate(target.id, target.version, withLimitAmount(plan.template, row.sourceId, amount))
            : this.api.setMonth(target.id, month, target.version, withMonthLimitAmount(plan, month, row.sourceId, amount)),
          onError,
          onDone,
        );
        return;
      default:
        onError('Сумма не меняется здесь');
    }
  }

  /**
   * The month write that puts a source back into it: a template entry — the exclusion removed (the month inherits it again); a
   * source linked only through month overrides — its link or assignment written into this month explicitly, since there is
   * nothing to inherit (Codex review of PR #119).
   */
  private includeWrite(plan: SavedPlan, month: string, kind: SavedPlanEntryKind, sourceId: string, context: ItemDialogContext): SavedPlanEntryWrite[] {
    if (context.inTemplate) {
      return withoutMonthOverride(plan, month, kind, sourceId);
    }
    if (kind === 'Everyday') {
      // An assignment without its name, amount and types anywhere in the plan cannot be written back: only the exclusion goes.
      return context.entry ? withMonthAmount(plan, month, context.entry, context.entry.amount ?? '0') : withoutMonthOverride(plan, month, kind, sourceId);
    }
    return withMonthLink(plan, month, kind, sourceId, context.entry?.amount ?? null);
  }

  /**
   * «Убрать из плана» — a chain of the plan's commands (template, then each month override). An error in the middle leaves a
   * part written: the plan is always read again and the dialog stays open with «Удалено частично — данные обновлены» (review
   * S5 №8); an error of the first command is the usual one.
   */
  private remove(plan: SavedPlan, kind: SavedPlanEntryKind, sourceId: string, onError: (e: string) => void, onDone: () => void): void {
    const progress = { done: 0 };
    this.save(this.removeEverywhere(plan, kind, sourceId, progress), onError, onDone, () => {
      this.load();
      return progress.done > 0 ? 'Удалено частично — данные обновлены' : null;
    });
  }

  /** From the template and from every open month override that adds it (the source itself stays). */
  private removeEverywhere(plan: SavedPlan, kind: SavedPlanEntryKind, sourceId: string, progress: { done: number }): Observable<SavedPlan> {
    const months = plan.overrides
      .filter((o) => !o.closed && o.entries.some((e) => e.kind === kind && e.sourceId === sourceId && !e.excluded))
      .map((o) => o.month.slice(0, 7));
    const step = (current: SavedPlan, rest: string[]): Observable<SavedPlan> => {
      if (rest.length === 0) {
        return of(current);
      }
      const [month, ...tail] = rest;
      return this.api.setMonth(current.id, month, current.version, withoutMonthOverride(current, month, kind, sourceId)).pipe(
        tap(() => (progress.done += 1)),
        switchMap((next) => step(next, tail)),
      );
    };
    const first = inTemplate(plan, kind, sourceId)
      ? this.api.setTemplate(plan.id, plan.version, withoutEntry(plan.template, sourceId)).pipe(tap(() => (progress.done += 1)))
      : of(plan);
    return first.pipe(switchMap((next) => step(next, months)));
  }

  // ---- History ----

  retryRevision(): void {
    this.requestRevision();
  }

  private requestRevision(): void {
    const id = this.id();
    const number = this.entry();
    this.revision.set(null);
    this.revisionError.set(null);
    this.revisionRequests.next(id && number !== null ? { id, number } : null);
  }

  // ---- commands ----

  /**
   * A command of the plan (template, month): success only after the server's answer; the form stays open on an error.
   * `failed` — a message of its own for an error (null — the usual one).
   */
  private save(command: Observable<SavedPlan>, onError: (message: string) => void, onDone: () => void, failed?: (error: unknown) => string | null): void {
    this.busy.set(true);
    this.saveState.set({ status: 'saving' });
    const planId = this.id();
    this.track(
      command.subscribe({
        next: (updated) => {
          this.busy.set(false);
          if (updated.id !== this.id() || planId !== this.id()) {
            return;
          }
          this.saveState.set({ status: 'saved' });
          onDone();
          this.show(updated);
        },
        error: (error: unknown) => {
          this.busy.set(false);
          const own = failed?.(error) ?? null;
          const message = own ?? (isVersionConflict(error) ? 'План изменился — данные обновлены, повторите' : extractErrorMessage(error, 'Не удалось сохранить план.'));
          this.saveState.set({ status: 'error', message });
          onError(message);
          if (isVersionConflict(error) && !failed) {
            this.load();
          }
        },
      }),
    );
  }

  /** A command of a linked source (its own module): the plan is unchanged, the matrix is read again. */
  private sourceSave(
    command: Observable<unknown>,
    onError: (message: string) => void,
    onDone: () => void,
    kind: 'PlannedTransaction' | null = null,
  ): void {
    this.busy.set(true);
    this.saveState.set({ status: 'saving' });
    const planId = this.id();
    this.track(
      command.subscribe({
        next: () => {
          this.busy.set(false);
          if (planId !== this.id()) {
            return;
          }
          this.saveState.set({ status: 'saved' });
          onDone();
          this.requestMatrix();
          if (kind) {
            // The second line of the row (amount of the source) comes from the lookups (R14).
            this.lookups.reload(kind);
          }
        },
        error: (error: unknown) => {
          this.busy.set(false);
          const message = error instanceof NoOccurrenceError ? error.message : extractErrorMessage(error, 'Не удалось сохранить источник.');
          this.saveState.set({ status: 'error', message });
          onError(message);
        },
      }),
    );
  }

  /**
   * The saving state of the header follows the phase of «создать + связать» (review S5 №7): creating/attaching — saving, an
   * error, «не добавлена» or an unknown outcome — error with its text, closed — idle; linked — saved. An unknown outcome of a
   * create rereads the list of its kind (the record is found in «Связать» without a reload, C2); a link rereads it too (R14).
   */
  private flowChanged(state: CreateAttachState): void {
    switch (state.phase) {
      case 'creating':
      case 'attaching':
        this.saveState.set({ status: 'saving' });
        return;
      case 'created':
        this.saveState.set(state.error ? { status: 'error', message: state.error } : { status: 'idle' });
        return;
      case 'createFailed':
      case 'attachFailed':
      case 'createUnknown':
        this.saveState.set({ status: 'error', message: state.error ?? 'Не удалось сохранить' });
        if (state.phase === 'createUnknown' && state.kind) {
          this.lookups.reload(state.kind);
        }
        return;
      case 'attached':
        this.saveState.set({ status: 'saved' });
        if (state.created) {
          this.lookups.reload(state.created.kind);
        }
        return;
      default:
        if (this.saveState().status === 'saving') {
          this.saveState.set({ status: 'idle' });
        }
    }
  }

  private attach(plan: SavedPlan, kind: SavedPlanEntryKind, sourceId: string, where: EntryWhere, amount: string | null = null): Observable<SavedPlan> {
    const write = attachWrite(plan, kind, sourceId, where, amount);
    if (write === null) {
      return of(plan);
    }
    return write.scope === 'template' ? this.api.setTemplate(plan.id, plan.version, write.entries) : this.api.setMonth(plan.id, write.month, plan.version, write.entries);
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

  private navigate(params: Record<string, string | number | null>): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams: params, queryParamsHandling: 'merge', replaceUrl: true });
  }

  /** The route switched to another plan (or back): nothing of the previous one stays, its commands are cancelled. */
  private switchTo(id: string): void {
    this.commands.unsubscribe();
    this.commands = new Subscription();
    this.flow.cancel();
    this.id.set(id);
    this.plan.set(null);
    this.matrix.set(null);
    this.matrixVersion.set(null);
    this.matrixError.set(null);
    this.matrixMismatch = false;
    this.revision.set(null);
    this.revisionError.set(null);
    this.confirm.set(null);
    this.entryTarget.set(null);
    this.itemContext.set(null);
    this.paramsOpen.set(false);
    this.busy.set(false);
    this.actionError.set(null);
    this.saveState.set({ status: 'idle' });
    this.activeTab.set(this.explicitTab);
    this.matrixRequests.next(null);
    // #142: the matrix request in flight is cancelled with the plan it was for.
    this.issueRecalculating.set(false);
    this.requestRevision();
    this.load();
  }

  private show(plan: SavedPlan): void {
    this.plan.set(plan);
    this.requestMatrix();
  }

  private requestMatrix(): void {
    const plan = this.plan();
    if (!plan || plan.id !== this.id()) {
      this.issueRecalculating.set(false);
      return;
    }
    this.matrixError.set(null);
    this.matrixMismatch = false;
    this.matrixRequests.next({ id: plan.id, version: plan.version });
  }

  onIssueAction(event: IssueListActionEvent): void {
    this.rateActions.handle(
      this.issueView().issues.find((issue) => issue.key === event.issueKey),
      event.actionId,
      this.recalculateIssues,
    );
  }

  private applyMatrix(result: MatrixResult): void {
    this.issueRecalculating.set(false);
    const plan = this.plan();
    const { key } = result;
    if (!plan || key.id !== this.id() || key.id !== plan.id || key.version !== plan.version) {
      return;
    }
    if ('error' in result) {
      this.matrixError.set(result.error);
      return;
    }
    const { matrix } = result;
    if (matrix.planId === plan.id && matrix.from === plan.from && matrix.to === plan.to) {
      this.matrix.set(matrix);
      this.matrixVersion.set(key.version);
    } else {
      this.matrix.set(null);
      this.matrixMismatch = true;
      this.matrixError.set('План/факт рассчитан для другой версии плана.');
    }
  }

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
