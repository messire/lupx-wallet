import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { ExchangeRatePair, LatestExchangeRates } from './exchange-rates-api.models';

/**
 * HTTP access to docs/api/openapi.yaml: /exchange-rates/latest, /exchange-rates/refresh
 * (UC-08, UC-09, UC-10). Both operations return the same LatestExchangeRates schema —
 * including `refresh` on a 502 (Frankfurter source unavailable, ADR-0004 §6: the last
 * known rates are returned instead of a bodyless error). /exchange-rates/rate gives the rate
 * of one pair (ADR-0012 §3, §5).
 */
@Injectable({ providedIn: 'root' })
export class ExchangeRatesApiService {
  constructor(private readonly http: HttpClient) {}

  getLatest(): Observable<LatestExchangeRates> {
    return this.http.get<LatestExchangeRates>(`${environment.apiBaseUrl}/exchange-rates/latest`);
  }

  refresh(): Observable<LatestExchangeRates> {
    return this.http.post<LatestExchangeRates>(`${environment.apiBaseUrl}/exchange-rates/refresh`, {});
  }

  /**
   * GET /exchange-rates/rate?from=&to= — units of `to` for 1 unit of `from` (a transfer's target amount, М2;
   * a spill part's rate, М7). One currency — rate 1. 404 — no rate for the pair yet.
   */
  getRate(fromCurrencyId: string, toCurrencyId: string): Observable<ExchangeRatePair> {
    const params = new HttpParams().set('from', fromCurrencyId).set('to', toCurrencyId);
    return this.http.get<ExchangeRatePair>(`${environment.apiBaseUrl}/exchange-rates/rate`, { params });
  }
}
