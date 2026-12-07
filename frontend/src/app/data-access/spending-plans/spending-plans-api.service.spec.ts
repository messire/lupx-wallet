import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { SpendingPlansApiService } from './spending-plans-api.service';

const base = environment.apiBaseUrl;

describe('SpendingPlansApiService', () => {
  let service: SpendingPlansApiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(SpendingPlansApiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  it('uses the Planning CRUD endpoints', () => {
    service.list().subscribe();
    expect(httpMock.expectOne(`${base}/spending-plans`).request.method).toBe('GET');

    const body = { name: 'Декабрь', currencyId: 'c-1', amount: '1000', walletIds: [], operationTypeIds: [] };
    service.create(body).subscribe();
    const create = httpMock.expectOne(`${base}/spending-plans`);
    expect(create.request.method).toBe('POST');
    expect(create.request.body).toEqual(body);

    service.update('sp-1', { amount: '900', confirmRecalculation: true }).subscribe();
    const update = httpMock.expectOne(`${base}/spending-plans/sp-1`);
    expect(update.request.method).toBe('PATCH');
    expect(update.request.body).toEqual({ amount: '900', confirmRecalculation: true });

    service.delete('sp-1').subscribe();
    expect(httpMock.expectOne(`${base}/spending-plans/sp-1`).request.method).toBe('DELETE');

    service.finish('sp-1').subscribe();
    expect(httpMock.expectOne(`${base}/spending-plans/sp-1/finish`).request.method).toBe('POST');
  });

  it('reads the Reporting read model', () => {
    service.getReport().subscribe();
    httpMock.expectOne(`${base}/reporting/spending-plans`).flush({ asOf: '2026-12-07', items: [] });

    service.getPacing('sp-1').subscribe();
    httpMock.expectOne(`${base}/reporting/spending-plans/sp-1`).flush({});
  });

  it('sends the wallets of the available amount as a repeated parameter', () => {
    service.getAvailableAmount('c-1', ['w-1', 'w-2']).subscribe();
    const req = httpMock.expectOne((r) => r.url === `${base}/reporting/spending-plans/available-amount`);
    expect(req.request.params.get('currencyId')).toBe('c-1');
    expect(req.request.params.getAll('walletIds')).toEqual(['w-1', 'w-2']);
    req.flush({ currencyId: 'c-1', amount: '10', coverage: 'Complete', excludedAccountIds: [], ratesAsOfDate: '2026-12-07' });
  });
});
