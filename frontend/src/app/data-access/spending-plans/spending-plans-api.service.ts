import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  SpendingPlan,
  SpendingPlanAvailableAmount,
  SpendingPlanCreateRequest,
  SpendingPlanPacing,
  SpendingPlanUpdateRequest,
  SpendingPlansReport,
} from './spending-plans-api.models';

/**
 * HTTP client of spending plans (issue #67, ADR-0019 §10): the CRUD of the Planning module (`/spending-plans`) and the
 * pacing read model of Reporting (`/reporting/spending-plans`).
 */
@Injectable({ providedIn: 'root' })
export class SpendingPlansApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;

  list(): Observable<SpendingPlan[]> {
    return this.http.get<SpendingPlan[]>(`${this.baseUrl}/spending-plans`);
  }

  get(id: string): Observable<SpendingPlan> {
    return this.http.get<SpendingPlan>(`${this.baseUrl}/spending-plans/${id}`);
  }

  create(request: SpendingPlanCreateRequest): Observable<SpendingPlan> {
    return this.http.post<SpendingPlan>(`${this.baseUrl}/spending-plans`, request);
  }

  update(id: string, request: SpendingPlanUpdateRequest): Observable<SpendingPlan> {
    return this.http.patch<SpendingPlan>(`${this.baseUrl}/spending-plans/${id}`, request);
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/spending-plans/${id}`);
  }

  /** Early finish of an active plan (`finishedOn = today`); another status — 409. */
  finish(id: string): Observable<SpendingPlan> {
    return this.http.post<SpendingPlan>(`${this.baseUrl}/spending-plans/${id}/finish`, {});
  }

  /** Summaries of every not deleted plan (list and the «Обзор» widget). */
  getReport(): Observable<SpendingPlansReport> {
    return this.http.get<SpendingPlansReport>(`${this.baseUrl}/reporting/spending-plans`);
  }

  /** Summary, days and exclusions of one plan. */
  getPacing(id: string): Observable<SpendingPlanPacing> {
    return this.http.get<SpendingPlanPacing>(`${this.baseUrl}/reporting/spending-plans/${id}`);
  }

  /** Free funds of the wallets (none — all not archived) in `currencyId`; `walletIds` is a repeated parameter. */
  getAvailableAmount(currencyId: string, walletIds: readonly string[]): Observable<SpendingPlanAvailableAmount> {
    let params = new HttpParams().set('currencyId', currencyId);
    for (const walletId of walletIds) {
      params = params.append('walletIds', walletId);
    }
    return this.http.get<SpendingPlanAvailableAmount>(`${this.baseUrl}/reporting/spending-plans/available-amount`, { params });
  }
}
