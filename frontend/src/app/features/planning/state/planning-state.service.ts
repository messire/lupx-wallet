import { DestroyRef, Injectable, InjectionToken, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { Observable, Subject, catchError, combineLatest, distinctUntilChanged, filter, map, merge, of, startWith, switchMap } from 'rxjs';
import { DataMutation, DataMutationsService } from '../../../core/http/data-mutations';
import { extractErrorMessage } from '../../../core/http/problem-details';
import { FinancialPlan, FinancialPlanParams, FinancialPlanScopeKind } from '../../../data-access/reporting/financial-plan.models';
import { ReportingApiService } from '../../../data-access/reporting/reporting-api.service';
import { shiftMonth, todayIsoDate } from '@shared/ui/date-input/calendar-date';
import {
  DEFAULT_PLANNING_SCOPE,
  PlanningHorizon,
  PlanningOverviewPeriod,
  PlanningQuery,
  PlanningView,
  parsePlanningQuery,
  sameFinancialPlanParams,
  toFinancialPlanParams,
  toPlanningQueryParams,
} from './planning-query';

/**
 * Writes that change the financial plan: plans and occurrences, operations and transfers, loans, funds and reserve
 * plans, budgets and expense categories (their operation types change the budget estimate), wallets and accounts,
 * exchange rates. Other reference data (currencies, operation types, creditors) does not.
 */
const FINANCIAL_PLAN_SOURCES = /\/(planned-transactions|operations|transfers|loans|funds|budgets|expense-categories|wallets|exchange-rates)(\/|$)/;

/**
 * The tab that owns the state (`providers: [PlanningStateService, { provide: PLANNING_VIEW, useValue: 'matrix' }]`):
 * the period of the very first request is the tab's own, so entering a tab never sends a request for another period.
 * Default — the calendar (one month).
 */
export const PLANNING_VIEW = new InjectionToken<PlanningView>('PLANNING_VIEW', { factory: () => 'calendar' });

export function affectsFinancialPlan(mutation: DataMutation): boolean {
  return FINANCIAL_PLAN_SOURCES.test(mutation.url.split('?')[0]);
}

/** One load of the read model: the last plan stays shown while the next one loads or after an error. */
interface PlanLoadState {
  plan: FinancialPlan | null;
  loading: boolean;
  error: string | null;
}

/**
 * Shared state of the «Планирование» tabs (ADR-0017 §11). The period (month, horizon), the currency and the wallet
 * scope live in the URL query, so they survive a reload, back/forward and the tab switch (the section tab links carry
 * them). The financial plan (GET /reporting/financial-plan) loads for the current params: a newer request cancels the
 * stale one (switchMap), a confirmed write of a plan, operation, loan, fund… reloads it ({@link DataMutationsService}).
 * Money is never computed here — the read model is shown as the server returns it (ADR-0011 п. 9).
 *
 * Provided by each tab page (`providers: [PlanningStateService]`): its lifetime is the page's, nothing loads in the
 * background after the user leaves «Планирование».
 */
@Injectable()
export class PlanningStateService {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly reporting = inject(ReportingApiService);
  private readonly mutations = inject(DataMutationsService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly view = inject(PLANNING_VIEW);
  private readonly refresh$ = new Subject<void>();

  /** The month "today" falls in — the default `month` (a link without it always opens the current month). */
  readonly currentMonth = signal(todayIsoDate().slice(0, 7));

  private readonly query$: Observable<PlanningQuery> = this.route.queryParamMap.pipe(
    map((params) => parsePlanningQuery(params, this.currentMonth())),
  );

  readonly query = toSignal(this.query$, { requireSync: true });
  readonly month = computed(() => this.query().month);
  readonly horizon = computed(() => this.query().horizon);
  readonly overviewPeriod = computed(() => this.query().overviewPeriod);
  readonly currencyId = computed(() => this.query().currencyId);
  readonly scope = computed(() => this.query().scope);
  readonly walletIds = computed(() => this.query().walletIds);

  /** GET /reporting/financial-plan params of the current state (the period is explicit). */
  readonly requestParams$: Observable<FinancialPlanParams> = this.query$.pipe(
    map((query) => toFinancialPlanParams(query, this.view)),
    distinctUntilChanged(sameFinancialPlanParams),
  );

  private readonly load = signal<PlanLoadState>({ plan: null, loading: false, error: null });
  readonly plan = computed(() => this.load().plan);
  readonly loading = computed(() => this.load().loading);
  readonly error = computed(() => this.load().error);

  constructor() {
    const reload$ = merge(this.refresh$, this.mutations.changes$.pipe(filter(affectsFinancialPlan))).pipe(startWith(undefined));
    combineLatest([this.requestParams$, reload$])
      .pipe(
        // A new period/currency/scope or a reload cancels the request in flight: a late answer never overwrites a newer one.
        switchMap(([params]) => {
          this.load.update((state) => ({ ...state, loading: true, error: null }));
          return this.reporting.getFinancialPlan(params).pipe(
            map((plan): PlanLoadState => ({ plan, loading: false, error: null })),
            catchError((error: unknown) =>
              of<PlanLoadState>({
                plan: this.load().plan,
                loading: false,
                error: extractErrorMessage(error, 'Не удалось загрузить финансовый план.'),
              }),
            ),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((state) => this.load.set(state));
  }

  /** Reloads the read model with the same params (a retry after an error). */
  refresh(): void {
    this.refresh$.next();
  }

  setMonth(month: string): void {
    this.update({ month });
  }

  shiftMonth(delta: number): void {
    this.update({ month: shiftMonth(this.month(), delta) });
  }

  setHorizon(horizon: PlanningHorizon): void {
    this.update({ horizon });
  }

  /** Period of the Обзор (`period` in the URL; the month — no param). */
  setOverviewPeriod(overviewPeriod: PlanningOverviewPeriod): void {
    this.update({ overviewPeriod });
  }

  /** null — back to the server default currency. */
  setCurrency(currencyId: string | null): void {
    this.update({ currencyId });
  }

  /** `Wallets` needs at least one wallet; without it the default scope applies. */
  setScope(scope: FinancialPlanScopeKind, walletIds: readonly string[] = []): void {
    const wallets = scope === 'Wallets' ? [...new Set(walletIds)] : [];
    this.update(wallets.length === 0 && scope === 'Wallets' ? { scope: DEFAULT_PLANNING_SCOPE, walletIds: [] } : { scope, walletIds: wallets });
  }

  private update(change: Partial<PlanningQuery>): void {
    const next = { ...this.query(), ...change };
    this.router.navigate([], {
      relativeTo: this.route,
      queryParams: toPlanningQueryParams(next, this.currentMonth()),
      queryParamsHandling: 'merge',
    });
  }
}
