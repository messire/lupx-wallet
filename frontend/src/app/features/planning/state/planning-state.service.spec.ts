import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { environment } from '../../../../environments/environment';
import { DataMutationsService } from '../../../core/http/data-mutations';
import { decemberFinancialPlan } from '../../../data-access/reporting/financial-plan.testing';
import { PLANNING_VIEW, PlanningStateService, affectsFinancialPlan } from './planning-state.service';

const url = `${environment.apiBaseUrl}/reporting/financial-plan`;

describe('PlanningStateService', () => {
  let httpMock: HttpTestingController;
  let router: Router;

  beforeEach(() => {
    // "Today" is pinned into December 2026 — the month of the fixtures: the URL omits the current month (the default).
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-15T12:00:00Z'));
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), PlanningStateService],
    });
  });

  afterEach(() => {
    vi.useRealTimers();
    httpMock.verify();
  });

  async function start(link: string): Promise<PlanningStateService> {
    httpMock = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    await router.navigateByUrl(link);
    return TestBed.inject(PlanningStateService);
  }

  const pending = (): TestRequest[] => httpMock.match((req) => req.url === url);

  it('loads the plan of the month from the URL and shows the server amounts as they are', async () => {
    const state = await start('/?month=2026-12');
    const [req] = pending();
    expect(req.request.params.get('from')).toBe('2026-12-01');
    expect(req.request.params.get('to')).toBe('2026-12-31');
    // UI default — SpendableIncluded (ADR-0020 §3); named explicitly, the API without the param stays IncludedInTotal.
    expect(req.request.params.get('scope')).toBe('SpendableIncluded');
    expect(state.scope()).toBe('SpendableIncluded');
    expect(state.loading()).toBe(true);

    req.flush(decemberFinancialPlan());
    expect(state.loading()).toBe(false);
    expect(state.plan()?.totals.schedule.activeIncome.amount).toBe('4000');
    expect(state.plan()?.totals.schedule.activeExpense.amount).toBe('1815');
  });

  it('a deep link with the legacy scope keeps it after refresh', async () => {
    const state = await start('/?scope=IncludedInTotal');
    const [req] = pending();
    expect(req.request.params.get('scope')).toBe('IncludedInTotal');
    expect(state.scope()).toBe('IncludedInTotal');
    req.flush(decemberFinancialPlan());
  });

  it('the matrix asks for horizon months from the very first request; scope and wallets go to the request', async () => {
    TestBed.overrideProvider(PLANNING_VIEW, { useValue: 'matrix' });
    await start('/?month=2026-12&horizon=6&period=12&scope=Wallets&walletIds=w-1&walletIds=w-2&currencyId=c-eur');
    const requests = pending();
    expect(requests).toHaveLength(1);
    const [req] = requests;
    expect(req.request.params.get('to')).toBe('2027-05-31');
    expect(req.request.params.get('scope')).toBe('Wallets');
    expect(req.request.params.getAll('walletIds')).toEqual(['w-1', 'w-2']);
    expect(req.request.params.get('currencyId')).toBe('c-eur');
    req.flush(decemberFinancialPlan());
  });

  it('the Обзор asks for its own `period` (not the matrix horizon) from the very first request', async () => {
    TestBed.overrideProvider(PLANNING_VIEW, { useValue: 'overview' });
    const state = await start('/?month=2026-12&horizon=6&period=3');
    const requests = pending();
    expect(requests).toHaveLength(1);
    expect(requests[0].request.params.get('to')).toBe('2027-02-28');
    requests[0].flush(decemberFinancialPlan());

    state.setOverviewPeriod('month');
    await new Promise((resolve) => setTimeout(resolve));
    expect(router.url).toBe('/?horizon=6');
    const [month] = pending();
    expect(month.request.params.get('to')).toBe('2026-12-31');
    month.flush(decemberFinancialPlan());
  });

  it('a newer period cancels the stale request: a late answer never shows', async () => {
    const state = await start('/?month=2026-12');
    const [first] = pending();
    state.setMonth('2027-01');
    await TestBed.inject(Router).navigated;
    await new Promise((resolve) => setTimeout(resolve));
    const [second] = pending();
    expect(first.cancelled).toBe(true);
    expect(second.request.params.get('from')).toBe('2027-01-01');
    second.flush({ ...decemberFinancialPlan(), from: '2027-01-01', to: '2027-01-31' });
    expect(state.plan()?.from).toBe('2027-01-01');
  });

  it('reloads after a confirmed write of a plan, operation or loan — not after reference data', async () => {
    const state = await start('/?month=2026-12');
    pending()[0].flush(decemberFinancialPlan());
    const mutations = TestBed.inject(DataMutationsService);

    mutations.notify({ method: 'POST', url: `${environment.apiBaseUrl}/planned-transactions/p-1/occurrences/2026-12-02/execute` });
    const reloads = pending();
    expect(reloads).toHaveLength(1);
    expect(state.plan()).not.toBeNull(); // the last plan stays shown while the reload runs
    reloads[0].flush(decemberFinancialPlan());

    mutations.notify({ method: 'POST', url: `${environment.apiBaseUrl}/currencies` });
    expect(pending()).toHaveLength(0);
  });

  it('a query param of another kind (planId) does not reload', async () => {
    await start('/?month=2026-12');
    pending()[0].flush(decemberFinancialPlan());
    await router.navigateByUrl('/?month=2026-12&planId=p-1');
    expect(pending()).toHaveLength(0);
  });

  it('an error keeps the last plan and refresh() retries', async () => {
    const state = await start('/?month=2026-12');
    pending()[0].flush(decemberFinancialPlan());
    state.refresh();
    pending()[0].flush({ title: 'Нет основного кошелька' }, { status: 404, statusText: 'Not Found' });
    expect(state.error()).toBeTruthy();
    expect(state.plan()?.totals.schedule.netPlannedFlow.amount).toBe('2185');

    state.refresh();
    pending()[0].flush(decemberFinancialPlan());
    expect(state.error()).toBeNull();
  });

  it('setters keep the state in the URL and omit defaults', async () => {
    const state = await start('/?month=2027-03&planId=p-1');
    pending()[0].flush(decemberFinancialPlan());

    state.setHorizon(12);
    await new Promise((resolve) => setTimeout(resolve));
    expect(router.url).toBe('/?month=2027-03&planId=p-1&horizon=12');

    state.setScope('Wallets', ['w-1', 'w-2']);
    await new Promise((resolve) => setTimeout(resolve));
    expect(router.url).toContain('scope=Wallets&walletIds=w-1&walletIds=w-2');
    httpMock.match(() => true).forEach((req) => req.flush(decemberFinancialPlan()));

    state.setScope('Wallets', []);
    await new Promise((resolve) => setTimeout(resolve));
    expect(state.scope()).toBe('SpendableIncluded');
    expect(router.url).not.toContain('scope=');
    httpMock.match(() => true).forEach((req) => req.flush(decemberFinancialPlan()));

    state.setScope('IncludedInTotal');
    await new Promise((resolve) => setTimeout(resolve));
    expect(router.url).toContain('scope=IncludedInTotal');
    const [legacy] = pending();
    expect(legacy.request.params.get('scope')).toBe('IncludedInTotal');
    httpMock.match(() => true).forEach((req) => req.flush(decemberFinancialPlan()));

    state.setMonth(state.currentMonth());
    await new Promise((resolve) => setTimeout(resolve));
    expect(router.url).not.toContain('month=');
    httpMock.match(() => true).forEach((req) => req.flush(decemberFinancialPlan()));
  });

  it('affectsFinancialPlan knows the sources of the read model', () => {
    const at = (path: string) => affectsFinancialPlan({ method: 'POST', url: `${environment.apiBaseUrl}${path}` });
    expect(at('/operations')).toBe(true);
    expect(at('/loans/l-1/payments')).toBe(true);
    expect(at('/funds/f-1/allocations')).toBe(true);
    expect(at('/budgets/b-1/limits/c-1')).toBe(true);
    expect(at('/expense-categories/c-1')).toBe(true);
    expect(at('/expense-categories/c-1/operation-types')).toBe(true);
    expect(at('/operation-types')).toBe(false);
    expect(at('/currencies')).toBe(false);
  });
});
