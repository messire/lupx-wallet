import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { CreateWalletRequest, Wallet } from './wallets-api.models';
import { WalletsApiService } from './wallets-api.service';

const created: Wallet = {
  id: 'w-1',
  name: 'Евро',
  walletTypeId: 'wt-1',
  purposeDescription: null,
  currencyId: 'c-eur',
  initialBalance: { amount: '10', currencyId: 'c-eur' },
  displayCurrencyId: 'c-eur',
  balanceRatesAsOfDate: null,
  excludedAccountIds: [],
  accounts: [],
  accountingStartDate: '2026-09-01',
  currentBalance: { amount: '10', currencyId: 'c-eur' },
  includeInTotal: true,
  isPrimary: false,
  isArchived: false,
  displayOrder: 0,
  color: null,
  icon: null,
  createdAt: '2026-09-01T00:00:00Z',
  updatedAt: '2026-09-01T00:00:00Z',
};

describe('WalletsApiService (ADR-0004 §7: wallets are created by currency code)', () => {
  let service: WalletsApiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [HttpClientTestingModule] });
    service = TestBed.inject(WalletsApiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  it('get sends GET /wallets/{id} (wallet detail, R4)', () => {
    let result: Wallet | undefined;
    service.get('w-1').subscribe((wallet) => (result = wallet));

    const req = httpMock.expectOne(`${environment.apiBaseUrl}/wallets/w-1`);
    expect(req.request.method).toBe('GET');
    req.flush(created);
    expect(result).toEqual(created);
  });

  it('create sends POST /wallets with currencyCode and without currencyId', () => {
    const request: CreateWalletRequest = {
      name: 'Евро',
      walletTypeId: 'wt-1',
      currencyCode: 'EUR',
      initialBalanceAmount: '10',
      accountingStartDate: '2026-09-01',
      includeInTotal: true,
      displayOrder: 0,
    };
    let result: Wallet | undefined;
    service.create(request).subscribe((value) => (result = value));

    const req = httpMock.expectOne(`${environment.apiBaseUrl}/wallets`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(request);
    expect(req.request.body.currencyCode).toBe('EUR');
    expect('currencyId' in req.request.body).toBe(false);
    req.flush(created, { status: 201, statusText: 'Created' });

    expect(result).toEqual(created);
  });

  it('create propagates 400 (currency is not available) to the subscriber', () => {
    let status: number | undefined;
    service
      .create({ name: 'X', walletTypeId: 'wt-1', currencyCode: 'XXX', initialBalanceAmount: '0', accountingStartDate: '2026-09-01' })
      .subscribe({ error: (error) => (status = error.status) });

    httpMock.expectOne(`${environment.apiBaseUrl}/wallets`).flush(null, { status: 400, statusText: 'Bad Request' });

    expect(status).toBe(400);
  });

  describe('accounts (ADR-0012 §1, К8)', () => {
    it('addAccount sends POST /wallets/{id}/accounts with the currency code', () => {
      service.addAccount('w-1', { currencyCode: 'USD', initialBalanceAmount: '5.00', accountingStartDate: '2026-09-01' }).subscribe();
      const req = httpMock.expectOne(`${environment.apiBaseUrl}/wallets/w-1/accounts`);
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual({ currencyCode: 'USD', initialBalanceAmount: '5.00', accountingStartDate: '2026-09-01' });
      req.flush({});
    });

    it('removeAccount sends DELETE /wallets/{id}/accounts/{accountId}', () => {
      service.removeAccount('w-1', 'acc-1').subscribe();
      const req = httpMock.expectOne(`${environment.apiBaseUrl}/wallets/w-1/accounts/acc-1`);
      expect(req.request.method).toBe('DELETE');
      req.flush(null, { status: 204, statusText: 'No Content' });
    });

    it('archiveAccount sends POST /wallets/{id}/accounts/{accountId}/archive', () => {
      service.archiveAccount('w-1', 'acc-1').subscribe();
      const req = httpMock.expectOne(`${environment.apiBaseUrl}/wallets/w-1/accounts/acc-1/archive`);
      expect(req.request.method).toBe('POST');
      req.flush({});
    });

    it('update sends the display currency (М14)', () => {
      service.update('w-1', { displayCurrencyId: 'c-usd' }).subscribe();
      const req = httpMock.expectOne(`${environment.apiBaseUrl}/wallets/w-1`);
      expect(req.request.method).toBe('PATCH');
      expect(req.request.body.displayCurrencyId).toBe('c-usd');
      req.flush(created);
    });
  });
});
