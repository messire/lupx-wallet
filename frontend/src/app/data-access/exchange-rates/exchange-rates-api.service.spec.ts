import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { ExchangeRatePair } from './exchange-rates-api.models';
import { ExchangeRatesApiService } from './exchange-rates-api.service';

describe('ExchangeRatesApiService', () => {
  let service: ExchangeRatesApiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [HttpClientTestingModule] });
    service = TestBed.inject(ExchangeRatesApiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  it('getRate reads GET /exchange-rates/rate?from=&to= (ADR-0012 §3, §5)', () => {
    const pair: ExchangeRatePair = {
      fromCurrencyId: 'c-eur',
      toCurrencyId: 'c-usd',
      rate: '1.104',
      ratesAsOfDate: '2026-11-30',
      source: 'Frankfurter',
      isCross: false,
    };
    let result: ExchangeRatePair | undefined;
    service.getRate('c-eur', 'c-usd').subscribe((value) => (result = value));

    const req = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/exchange-rates/rate`);
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('from')).toBe('c-eur');
    expect(req.request.params.get('to')).toBe('c-usd');
    req.flush(pair);

    expect(result).toEqual(pair);
  });

  it('setManual writes PUT /exchange-rates/manual with the pair, the rate and the date (#142, ADR-0031)', () => {
    const request = { fromCurrencyId: 'c-eur', toCurrencyId: 'c-usd', rate: '1.08', date: '2026-12-19' };
    const answer = { ...request, stored: { fromCurrencyId: 'c-eur', toCurrencyId: 'c-usd', rate: '1.08', isManual: true } };
    let result: unknown;
    service.setManual(request).subscribe((value) => (result = value));

    const req = httpMock.expectOne(`${environment.apiBaseUrl}/exchange-rates/manual`);
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual(request);
    req.flush(answer);

    expect(result).toEqual(answer);
  });
});
