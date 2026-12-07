import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, finalize, map, of, shareReplay, tap } from 'rxjs';
import { OperationType } from './reference-data-api.models';
import { ReferenceDataApiService } from './reference-data-api.service';
import {
  OperationTypeDirection,
  buildOperationTypeIndex,
  operationTypePath,
} from './operation-type-tree';

/**
 * The one client copy of the operation type reference (ADR-0018, issue #65): the full tree with archived nodes from
 * GET /operation-types/tree?includeInactive=true — no 100 limit. Every screen that names or chooses types reads it
 * here (forms, journals, planning, reporting, budgets, the reference editor), so a type created or moved anywhere is
 * seen everywhere after `refresh()`.
 *
 * `load()` returns the cached list once loaded (one request for concurrent callers); `refresh()` always re-reads.
 */
@Injectable({ providedIn: 'root' })
export class OperationTypesStore {
  private readonly api = inject(ReferenceDataApiService);

  private readonly state = signal<readonly OperationType[]>([]);
  private readonly isLoaded = signal(false);
  private inFlight: Observable<OperationType[]> | null = null;
  /** Generation of the latest request: a response of an older one (overtaken by `refresh()`) is not applied. */
  private generation = 0;

  /** Every type, archived included, in server order. */
  readonly all = this.state.asReadonly();
  readonly loaded = this.isLoaded.asReadonly();
  readonly loading = signal(false);
  readonly index = computed(() => buildOperationTypeIndex(this.state()));
  readonly active = computed(() => this.state().filter((type) => type.isActive));

  /** Loads the tree unless it is already loaded; emits the list. */
  load(): Observable<OperationType[]> {
    if (this.isLoaded()) {
      return of([...this.state()]);
    }
    return this.fetch();
  }

  /** `load()` shaped like a page (`{ data }`) — a drop-in for the former `listOperationTypes({ limit: 100 })`. */
  page(): Observable<{ data: OperationType[] }> {
    return this.load().pipe(map((data) => ({ data })));
  }

  /** Re-reads the tree (after a create, move, archive, merge…). */
  refresh(): Observable<OperationType[]> {
    this.inFlight = null;
    return this.fetch();
  }

  /** Fire-and-forget `load()` for components that only read the signals. */
  ensureLoaded(): void {
    this.load().subscribe({ error: () => undefined });
  }

  /** Puts a just created/changed type into the cache before the re-read arrives (the selector shows it at once). */
  upsert(types: readonly OperationType[]): void {
    if (types.length === 0) {
      return;
    }
    const changed = new Map(types.map((type) => [type.id, type]));
    const kept = this.state().map((type) => changed.get(type.id) ?? type);
    const added = types.filter((type) => !this.state().some((existing) => existing.id === type.id));
    this.state.set([...kept, ...added]);
  }

  byId(id: string | null | undefined): OperationType | null {
    return id ? (this.index().byId.get(id) ?? null) : null;
  }

  /** «Родитель / Ребёнок» by the current reference; `fallback` (or the id) for an unknown type. */
  path(id: string | null | undefined, fallback?: string): string {
    if (!id) {
      return fallback ?? '';
    }
    return this.index().byId.has(id) ? operationTypePath(this.index(), id) : (fallback ?? id);
  }

  name(id: string | null | undefined, fallback?: string): string {
    return this.byId(id)?.name ?? fallback ?? id ?? '';
  }

  /** Active types of a direction (selection lists). */
  activeOf(direction: OperationTypeDirection): OperationType[] {
    return this.active().filter((type) => type.behaviorKind === direction);
  }

  private fetch(): Observable<OperationType[]> {
    if (this.inFlight) {
      return this.inFlight;
    }
    this.loading.set(true);
    const generation = ++this.generation;
    const request = this.api.getOperationTypeTree({ includeInactive: true }).pipe(
      tap((types) => {
        // A late answer of a request that `refresh()` has overtaken must not put back an older tree (review #65 M3).
        if (generation === this.generation) {
          this.state.set(types);
          this.isLoaded.set(true);
        }
      }),
      map((types) => [...types]),
      finalize(() => {
        if (generation === this.generation) {
          this.loading.set(false);
        }
        if (this.inFlight === request) {
          this.inFlight = null;
        }
      }),
      shareReplay({ bufferSize: 1, refCount: false }),
    );
    this.inFlight = request;
    return request;
  }
}
