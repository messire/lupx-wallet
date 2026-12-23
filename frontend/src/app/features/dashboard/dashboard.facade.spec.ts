import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { DashboardFacade } from './dashboard.facade';
import { dailyFinanceFixture, emptyPage, operationFixture, usd } from './dashboard.testing';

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

  function flushLookups(): void {
    take('/wallets').flush(emptyPage);
    take('/currencies').flush(emptyPage);
  }

  /** Issue #137: the main page has no journal block — it never reads an operation list. */
  function expectNoOperationList(): void {
    httpMock.expectNone((request) => request.url === `${api}/operations` && request.method === 'GET');
  }

  it('reads the metrics from one server read model and loads no other report (ADR-0020 §3)', () => {
    facade.loadAll();
    const daily = take('/reporting/daily-finance');
    expect(daily.request.params.keys()).toEqual([]);
    daily.flush(dailyFinanceFixture());
    flushLookups();

    expect(facade.daily.value().status).toBe('success');
    expect(facade.daily.value().data?.dailyLimit.amount?.amount).toBe('80');
    httpMock.expectNone((request) => request.url.includes('/reporting/free-funds'));
    httpMock.expectNone((request) => request.url.includes('/reporting/spending-plans'));
    httpMock.expectNone((request) => request.url.includes('/budgets'));
  });

  it('turns a 404 into the no-primary state, not an error and not zeros', () => {
    facade.loadAll();
    take('/reporting/daily-finance').flush(null, notFound);
    flushLookups();

    expect(facade.daily.value()).toEqual({ status: 'no-primary', data: null, error: null, stale: false });
    expectNoOperationList();
  });

  it('keeps the previous answer and marks it stale when a refresh fails', () => {
    facade.loadAll();
    take('/reporting/daily-finance').flush(dailyFinanceFixture());
    flushLookups();

    facade.daily.load();
    expect(facade.daily.value()).toMatchObject({ status: 'success', stale: true });
    take('/reporting/daily-finance').flush(null, serverError);
    expect(facade.daily.value()).toMatchObject({ status: 'error', stale: true });
    expect(facade.daily.value().data?.balances.free.amount).toBe('1600.00');
  });

  it('after a quick entry re-reads the metrics and the wallets instead of adjusting an amount itself, and no journal', () => {
    facade.loadAll();
    take('/reporting/daily-finance').flush(dailyFinanceFixture());
    flushLookups();

    const request = { walletId: 'w-1', operationTypeId: 'ot-food', amount: '5', operationDate: facade.today, currencyId: 'c-usd' };
    let saved = false;
    facade.createOperation(request).subscribe(() => (saved = true));
    const post = take('/operations');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual(request);
    post.flush(operationFixture('new'));
    expect(saved).toBe(true);

    take('/reporting/daily-finance').flush(dailyFinanceFixture({ dailyLimit: { ...dailyFinanceFixture().dailyLimit, amount: usd('75') } }));
    take('/wallets').flush(emptyPage);
    expectNoOperationList();
    expect(facade.daily.value().data?.dailyLimit.amount?.amount).toBe('75');
    expect(facade.daily.value().data?.balances.free.amount).toBe('1600.00');
  });

  it('does not refresh after a failed write', () => {
    facade.loadAll();
    take('/reporting/daily-finance').flush(dailyFinanceFixture());
    flushLookups();

    let failed = false;
    facade.createOperation({ walletId: 'w-1', operationTypeId: 'ot', amount: '5', operationDate: facade.today, currencyId: 'c-usd' }).subscribe({
      error: () => (failed = true),
    });
    take('/operations').flush({ title: 'Ошибка' }, { status: 422, statusText: 'Unprocessable' });
    expect(failed).toBe(true);
    httpMock.expectNone(`${api}/reporting/daily-finance`);
  });

  it('loads the metrics and the lookups only: no operation list, no operation type lookup on open (issue #137)', () => {
    facade.loadAll();
    take('/reporting/daily-finance').flush(dailyFinanceFixture());
    flushLookups();
    expectNoOperationList();
    httpMock.expectNone((request) => request.url.includes('/operation-types'));
    expect(Object.keys(facade)).not.toContain('recent');
  });

  it('re-reads only the metrics on a new business date (issue #137: no journal windows ending today)', () => {
    facade.loadAll();
    take('/reporting/daily-finance').flush(dailyFinanceFixture());
    flushLookups();

    facade.refreshForNewDay();
    take('/reporting/daily-finance').flush(dailyFinanceFixture());
    expectNoOperationList();
  });
});
