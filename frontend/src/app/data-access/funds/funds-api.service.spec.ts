import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { FundsApiService } from './funds-api.service';

const base = `${environment.apiBaseUrl}/funds`;

describe('FundsApiService', () => {
  let service: FundsApiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [HttpClientTestingModule] });
    service = TestBed.inject(FundsApiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  it('list adds includeClosed only when requested', () => {
    service.list().subscribe();
    const plain = httpMock.expectOne((req) => req.url === base);
    expect(plain.request.params.has('includeClosed')).toBe(false);
    plain.flush({ items: [], nextCursor: null });

    service.list({ includeClosed: true }).subscribe();
    const closed = httpMock.expectOne((req) => req.url === base);
    expect(closed.request.params.get('includeClosed')).toBe('true');
    closed.flush({ items: [], nextCursor: null });
  });

  it('reserve and release post the allocation to their endpoints', () => {
    const body = { walletId: 'w-1', amount: '50.00' };
    service.reserve('f-1', body as never).subscribe();
    const reserve = httpMock.expectOne(`${base}/f-1/reserve`);
    expect(reserve.request.method).toBe('POST');
    expect(reserve.request.body).toEqual(body);
    reserve.flush({});

    service.release('f-1', body as never).subscribe();
    const release = httpMock.expectOne(`${base}/f-1/release`);
    expect(release.request.method).toBe('POST');
    release.flush({});
  });

  it('recordSpending posts the expense against the goal to /funds/{id}/spendings', () => {
    const body = { walletId: 'w-1', operationTypeId: 'ot-1', amount: '40.00', spendingDate: '2026-12-01' };
    service.recordSpending('f-1', body).subscribe();
    const request = httpMock.expectOne(`${base}/f-1/spendings`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual(body);
    request.flush({});
  });

  it('reserve from an account and a spending in another currency with a manual rate and parts are posted as is', () => {
    service.reserve('f-1', { accountId: 'acc-usd', amount: '100' }).subscribe();
    const reserve = httpMock.expectOne(`${base}/f-1/reserve`);
    expect(reserve.request.body).toEqual({ accountId: 'acc-usd', amount: '100' });
    reserve.flush({});

    const spending = {
      walletId: 'w-1',
      operationTypeId: 'ot-1',
      amount: '150',
      spendingDate: '2026-12-01',
      currencyId: 'c-usd',
      manualRate: '0.92',
      parts: [{ accountId: 'acc-gbp', amount: '20', coveredAmount: '25' }],
    };
    service.recordSpending('f-1', spending).subscribe();
    const request = httpMock.expectOne(`${base}/f-1/spendings`);
    expect(request.request.body).toEqual(spending);
    request.flush({});
  });

  it('reserve propagates 409 fund-insufficient-free-funds', () => {
    let status: number | undefined;
    service.reserve('f-1', { walletId: 'w-1', amount: '999.00' } as never).subscribe({
      error: (error) => (status = error.status),
    });
    httpMock
      .expectOne(`${base}/f-1/reserve`)
      .flush({ type: 'fund-insufficient-free-funds', status: 409 }, { status: 409, statusText: 'Conflict' });
    expect(status).toBe(409);
  });

  it('update sends PATCH, close sends POST with an empty body', () => {
    service.update('f-1', { name: 'Отпуск' } as never).subscribe();
    const patch = httpMock.expectOne(`${base}/f-1`);
    expect(patch.request.method).toBe('PATCH');
    patch.flush({});

    service.close('f-1').subscribe();
    const close = httpMock.expectOne(`${base}/f-1/close`);
    expect(close.request.method).toBe('POST');
    expect(close.request.body).toEqual({});
    close.flush({});
  });

  it('listWalletReservations reads /funds/wallet-reservations', () => {
    let result: unknown;
    service.listWalletReservations().subscribe((items) => (result = items));
    const req = httpMock.expectOne(`${base}/wallet-reservations`);
    expect(req.request.method).toBe('GET');
    req.flush([]);
    expect(result).toEqual([]);
  });

  it('reserve plans: list, get, create, update (PATCH, whole body) and delete under the fund', () => {
    const request = { accountId: 'a-1', amount: '150.50', frequency: 'Monthly' as const, startDate: '2026-12-10', endDate: null };

    service.listReservePlans('f-1').subscribe();
    const list = httpMock.expectOne(`${base}/f-1/reserve-plans`);
    expect(list.request.method).toBe('GET');
    list.flush([]);

    service.getReservePlan('f-1', 'rp-1').subscribe();
    const get = httpMock.expectOne(`${base}/f-1/reserve-plans/rp-1`);
    expect(get.request.method).toBe('GET');
    get.flush({});

    service.createReservePlan('f-1', request).subscribe();
    const create = httpMock.expectOne(`${base}/f-1/reserve-plans`);
    expect(create.request.method).toBe('POST');
    expect(create.request.body).toEqual(request);
    create.flush({});

    service.updateReservePlan('f-1', 'rp-1', { ...request, frequency: 'Once' }).subscribe();
    const update = httpMock.expectOne(`${base}/f-1/reserve-plans/rp-1`);
    expect(update.request.method).toBe('PATCH');
    expect(update.request.body.amount).toBe('150.50');
    update.flush({});

    service.deleteReservePlan('f-1', 'rp-1').subscribe();
    const remove = httpMock.expectOne(`${base}/f-1/reserve-plans/rp-1`);
    expect(remove.request.method).toBe('DELETE');
    remove.flush(null, { status: 204, statusText: 'No Content' });
  });
});
