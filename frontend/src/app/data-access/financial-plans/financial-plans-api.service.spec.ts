import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { FinancialPlansApiService } from './financial-plans-api.service';

const base = environment.apiBaseUrl;

describe('FinancialPlansApiService', () => {
  let service: FinancialPlansApiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(FinancialPlansApiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  it('uses the Planning CRUD endpoints with the version of the plan', () => {
    service.list().subscribe();
    expect(httpMock.expectOne(`${base}/financial-plans`).request.method).toBe('GET');

    const body = { name: 'Год', from: '2027-01-01', to: '2027-12-31', currencyId: 'c-1' };
    service.create(body).subscribe();
    const create = httpMock.expectOne(`${base}/financial-plans`);
    expect(create.request.method).toBe('POST');
    expect(create.request.body).toEqual(body);

    service.update('fp-1', { version: 2, name: 'План' }).subscribe();
    const update = httpMock.expectOne(`${base}/financial-plans/fp-1`);
    expect(update.request.method).toBe('PATCH');
    expect(update.request.body).toEqual({ version: 2, name: 'План' });

    service.delete('fp-1', 3).subscribe();
    const remove = httpMock.expectOne((r) => r.url === `${base}/financial-plans/fp-1`);
    expect(remove.request.method).toBe('DELETE');
    expect(remove.request.params.get('version')).toBe('3');
  });

  it('sends the template, a month and the lifecycle commands', () => {
    const entries = [{ kind: 'Everyday' as const, name: 'Еда', amount: '600', operationTypeIds: ['t-1'] }];
    service.setTemplate('fp-1', 1, entries).subscribe();
    const template = httpMock.expectOne(`${base}/financial-plans/fp-1/template`);
    expect(template.request.method).toBe('PUT');
    expect(template.request.body).toEqual({ version: 1, entries });

    service.setMonth('fp-1', '2027-01', 2, []).subscribe();
    expect(httpMock.expectOne(`${base}/financial-plans/fp-1/months/2027-01`).request.body).toEqual({ version: 2, entries: [] });

    service.activate('fp-1', 3, true).subscribe();
    expect(httpMock.expectOne(`${base}/financial-plans/fp-1/activate`).request.body).toEqual({ version: 3, replaceActive: true });
    service.archive('fp-1', 4).subscribe();
    expect(httpMock.expectOne(`${base}/financial-plans/fp-1/archive`).request.body).toEqual({ version: 4 });
    service.approve('fp-1', 5).subscribe();
    expect(httpMock.expectOne(`${base}/financial-plans/fp-1/approve`).request.method).toBe('POST');
  });

  it('reads revisions and the rolling forecast', () => {
    service.getRevision('fp-1', 2).subscribe();
    expect(httpMock.expectOne(`${base}/financial-plans/fp-1/revisions/2`).request.method).toBe('GET');
    service.getRollingForecast('fp-1').subscribe();
    expect(httpMock.expectOne(`${base}/reporting/financial-plans/fp-1/rolling-forecast`).request.method).toBe('GET');
  });

  it('reads the matrix with an optional baseline revision', () => {
    service.getMatrix('fp-1').subscribe();
    const latest = httpMock.expectOne((r) => r.url === `${base}/reporting/financial-plans/fp-1/matrix`);
    expect(latest.request.params.has('revision')).toBe(false);
    service.getMatrix('fp-1', 2).subscribe();
    const second = httpMock.expectOne((r) => r.url === `${base}/reporting/financial-plans/fp-1/matrix`);
    expect(second.request.params.get('revision')).toBe('2');
  });
});
