import { Injectable, InjectionToken, inject } from '@angular/core';

/** localStorage key of the date of the last created operation (UC-11/UC-12: «дата последней операции»). */
export const LAST_OPERATION_DATE_KEY = 'lw.operations.lastDate.v1';
/** How long the date of the last created operation is offered to the next one: an hour. */
export const LAST_OPERATION_DATE_TTL_MS = 60 * 60 * 1000;

/** The clock of {@link LastOperationDate} (milliseconds since the epoch); replaced in tests. */
export const LAST_OPERATION_DATE_CLOCK = new InjectionToken<() => number>('LAST_OPERATION_DATE_CLOCK', {
  providedIn: 'root',
  factory: () => () => Date.now(),
});

interface StoredLastDate {
  operationDate: string;
  savedAt: number;
}

const ISO_DATE = /^\d{4}-\d{2}-\d{2}$/;

function parseStored(raw: string | null): StoredLastDate | null {
  if (!raw) {
    return null;
  }
  try {
    const parsed = JSON.parse(raw) as Partial<StoredLastDate>;
    return typeof parsed.operationDate === 'string' && ISO_DATE.test(parsed.operationDate) && typeof parsed.savedAt === 'number'
      ? { operationDate: parsed.operationDate, savedAt: parsed.savedAt }
      : null;
  } catch {
    return null;
  }
}

/**
 * The date of the last created operation (UC-11, UC-12): a new operation opens with it when it was saved less than
 * {@link LAST_OPERATION_DATE_TTL_MS} ago, so a history of past-day expenses is entered one after another without picking
 * the day again; later the form opens with today. Each created operation restarts the hour. Kept in localStorage (a
 * missing or broken storage — in memory for the session).
 */
@Injectable({ providedIn: 'root' })
export class LastOperationDate {
  private readonly now = inject(LAST_OPERATION_DATE_CLOCK);
  private memory: StoredLastDate | null = null;

  /** An operation with this date (`yyyy-MM-dd`) was created just now. */
  remember(operationDate: string): void {
    if (!ISO_DATE.test(operationDate)) {
      return;
    }
    const value: StoredLastDate = { operationDate, savedAt: this.now() };
    this.memory = value;
    try {
      localStorage.setItem(LAST_OPERATION_DATE_KEY, JSON.stringify(value));
    } catch {
      // Storage unavailable — the date is kept for this session only.
    }
  }

  /** The date of the last created operation if it was created within the last hour; otherwise null. */
  recent(): string | null {
    let stored: StoredLastDate | null = null;
    try {
      stored = parseStored(localStorage.getItem(LAST_OPERATION_DATE_KEY));
    } catch {
      // Storage unavailable — the in-memory value below.
    }
    // A write that failed leaves the storage behind the memory (and another tab may be ahead of it): the newer one wins.
    if (this.memory && (!stored || this.memory.savedAt > stored.savedAt)) {
      stored = this.memory;
    }
    if (!stored) {
      return null;
    }
    const age = this.now() - stored.savedAt;
    return age >= 0 && age < LAST_OPERATION_DATE_TTL_MS ? stored.operationDate : null;
  }
}
