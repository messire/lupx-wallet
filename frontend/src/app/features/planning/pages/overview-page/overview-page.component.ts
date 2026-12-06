import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { catchError, of } from 'rxjs';
import { ThemeSlotComponent } from '../../../../core/theme/theme-slot.component';
import { ReferenceDataApiService } from '../../../../data-access/reference-data/reference-data-api.service';
import { WalletsApiService } from '../../../../data-access/wallets/wallets-api.service';
import { PlanningOverviewViewComponent } from '../../components/planning-overview/planning-overview-view.component';
import { PLANNING_HORIZONS, PlanningHorizon, toPlanningQueryParams } from '../../state/planning-query';
import { PlanningStateService } from '../../state/planning-state.service';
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
 * Period: the month (default) or `horizon` months from it. The mode is the page's own (not a URL param): an entry
 * with an explicit `horizon` in the URL (e.g. the redirect of the old `/analytics/forecast?months=N`) opens the
 * horizon, otherwise the month.
 */
@Component({
  selector: 'app-planning-overview',
  standalone: true,
  imports: [ThemeSlotComponent],
  providers: [PlanningStateService],
  template: `
    <div class="page">
      <lw-theme-slot name="planning.overview" [fallback]="renderer" [vm]="vm()" (action)="onAction($event)" />
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanningOverviewComponent {
  private readonly state = inject(PlanningStateService);
  private readonly route = inject(ActivatedRoute);

  readonly renderer = PlanningOverviewViewComponent;

  private readonly currencies = signal<{ id: string; code: string }[]>([]);
  private readonly wallets = signal<{ id: string; name: string }[]>([]);

  readonly period = computed<PlanningOverviewPeriod>(() =>
    this.state.periodMode() === 'horizon' && this.state.horizon() !== 1 ? (this.state.horizon() as 3 | 6 | 12) : 'month',
  );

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
    });
  });

  constructor() {
    if (this.route.snapshot.queryParamMap.has('horizon')) {
      this.state.setPeriodMode('horizon');
    }
    // Lookups only name things; the amounts and the warnings do not depend on them.
    inject(ReferenceDataApiService)
      .listCurrencies({ limit: 100 })
      .pipe(catchError(() => of(null)))
      .subscribe((page) => page && this.currencies.set(page.data.map(({ id, code }) => ({ id, code }))));
    inject(WalletsApiService)
      .list({ limit: 100 })
      .pipe(catchError(() => of(null)))
      .subscribe((page) => page && this.wallets.set(page.data.filter((wallet) => !wallet.isArchived).map(({ id, name }) => ({ id, name }))));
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
        if (intent.period === 'month') {
          this.state.setPeriodMode('month');
        } else if ((PLANNING_HORIZONS as readonly number[]).includes(intent.period)) {
          this.state.setHorizon(intent.period as PlanningHorizon);
          this.state.setPeriodMode('horizon');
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
    }
  }
}
