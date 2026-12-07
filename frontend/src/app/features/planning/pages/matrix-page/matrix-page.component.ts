import { OperationTypesStore } from '../../../../data-access/reference-data/operation-types.store';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { EMPTY, Observable, catchError, expand, forkJoin, map, of, reduce, take } from 'rxjs';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { DebtsApiService } from '../../../../data-access/debts/debts-api.service';
import { PlanningApiService } from '../../../../data-access/planning/planning-api.service';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { ButtonComponent } from '@shared/ui/button/button.component';
import { IconComponent } from '@shared/ui/icon/icon.component';
import { MonthPickerComponent } from '@shared/ui/month-picker/month-picker.component';
import { CursorPage } from '@shared/pagination/cursor-page';
import { PlanningMatrixTableComponent } from '../../components/planning-matrix/planning-matrix-table.component';
import { PLANNING_HORIZONS, PlanningHorizon } from '../../state/planning-query';
import { PLANNING_VIEW, PlanningStateService } from '../../state/planning-state.service';
import { PlanningMatrixIntent, PlanningMatrixMode } from '../../view-models/planning-matrix.view-model';
import { monthsLabel, planningScopeText } from '../../view-models/planning-overview.view-model';
import { PlanningMatrixNames, buildPlanningMatrixViewModel } from './planning-matrix.builder';
import { TypeBranchesComponent } from '../../components/type-branches/type-branches.component';

const NO_NAMES: PlanningMatrixNames = { operationTypes: new Map(), plans: new Map(), loans: new Map(), currencyCodes: new Map() };

/** Every page of a cursor list (names for the matrix); a failure gives an empty list — the rows fall back to generic labels. */
function allPages<T>(page$: (cursor?: string) => Observable<CursorPage<T>>): Observable<T[]> {
  return page$().pipe(
    expand((page) => (page.pagination.hasMore && page.pagination.nextCursor ? page$(page.pagination.nextCursor) : EMPTY)),
    take(50),
    reduce((all, page) => [...all, ...page.data], [] as T[]),
    catchError(() => of([] as T[])),
  );
}

/**
 * «Планирование → Финансовый план» (`/planning/plan`, ADR-0017 §11): `horizon` months (1/3/6/12) from the selected
 * month as a matrix (slot `planning.matrix`). The period lives in the URL ({@link PlanningStateService}); the mode and
 * the expanded rows — on the page. Money comes only from the read model (ADR-0011 п. 9).
 */
@Component({
  selector: 'app-planning-matrix',
  standalone: true,
  imports: [ThemeSlotComponent, ButtonComponent, IconComponent, MonthPickerComponent, TypeBranchesComponent],
  providers: [PlanningStateService, { provide: PLANNING_VIEW, useValue: 'matrix' }],
  template: `
    <div class="page">
      <header class="screen-header">
        <div class="screen-header__text">
          <h1 class="screen-header__title">Финансовый план</h1>
        </div>
      </header>

      <div class="matrix-toolbar">
        <div class="period-switcher" role="group" aria-label="Первый месяц">
          <app-button variant="ghost" [iconOnly]="true" ariaLabel="Предыдущий месяц" (click)="state.shiftMonth(-1)"><app-icon name="chevron-left" /></app-button>
          <app-month-picker [month]="state.month()" (monthChange)="state.setMonth($event)" />
          <app-button variant="ghost" [iconOnly]="true" ariaLabel="Следующий месяц" (click)="state.shiftMonth(1)"><app-icon name="chevron" /></app-button>
          <app-button variant="secondary" [disabled]="state.month() === state.currentMonth()" (click)="state.setMonth(state.currentMonth())">Сегодня</app-button>
        </div>
        <div class="segmented" role="group" aria-label="Горизонт">
          @for (horizon of horizons; track horizon) {
            <button type="button" class="segmented__item" [attr.aria-pressed]="state.horizon() === horizon" (click)="setHorizon(horizon)">
              {{ monthsLabel(horizon) }}
            </button>
          }
        </div>
      </div>

      <lw-theme-slot name="planning.matrix" [fallback]="matrixRenderer" [vm]="vm()" (action)="onAction($event)" />

      <app-type-branches [branches]="typeBranches()" [currencyCode]="planCurrencyCode()" />
    </div>
  `,
  styleUrl: './matrix-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanningMatrixComponent {
  protected readonly state = inject(PlanningStateService);
  private readonly referenceData = inject(ReferenceDataApiService);
  private readonly operationTypesStore = inject(OperationTypesStore);
  private readonly planning = inject(PlanningApiService);
  private readonly debts = inject(DebtsApiService);

  readonly matrixRenderer = PlanningMatrixTableComponent;
  readonly horizons = PLANNING_HORIZONS;
  protected readonly monthsLabel = monthsLabel;

  readonly mode = signal<PlanningMatrixMode>('forecast');
  readonly expanded = signal<ReadonlySet<string>>(new Set());
  readonly names = signal<PlanningMatrixNames>(NO_NAMES);
  private readonly wallets = signal<{ id: string; name: string }[]>([]);

  readonly vm = computed(() =>
    buildPlanningMatrixViewModel({
      plan: this.state.plan(),
      loading: this.state.loading(),
      error: this.state.error(),
      mode: this.mode(),
      expanded: this.expanded(),
      names: this.names(),
      scopeText: planningScopeText(this.state.scope(), this.state.walletIds(), this.wallets()),
    }),
  );

  /** ADR-0018 §2: the period actual by branches of the type tree (server values). */
  readonly typeBranches = computed(() => this.state.plan()?.typeBranches ?? []);
  readonly planCurrencyCode = computed(() => {
    const plan = this.state.plan();
    return plan ? (this.names().currencyCodes.get(plan.currencyId) ?? null) : null;
  });

  constructor() {
    this.loadNames();
    inject(WalletsApiService)
      .list({ limit: 100 })
      .pipe(catchError(() => of(null)))
      .subscribe((page) => page && this.wallets.set(page.data.map(({ id, name }) => ({ id, name }))));
  }

  setHorizon(horizon: PlanningHorizon): void {
    this.state.setHorizon(horizon);
  }

  onAction(intent: PlanningMatrixIntent): void {
    switch (intent.type) {
      case 'set-mode':
        this.mode.set(intent.mode);
        break;
      case 'toggle-row':
        this.expanded.update((keys) => {
          const next = new Set(keys);
          if (!next.delete(intent.key)) next.add(intent.key);
          return next;
        });
        break;
      case 'retry':
        this.state.refresh();
        break;
    }
  }

  /** Names of operation types, plans, loans and currency codes; none of them is required to show the numbers. */
  private loadNames(): void {
    forkJoin({
      currencies: this.referenceData.listCurrencies({ limit: 100 }).pipe(
        map((page) => page.data),
        catchError(() => of([])),
      ),
      types: this.operationTypesStore.page().pipe(
        map((page) => page.data),
        catchError(() => of([])),
      ),
      plans: allPages((cursor) => this.planning.list({ limit: 100, cursor })),
      loans: allPages((cursor) => this.debts.listLoans({ limit: 100, cursor })),
    }).subscribe(({ currencies, types, plans, loans }) => {
      const typeNames = new Map(types.map((type) => [type.id, type.name]));
      this.names.set({
        currencyCodes: new Map(currencies.map((currency) => [currency.id, currency.code])),
        operationTypes: typeNames,
        plans: new Map(plans.map((plan) => [plan.id, plan.description?.trim() || typeNames.get(plan.operationTypeId) || 'План'])),
        loans: new Map(loans.map((loan) => [loan.id, loan.name])),
      });
    });
  }
}
