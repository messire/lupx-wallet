import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { catchError, of } from 'rxjs';
import { readAllPages } from '@shared/pagination/cursor-page';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { PlanningApiService } from '../../../../data-access/planning/planning-api.service';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { ManualRateDialogComponent } from '../../components/manual-rate-dialog/manual-rate-dialog.component';
import { PlanningOverviewViewComponent } from '../../components/planning-overview/planning-overview-view.component';
import { PLANNING_OVERVIEW_HORIZONS, toPlanningQueryParams } from '../../state/planning-query';
import { PlanRateActions } from '../../state/plan-rate-actions.service';
import { PLANNING_VIEW, PlanningStateService } from '../../state/planning-state.service';
import {
  PlanningOverviewIntent,
  PlanningOverviewPeriod,
  PlanningOverviewViewModel,
  buildPlanningOverviewViewModel,
} from '../../view-models/planning-overview.view-model';

/**
 * «Планирование → Обзор» (`/planning`, ADR-0017 §11, UC-34) — the entry tab of the section. Owner of slot
 * `planning.overview`: the shared state (month, horizon, currency, scope — in the URL) and the read model come from
 * {@link PlanningStateService}; the page adds the currency and wallet lookups and the period mode.
 *
 * Period: the month (default) or 3/6/12 months from it — the URL param `period` (the redirect of the old
 * `/analytics/forecast?months=N` writes it). It is the Обзор's own: the matrix horizon never changes it.
 *
 * #142 (ADR-0031): the commands of the plan issues — «Обновить курсы» and «Указать вручную» — run here ({@link PlanRateActions})
 * and end with a reload of the read model for the same query (period, currency and wallets stay in the URL).
 */
@Component({
  selector: 'app-planning-overview',
  standalone: true,
  imports: [ThemeSlotComponent, ManualRateDialogComponent],
  providers: [PlanningStateService, PlanRateActions, { provide: PLANNING_VIEW, useValue: 'overview' }],
  template: `
    <div class="page">
      <lw-theme-slot name="planning.overview" [fallback]="renderer" [vm]="vm()" (action)="onAction($event)" />
      <app-manual-rate-dialog
        [rate]="rateActions.dialog()?.rate ?? null"
        [saving]="rateActions.saving()"
        [error]="rateActions.dialogError()"
        (save)="rateActions.save($event, recalculate)"
        (closed)="rateActions.closeDialog()"
      />
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanningOverviewComponent {
  private readonly state = inject(PlanningStateService);
  private readonly planning = inject(PlanningApiService);
  readonly rateActions = inject(PlanRateActions);

  readonly renderer = PlanningOverviewViewComponent;

  private readonly currencies = signal<{ id: string; code: string }[]>([]);
  private readonly wallets = signal<{ id: string; name: string }[]>([]);
  /** Descriptions of planned transactions — read once, only when an issue names one (the read model has no names). */
  private readonly plannedTransactions = signal<{ id: string; name: string }[] | null>(null);
  private plannedRequested = false;
  /** «Расчёт и исполнение» expanded (#164): the owner keeps it, so a theme change (a new renderer) does not collapse it. */
  private readonly detailsOpen = signal(false);

  /** The recalculation after a command of an issue: the same query, so the period, currency and wallets stay. */
  readonly recalculate = (): void => this.state.refresh();

  readonly period = computed<PlanningOverviewPeriod>(() => this.state.overviewPeriod());

  readonly vm = computed<PlanningOverviewViewModel>(() => {
    const query = this.state.query();
    const shared = toPlanningQueryParams(query, this.state.currentMonth());
    const sharedQuery: Record<string, string | string[]> = {};
    for (const [key, value] of Object.entries(shared)) {
      if (value !== null && value !== undefined) {
        sharedQuery[key] = value as string | string[];
      }
    }
    return buildPlanningOverviewViewModel({
      plan: this.state.plan(),
      loading: this.state.loading(),
      error: this.state.error(),
      month: query.month,
      currentMonth: this.state.currentMonth(),
      period: this.period(),
      currencyId: query.currencyId,
      scope: query.scope,
      walletIds: query.walletIds,
      currencies: this.currencies(),
      wallets: this.wallets(),
      sharedQuery,
      plannedTransactions: this.plannedTransactions() ?? [],
      issueState: this.rateActions.state(this.state.loading()),
      detailsOpen: this.detailsOpen(),
    });
  });

  constructor() {
    // Lookups only name things; the amounts and the warnings do not depend on them.
    inject(ReferenceDataApiService)
      .listCurrencies({ limit: 100 })
      .pipe(catchError(() => of(null)))
      .subscribe((page) => page && this.currencies.set(page.data.map(({ id, code }) => ({ id, code }))));
    inject(WalletsApiService)
      .list({ limit: 100 })
      .pipe(catchError(() => of(null)))
      .subscribe((page) => page && this.wallets.set(page.data.filter((wallet) => !wallet.isArchived).map(({ id, name }) => ({ id, name }))));
    effect(() => {
      const named = this.state.plan()?.exclusions.some((exclusion) => !!exclusion.plannedTransactionId) ?? false;
      if (named && !this.plannedRequested) {
        this.plannedRequested = true;
        readAllPages((cursor) => this.planning.list({ limit: 100, cursor }))
          .pipe(catchError(() => of(null)))
          .subscribe((plans) => plans && this.plannedTransactions.set(plans.flatMap((plan) => (plan.description ? [{ id: plan.id, name: plan.description }] : []))));
      }
    });
  }

  onAction(intent: PlanningOverviewIntent): void {
    switch (intent.type) {
      case 'month':
        this.state.setMonth(intent.month);
        break;
      case 'shift-month':
        this.state.shiftMonth(intent.delta);
        break;
      case 'current-month':
        this.state.setMonth(this.state.currentMonth());
        break;
      case 'period':
        if (intent.period === 'month' || (PLANNING_OVERVIEW_HORIZONS as readonly number[]).includes(intent.period)) {
          this.state.setOverviewPeriod(intent.period);
        }
        break;
      case 'currency':
        this.state.setCurrency(intent.currencyId);
        break;
      case 'scope':
        this.state.setScope(intent.scope, intent.walletIds);
        break;
      case 'retry':
        this.state.refresh();
        break;
      case 'details':
        this.detailsOpen.set(intent.open);
        break;
      case 'issue':
        this.rateActions.handle(
          this.vm().issues.find((issue) => issue.key === intent.issueKey),
          intent.actionId,
          this.recalculate,
        );
        break;
    }
  }
}
