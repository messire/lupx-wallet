import { HttpInterceptorFn, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, Subject, tap } from 'rxjs';

/** A write confirmed by the server (2xx answer to a non-GET request) — a reason for read models to reload. */
export interface DataMutation {
  readonly method: string;
  /** Request URL as sent (absolute API URL, without query). */
  readonly url: string;
}

const READ_METHODS = new Set(['GET', 'HEAD', 'OPTIONS']);

/**
 * Bus of confirmed writes of this session. Read models that aggregate data of several modules (the financial plan of
 * «Планирование», ADR-0017 §11) reload on it instead of every page notifying every other one. Filled only by
 * {@link dataMutationsInterceptor}; unlike MotionEventsService it is not about animation and carries no amounts.
 */
@Injectable({ providedIn: 'root' })
export class DataMutationsService {
  private readonly subject = new Subject<DataMutation>();

  readonly changes$: Observable<DataMutation> = this.subject.asObservable();

  notify(mutation: DataMutation): void {
    this.subject.next(mutation);
  }
}

/** Publishes every successful non-GET request to {@link DataMutationsService} (auth login excluded). */
export const dataMutationsInterceptor: HttpInterceptorFn = (req, next) => {
  if (READ_METHODS.has(req.method) || req.url.includes('/auth/')) {
    return next(req);
  }
  const mutations = inject(DataMutationsService);
  return next(req).pipe(
    tap((event) => {
      if (event instanceof HttpResponse && event.ok) {
        mutations.notify({ method: req.method, url: req.url });
      }
    }),
  );
};
