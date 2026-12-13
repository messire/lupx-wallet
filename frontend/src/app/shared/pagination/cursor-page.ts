import { HttpParams } from '@angular/common/http';
import { EMPTY, Observable, expand, reduce } from 'rxjs';

/**
 * Cursor pagination (docs/api/openapi.yaml, CursorPageMeta schema) — the shared
 * contract for all list endpoints (Wallets, ReferenceData, Operations,
 * BalanceHistory, ...).
 */
export interface CursorPageMeta {
  nextCursor: string | null;
  hasMore: boolean;
}

export interface CursorPage<T> {
  data: T[];
  pagination: CursorPageMeta;
}

export interface CursorPageOptions {
  cursor?: string | null;
  limit?: number;
}

/** Adds `cursor`/`limit` to the already-built `HttpParams` of a list request. */
export function toCursorParams(options: CursorPageOptions, params: HttpParams = new HttpParams()): HttpParams {
  let result = params;
  if (options.cursor) {
    result = result.set('cursor', options.cursor);
  }
  if (options.limit) {
    result = result.set('limit', String(options.limit));
  }
  return result;
}

export interface LoadMoreResult<T> {
  items: T[];
  nextCursor: string | null;
  hasMore: boolean;
}

/**
 * "Load more" helper: appends a new page to the already-loaded items and
 * returns the updated cursor/has-more-pages state.
 */
export function appendPage<T>(existingItems: T[], page: CursorPage<T>): LoadMoreResult<T> {
  return {
    items: [...existingItems, ...page.data],
    nextCursor: page.pagination.nextCursor,
    hasMore: page.pagination.hasMore,
  };
}

/**
 * Every item of a cursor-paginated list: reads page after page (`fetch(null)` first, then the `nextCursor` of the previous
 * page) and emits once, after the last one. A failed page fails the whole read — a partial list is never passed off as
 * complete.
 */
export function readAllPages<T>(fetch: (cursor: string | null) => Observable<CursorPage<T>>): Observable<T[]> {
  return fetch(null).pipe(
    expand((page) => (page.pagination.hasMore && page.pagination.nextCursor ? fetch(page.pagination.nextCursor) : EMPTY)),
    reduce((all: T[], page) => [...all, ...page.data], []),
  );
}
