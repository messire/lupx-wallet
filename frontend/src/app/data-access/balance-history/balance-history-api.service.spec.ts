import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { BalanceHistoryApiService } from './balance-history-api.service';

describe('BalanceHistoryApiService', () => {
  let service: BalanceHistoryApiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [HttpClientTestingModule] });
    service = TestBed.inject(BalanceHistoryApiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  it('requests balance without a date parameter when none is provided', () => {
    service.getBalanceOnDate('wallet-1').subscribe();

    const req = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance`);
    expect(req.request.params.has('date')).toBe(false);
    req.flush({ walletId: 'wallet-1', date: '2026-09-01', balance: { amount: '10.00', currencyId: 'c-1' } });
  });

  it('requests balance with a date parameter when provided', () => {
    service.getBalanceOnDate('wallet-1', '2026-06-01').subscribe();

    const req = httpMock.expectOne(
      (r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance` && r.params.get('date') === '2026-06-01',
    );
    req.flush({ walletId: 'wallet-1', date: '2026-06-01', balance: { amount: '10.00', currencyId: 'c-1' } });
  });

  it('requests history with from/to and optional cursor', () => {
    service.listHistory('wallet-1', '2026-01-01', '2026-01-31', { cursor: 'abc', limit: 20 }).subscribe();

    const req = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance-history`);
    expect(req.request.params.get('from')).toBe('2026-01-01');
    expect(req.request.params.get('to')).toBe('2026-01-31');
    expect(req.request.params.get('cursor')).toBe('abc');
    expect(req.request.params.get('limit')).toBe('20');
    req.flush({ data: [], pagination: { nextCursor: null, hasMore: false } });
  });

  describe('accounts and the display currency (ADR-0012 К5)', () => {
    it('getBalanceOnDate and listHistory pass accountId', () => {
      service.getBalanceOnDate('w-1', '2026-06-01', 'acc-1').subscribe();
      const balance = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/w-1/balance`);
      expect(balance.request.params.get('accountId')).toBe('acc-1');
      expect(balance.request.params.get('date')).toBe('2026-06-01');
      balance.flush({});

      service.listHistory('w-1', '2026-01-01', '2026-01-31', { accountId: 'acc-1' }).subscribe();
      const history = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/w-1/balance-history`);
      expect(history.request.params.get('accountId')).toBe('acc-1');
      history.flush({ data: [], pagination: { nextCursor: null, hasMore: false } });
    });

    it('getBalanceOnDate without an account sends no accountId', () => {
      service.getBalanceOnDate('w-1').subscribe();
      const balance = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/w-1/balance`);
      expect(balance.request.params.has('accountId')).toBe(false);
      balance.flush({});
    });

    it('listDisplayHistory reads GET /wallets/{id}/display-balance-history with the range and the page', () => {
      service.listDisplayHistory('w-1', '2026-01-01', '2026-01-31', { cursor: 'c-1', limit: 50 }).subscribe();
      const req = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/w-1/display-balance-history`);
      expect(req.request.params.get('from')).toBe('2026-01-01');
      expect(req.request.params.get('to')).toBe('2026-01-31');
      expect(req.request.params.get('cursor')).toBe('c-1');
      expect(req.request.params.get('limit')).toBe('50');
      req.flush({ walletId: 'w-1', displayCurrencyId: 'c-usd', data: [], pagination: { nextCursor: null, hasMore: false } });
    });
  });
});
