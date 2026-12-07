import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { DashboardFacade, RECENT_WINDOWS_DAYS } from './dashboard.facade';
import {
  debtsFixture,
  emptyPage,
  executionFixture,
  financialPlanFixture,
  freeFundsFixture,
  operationFixture,
  upcomingFixture,
} from './dashboard.testing';

const api = environment.apiBaseUrl;
const notFound = { status: 404, statusText: 'Not Found' };
const serverError = { status: 500, statusText: 'Server Error' };

describe('DashboardFacade', () => {
  let httpMock: HttpTestingController;
  let facade: DashboardFacade;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), DashboardFacade],
    });
    httpMock = TestBed.inject(HttpTestingController);
    facade = TestBed.inject(DashboardFacade);
  });

  afterEach(() => httpMock.verify());

  function take(path: string): TestRequest {
    return httpMock.expectOne((request) => request.url === `${api}${path}`);
  }

  /** Answers the lookups and the non-reporting sources with empty data. */
  function flushSecondarySources(options: { wallets?: unknown } = {}): void {
    take('/wallets').flush(options.wallets ?? emptyPage);
    take('/currencies').flush(emptyPage);
    take('/operation-types/tree').flush(emptyPage);
    take('/budgets').flush(emptyPage);
    take('/funds').flush(emptyPage);
    take('/reporting/spending-plans').flush({ asOf: '2026-12-07', items: [] });
    for (let index = 0; index < RECENT_WINDOWS_DAYS.length; index++) {
      take('/operations').flush(emptyPage);
    }
  }

  it('starts every source in parallel and keeps the blocks independent when one fails', () => {
    facade.loadAll();
    const free = take('/reporting/free-funds');
    const upcoming = take('/reporting/upcoming-payments');
    const debts = take('/reporting/debts-summary');
    const forecast = take('/reporting/financial-plan');
    expect(upcoming.request.params.get('days')).toBe('30');
    expect(forecast.request.params.keys()).toEqual([]);

    debts.flush({ title: 'Ошибка', detail: 'Отчёт недоступен' }, serverError);
    free.flush(freeFundsFixture());
    upcoming.flush(upcomingFixture());
    forecast.flush(financialPlanFixture());
    flushSecondarySources();

    expect(facade.debts.value()).toMatchObject({ status: 'error', error: 'Отчёт недоступен', data: null });
    expect(facade.freeFunds.value().status).toBe('success');
    expect(facade.upcoming.value().status).toBe('success');
    expect(facade.forecast.value().status).toBe('success');
    expect(facade.risksStatus()).toBe('partial');

    // A local retry reloads only that block.
    facade.debts.load();
    expect(facade.debts.value().status).toBe('loading');
    take('/reporting/debts-summary').flush(debtsFixture());
    expect(facade.debts.value().status).toBe('success');
    expect(facade.freeFunds.value().data?.freeAmount.amount).toBe('3250.00');
  });

  it('turns a reporting 404 into the no-primary state, not an error and not zeros', () => {
    facade.loadAll();
    take('/reporting/free-funds').flush(null, notFound);
    take('/reporting/upcoming-payments').flush(null, notFound);
    take('/reporting/debts-summary').flush(null, notFound);
    take('/reporting/financial-plan').flush(null, notFound);
    flushSecondarySources();

    expect(facade.freeFunds.value()).toEqual({ status: 'no-primary', data: null, error: null, stale: false });
    expect(facade.forecast.value().status).toBe('no-primary');
    expect(facade.risksStatus()).toBe('no-primary');
    expect(facade.recent.value().status).toBe('empty');
    expect(facade.funds.value().status).toBe('empty');
    expect(facade.budget.value().status).toBe('empty');
  });

  it('keeps the previous answer and marks it stale when a refresh fails', () => {
    facade.loadAll();
    take('/reporting/free-funds').flush(freeFundsFixture());
    take('/reporting/upcoming-payments').flush(upcomingFixture());
    take('/reporting/debts-summary').flush(debtsFixture());
    take('/reporting/financial-plan').flush(financialPlanFixture());
    flushSecondarySources();

    facade.freeFunds.load();
    expect(facade.freeFunds.value()).toMatchObject({ status: 'success', stale: true });
    take('/reporting/free-funds').flush(null, serverError);
    expect(facade.freeFunds.value()).toMatchObject({ status: 'error', stale: true });
    expect(facade.freeFunds.value().data?.freeAmount.amount).toBe('3250.00');
  });

  it('shows the budget of the primary wallet currency and switches to another currency on request', () => {
    facade.loadAll();
    take('/reporting/free-funds').flush(freeFundsFixture());
    take('/reporting/upcoming-payments').flush(upcomingFixture());
    take('/reporting/debts-summary').flush(debtsFixture());
    take('/reporting/financial-plan').flush(financialPlanFixture());
    take('/currencies').flush(emptyPage);
    take('/operation-types/tree').flush(emptyPage);
    take('/funds').flush(emptyPage);
    take('/reporting/spending-plans').flush({ asOf: '2026-12-07', items: [] });
    for (let index = 0; index < RECENT_WINDOWS_DAYS.length; index++) {
      take('/operations').flush(emptyPage);
    }

    const budgets = take('/budgets');
    expect(budgets.request.params.get('month')).toBe(facade.currentMonth);
    budgets.flush({
      data: [
        { id: 'b-eur', month: facade.currentMonth, currencyId: 'c-eur', limits: [], createdAt: '', updatedAt: '' },
        { id: 'b-usd', month: facade.currentMonth, currencyId: 'c-usd', limits: [], createdAt: '', updatedAt: '' },
      ],
      pagination: { nextCursor: null, hasMore: false },
    });
    take('/wallets').flush({ data: [{ id: 'w-1', displayCurrencyId: 'c-usd', isPrimary: true }], pagination: { nextCursor: null, hasMore: false } });
    take('/budgets/b-usd/execution').flush(executionFixture({ limit: '4000', budgetedActual: '2140', remaining: '1860', actual: '2140' }));
    expect(facade.budget.value().data?.selected.id).toBe('b-usd');

    facade.selectBudget('b-eur');
    take('/budgets').flush({
      data: [
        { id: 'b-eur', month: facade.currentMonth, currencyId: 'c-eur', limits: [], createdAt: '', updatedAt: '' },
        { id: 'b-usd', month: facade.currentMonth, currencyId: 'c-usd', limits: [], createdAt: '', updatedAt: '' },
      ],
      pagination: { nextCursor: null, hasMore: false },
    });
    take('/budgets/b-eur/execution').flush(executionFixture({ limit: '0', budgetedActual: '0', remaining: '0', actual: '0' }, { budgetId: 'b-eur', currencyId: 'c-eur' }));
    expect(facade.budget.value().data?.selected.id).toBe('b-eur');
  });

  it('finds the newest operations by widening the date window and reads every page of it', () => {
    facade.loadAll();
    take('/reporting/free-funds').flush(freeFundsFixture());
    take('/reporting/upcoming-payments').flush(upcomingFixture());
    take('/reporting/debts-summary').flush(debtsFixture());
    take('/reporting/financial-plan').flush(financialPlanFixture());
    take('/wallets').flush(emptyPage);
    take('/currencies').flush(emptyPage);
    take('/operation-types/tree').flush(emptyPage);
    take('/budgets').flush(emptyPage);
    take('/funds').flush(emptyPage);
    take('/reporting/spending-plans').flush({ asOf: '2026-12-07', items: [] });

    // First window: only two operations — not enough, the window widens.
    const first = take('/operations');
    expect(first.request.params.get('dateTo')).toBe(facade.today);
    first.flush({ data: [operationFixture('a'), operationFixture('b')], pagination: { nextCursor: null, hasMore: false } });

    // Second window: two pages.
    const secondPage1 = take('/operations');
    secondPage1.flush({
      data: [operationFixture('o7'), operationFixture('o6'), operationFixture('o5', { isDeleted: true })],
      pagination: { nextCursor: 'next', hasMore: true },
    });
    const secondPage2 = take('/operations');
    expect(secondPage2.request.params.get('cursor')).toBe('next');
    secondPage2.flush({
      data: [operationFixture('o4'), operationFixture('o3', { kind: 'Transfer', operationTypeId: null }), operationFixture('o2'), operationFixture('o1')],
      pagination: { nextCursor: null, hasMore: false },
    });

    expect(facade.recent.value().data?.operations.map((operation) => operation.id)).toEqual(['o7', 'o6', 'o4', 'o2', 'o1']);
    expect(facade.recent.value().data?.windowDays).toBe(RECENT_WINDOWS_DAYS[1]);
  });
});
