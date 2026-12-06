import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable, catchError, map, of } from 'rxjs';
import { environment } from '../../../environments/environment';
import { ProdCopyResult } from './prod-copy-api.models';

/**
 * /maintenance/prod-copy (ADR-0016, docs/api/openapi.yaml). The routes exist only on the staging stand; in
 * production the backend has no such routes (404), so availability is asked from the backend, not from a build flag.
 */
@Injectable({ providedIn: 'root' })
export class ProdCopyApiService {
  private readonly url = `${environment.apiBaseUrl}/maintenance/prod-copy`;

  constructor(private readonly http: HttpClient) {}

  /** true only when the backend answers 200; 404 or any error — the function is not offered. */
  isAvailable(): Observable<boolean> {
    return this.http.get<{ available: boolean }>(this.url).pipe(
      map((status) => status.available === true),
      catchError(() => of(false)),
    );
  }

  copyFromProduction(): Observable<ProdCopyResult> {
    return this.http.post<ProdCopyResult>(this.url, {});
  }
}
