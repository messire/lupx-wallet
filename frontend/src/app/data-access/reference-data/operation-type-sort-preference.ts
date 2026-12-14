import { Injectable, signal } from '@angular/core';
import { DEFAULT_OPERATION_TYPE_SORT_MODE, OperationTypeSortMode } from './operation-type-tree';

/** localStorage key of the sort mode of the operation type trees and their selectors (issue #110). */
export const OPERATION_TYPE_SORT_MODE_KEY = 'lw.operationTypes.sortMode.v1';

function isSortMode(value: unknown): value is OperationTypeSortMode {
  return value === 'alphabetical' || value === 'manual';
}

function readMode(): OperationTypeSortMode {
  try {
    const raw = localStorage.getItem(OPERATION_TYPE_SORT_MODE_KEY);
    return isSortMode(raw) ? raw : DEFAULT_OPERATION_TYPE_SORT_MODE;
  } catch {
    return DEFAULT_OPERATION_TYPE_SORT_MODE;
  }
}

/**
 * The one local preference «По алфавиту / Ручная» (issue #110, ADR-0018 §3) for the reference editor, the type selector,
 * its search and the parent fields. Alphabetical by default (also on the first visit after the update). A missing or
 * broken storage keeps the mode for the session only. A presentation setting: it is never sent to the server and never
 * changes the stored manual order.
 */
@Injectable({ providedIn: 'root' })
export class OperationTypeSortPreference {
  private readonly state = signal<OperationTypeSortMode>(readMode());

  readonly mode = this.state.asReadonly();

  constructor() {
    // Another tab changed the mode — follow it (the trees of this tab show the same order).
    if (typeof window !== 'undefined') {
      window.addEventListener('storage', (event) => {
        if (event.key === OPERATION_TYPE_SORT_MODE_KEY) {
          this.state.set(isSortMode(event.newValue) ? event.newValue : DEFAULT_OPERATION_TYPE_SORT_MODE);
        }
      });
    }
  }

  set(mode: OperationTypeSortMode): void {
    if (mode === this.state()) {
      return;
    }
    this.state.set(mode);
    try {
      localStorage.setItem(OPERATION_TYPE_SORT_MODE_KEY, mode);
    } catch {
      // Storage unavailable — the mode lives for this session.
    }
  }
}
