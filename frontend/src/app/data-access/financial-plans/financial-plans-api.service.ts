import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  SavedPlan,
  SavedPlanCreateRequest,
  SavedPlanEntryWrite,
  SavedPlanExpansion,
  SavedPlanMatrix,
  SavedPlanRevision,
  SavedPlanUpdateRequest,
} from './financial-plans-api.models';

/**
 * HTTP client of saved financial plans (issue #80, ADR-0020 §5): the aggregate of the Planning module (`/financial-plans`)
 * and its rolling forecast in Reporting (`/reporting/financial-plans/{id}/rolling-forecast`). Every command carries the
 * plan `version` (optimistic concurrency, 409 on a stale one).
 */
@Injectable({ providedIn: 'root' })
export class FinancialPlansApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;

  list(): Observable<SavedPlan[]> {
    return this.http.get<SavedPlan[]>(`${this.baseUrl}/financial-plans`);
  }

  get(id: string): Observable<SavedPlan> {
    return this.http.get<SavedPlan>(`${this.baseUrl}/financial-plans/${id}`);
  }

  create(request: SavedPlanCreateRequest): Observable<SavedPlan> {
    return this.http.post<SavedPlan>(`${this.baseUrl}/financial-plans`, request);
  }

  update(id: string, request: SavedPlanUpdateRequest): Observable<SavedPlan> {
    return this.http.patch<SavedPlan>(`${this.baseUrl}/financial-plans/${id}`, request);
  }

  delete(id: string, version: number): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/financial-plans/${id}`, { params: new HttpParams().set('version', version) });
  }

  setTemplate(id: string, version: number, entries: SavedPlanEntryWrite[]): Observable<SavedPlan> {
    return this.http.put<SavedPlan>(`${this.baseUrl}/financial-plans/${id}/template`, { version, entries });
  }

  /** `month` — yyyy-MM. */
  setMonth(id: string, month: string, version: number, entries: SavedPlanEntryWrite[]): Observable<SavedPlan> {
    return this.http.put<SavedPlan>(`${this.baseUrl}/financial-plans/${id}/months/${month}`, { version, entries });
  }

  /** `replaceActive` — confirm archiving the current active plan; without it another active plan answers 409. */
  activate(id: string, version: number, replaceActive = false): Observable<SavedPlan> {
    return this.http.post<SavedPlan>(`${this.baseUrl}/financial-plans/${id}/activate`, { version, replaceActive });
  }

  archive(id: string, version: number): Observable<SavedPlan> {
    return this.http.post<SavedPlan>(`${this.baseUrl}/financial-plans/${id}/archive`, { version });
  }

  approve(id: string, version: number): Observable<SavedPlanRevision> {
    return this.http.post<SavedPlanRevision>(`${this.baseUrl}/financial-plans/${id}/approve`, { version });
  }

  getRevision(id: string, number: number): Observable<SavedPlanRevision> {
    return this.http.get<SavedPlanRevision>(`${this.baseUrl}/financial-plans/${id}/revisions/${number}`);
  }

  /** R5: the plan/fact matrix; `revision` — the baseline revision (default the latest). */
  getMatrix(id: string, revision?: number | null): Observable<SavedPlanMatrix> {
    const params = revision ? new HttpParams().set('revision', revision) : undefined;
    return this.http.get<SavedPlanMatrix>(`${this.baseUrl}/reporting/financial-plans/${id}/matrix`, { params });
  }

  getRollingForecast(id: string): Observable<SavedPlanExpansion> {
    return this.http.get<SavedPlanExpansion>(`${this.baseUrl}/reporting/financial-plans/${id}/rolling-forecast`);
  }
}
