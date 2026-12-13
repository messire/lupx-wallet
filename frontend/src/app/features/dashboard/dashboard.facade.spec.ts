import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { DashboardFacade, RECENT_WINDOWS_DAYS } from './dashboard.facade';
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
    take('/operation-types/tree').flush(emptyPage);
  }

  function flushRecent(): void {
    for (let index = 0; index < RECENT_WINDOWS_DAYS.length; index++) {
      take('/operations').flush(emptyPage);
    }
  }

  it('reads the metrics from one server read model and loads no other report (ADR-0020 §3)', () => {
    facade.loadAll();
    const daily = take('/reporting/daily-finance');
    expect(daily.request.params.keys()).toEqual([]);
    daily.flush(dailyFinanceFixture());
    flushLookups();
    flushRecent();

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
    flushRecent();

    expect(facade.daily.value()).toEqual({ status: 'no-primary', data: null, error: null, stale: false });
    expect(facade.recent.value().status).toBe('empty');
  });

  it('keeps the previous answer and marks it stale when a refresh fails', () => {
    facade.loadAll();
    take('/reporting/daily-finance').flush(dailyFinanceFixture());
    flushLookups();
    flushRecent();

    facade.daily.load();
    expect(facade.daily.value()).toMatchObject({ status: 'success', stale: true });
    take('/reporting/daily-finance').flush(null, serverError);
    expect(facade.daily.value()).toMatchObject({ status: 'error', stale: true });
    expect(facade.daily.value().data?.balances.free.amount).toBe('1600.00');
  });

  it('after a quick entry re-reads the metrics, the journal and the wallets instead of adjusting an amount itself', () => {
    facade.loadAll();
    take('/reporting/daily-finance').flush(dailyFinanceFixture());
    flushLookups();
    flushRecent();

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
    flushRecent();
    expect(facade.daily.value().data?.dailyLimit.amount?.amount).toBe('75');
  });

  it('does not refresh after a failed write', () => {
    facade.loadAll();
    take('/reporting/daily-finance').flush(dailyFinanceFixture());
    flushLookups();
    flushRecent();

    let failed = false;
    facade.createOperation({ walletId: 'w-1', operationTypeId: 'ot', amount: '5', operationDate: facade.today, currencyId: 'c-usd' }).subscribe({
      error: () => (failed = true),
    });
    take('/operations').flush({ title: 'Ошибка' }, { status: 422, statusText: 'Unprocessable' });
    expect(failed).toBe(true);
    httpMock.expectNone(`${api}/reporting/daily-finance`);
  });

  it('finds the newest operations by widening the date window and reads every page of it', () => {
    facade.loadAll();
    take('/reporting/daily-finance').flush(dailyFinanceFixture());
    flushLookups();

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
