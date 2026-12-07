import { Injectable, inject, signal } from '@angular/core';
import { OperationTypeDirection } from './operation-type-tree';
import { OperationTypesStore } from './operation-types.store';

/** localStorage key of the recently chosen operation types (issue #65 §5: «недавно использованные»). */
export const RECENT_OPERATION_TYPES_KEY = 'lw.operationTypes.recent.v1';
/** How many recent types are kept per direction. */
export const RECENT_OPERATION_TYPES_LIMIT = 5;

type RecentState = Record<OperationTypeDirection, string[]>;

function emptyState(): RecentState {
  return { Expense: [], Income: [] };
}

function readState(): RecentState {
  try {
    const raw = localStorage.getItem(RECENT_OPERATION_TYPES_KEY);
    if (!raw) {
      return emptyState();
    }
    const parsed = JSON.parse(raw) as Partial<Record<string, unknown>>;
    const list = (value: unknown) => (Array.isArray(value) ? value.filter((id): id is string => typeof id === 'string') : []);
    return { Expense: dedupe(list(parsed['Expense'])), Income: dedupe(list(parsed['Income'])) };
  } catch {
    return emptyState();
  }
}

function dedupe(ids: string[]): string[] {
  return [...new Set(ids)].slice(0, RECENT_OPERATION_TYPES_LIMIT);
}

/**
 * Recently used operation types per direction, most recent first, without duplicates; kept in localStorage
 * (a missing or broken storage — an in-memory list for the session). The selector shows the active ones among them.
 * A type is recorded when an operation or a plan with it is saved (`recordUsed`), not when it is merely chosen.
 */
@Injectable({ providedIn: 'root' })
export class RecentOperationTypes {
  private readonly store = inject(OperationTypesStore);
  private readonly state = signal<RecentState>(readState());

  ids(direction: OperationTypeDirection): readonly string[] {
    return this.state()[direction];
  }

  record(direction: OperationTypeDirection, id: string): void {
    const next = { ...this.state(), [direction]: dedupe([id, ...this.state()[direction]]) };
    this.state.set(next);
    try {
      localStorage.setItem(RECENT_OPERATION_TYPES_KEY, JSON.stringify(next));
    } catch {
      // Storage unavailable — keep the list for this session only.
    }
  }

  /**
   * A saved operation/plan used this type: its direction comes from the reference (only income and expense types are
   * kept; an unknown id or a manual adjustment type is ignored).
   */
  recordUsed(typeId: string | null | undefined): void {
    const kind = this.store.byId(typeId)?.behaviorKind;
    if (typeId && (kind === 'Expense' || kind === 'Income')) {
      this.record(kind, typeId);
    }
  }
}
