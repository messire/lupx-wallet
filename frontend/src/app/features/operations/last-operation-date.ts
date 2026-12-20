import { Injectable, InjectionToken, inject } from '@angular/core';

/**
 * localStorage key of the last created operation (UC-11/UC-12: «дата последней операции», issue #136: and the choice of
 * the last created expense). The value of an older version holds the date only and is still read.
 */
export const LAST_OPERATION_DATE_KEY = 'lw.operations.lastDate.v1';
/** How long the date of the last created operation (and the choice of the last created expense) is offered: an hour. */
export const LAST_OPERATION_DATE_TTL_MS = 60 * 60 * 1000;

/** The clock of {@link LastOperationDate} (milliseconds since the epoch); replaced in tests. */
export const LAST_OPERATION_DATE_CLOCK = new InjectionToken<() => number>('LAST_OPERATION_DATE_CLOCK', {
  providedIn: 'root',
  factory: () => () => Date.now(),
});

/** What the full form offers for the next expense after an expense was created (issue #136); the date is kept apart. */
export interface LastExpenseChoice {
  walletId: string;
  /** The chosen «Тип», a subcategory included. */
  operationTypeId: string;
  /** The operation currency — may differ from the wallet's currency. */
  currencyId: string;
}

interface StoredExpenseChoice extends LastExpenseChoice {
  savedAt: number;
}

interface StoredLastOperation {
  operationDate: string;
  savedAt: number;
  /** Absent in a value written before issue #136 and until the first expense is created. */
  expense?: StoredExpenseChoice;
}

const ISO_DATE = /^\d{4}-\d{2}-\d{2}$/;

const isId = (value: unknown): value is string => typeof value === 'string' && value.length > 0;

function parseExpense(raw: unknown): StoredExpenseChoice | undefined {
  if (!raw || typeof raw !== 'object') {
    return undefined;
  }
  const value = raw as Partial<StoredExpenseChoice>;
  return isId(value.walletId) && isId(value.operationTypeId) && isId(value.currencyId) && typeof value.savedAt === 'number'
    ? { walletId: value.walletId, operationTypeId: value.operationTypeId, currencyId: value.currencyId, savedAt: value.savedAt }
    : undefined;
}

function parseStored(raw: string | null): StoredLastOperation | null {
  if (!raw) {
    return null;
  }
  try {
    const parsed = JSON.parse(raw) as Partial<StoredLastOperation>;
    if (typeof parsed.operationDate !== 'string' || !ISO_DATE.test(parsed.operationDate) || typeof parsed.savedAt !== 'number') {
      return null;
    }
    const expense = parseExpense(parsed.expense);
    return { operationDate: parsed.operationDate, savedAt: parsed.savedAt, ...(expense ? { expense } : {}) };
  } catch {
    return null;
  }
}

function isValidChoice(choice: LastExpenseChoice): boolean {
  return isId(choice.walletId) && isId(choice.operationTypeId) && isId(choice.currencyId);
}

/**
 * The last created operation (UC-11, UC-12): a new operation opens with its date when it was saved less than
 * {@link LAST_OPERATION_DATE_TTL_MS} ago, so a history of past-day expenses is entered one after another without picking
 * the day again; later the form opens with today. Each created operation restarts the hour of the date.
 *
 * Issue #136: a created expense also leaves its wallet, «Тип» and operation currency for the next expense, for an hour
 * of its own — an income or an adjustment neither replaces nor prolongs it. The amount, description, rate and split are
 * never kept. Kept in localStorage (a missing or broken storage — in memory for the session).
 */
@Injectable({ providedIn: 'root' })
export class LastOperationDate {
  private readonly now = inject(LAST_OPERATION_DATE_CLOCK);
  private memory: StoredLastOperation | null = null;

  /**
   * An operation with this date (`yyyy-MM-dd`) was created just now. `expense` — the choice of a created expense
   * (issue #136); absent for an income or an adjustment, which keeps the earlier expense choice with its own time.
   */
  remember(operationDate: string, expense?: LastExpenseChoice): void {
    if (!ISO_DATE.test(operationDate)) {
      return;
    }
    const savedAt = this.now();
    const previous = this.read()?.expense;
    const nextExpense: StoredExpenseChoice | undefined =
      expense && isValidChoice(expense)
        ? { walletId: expense.walletId, operationTypeId: expense.operationTypeId, currencyId: expense.currencyId, savedAt }
        : previous;
    const value: StoredLastOperation = { operationDate, savedAt, ...(nextExpense ? { expense: nextExpense } : {}) };
    this.memory = value;
    try {
      localStorage.setItem(LAST_OPERATION_DATE_KEY, JSON.stringify(value));
    } catch {
      // Storage unavailable — the value is kept for this session only.
    }
  }

  /** The date of the last created operation if it was created within the last hour; otherwise null. */
  recent(): string | null {
    const stored = this.read();
    return stored && this.isFresh(stored.savedAt) ? stored.operationDate : null;
  }

  /** The wallet, type and currency of the last created expense if it was created within the last hour; otherwise null. */
  recentExpense(): LastExpenseChoice | null {
    const expense = this.read()?.expense;
    return expense && this.isFresh(expense.savedAt)
      ? { walletId: expense.walletId, operationTypeId: expense.operationTypeId, currencyId: expense.currencyId }
      : null;
  }

  private isFresh(savedAt: number): boolean {
    const age = this.now() - savedAt;
    return age >= 0 && age < LAST_OPERATION_DATE_TTL_MS;
  }

  private read(): StoredLastOperation | null {
    let stored: StoredLastOperation | null = null;
    try {
      stored = parseStored(localStorage.getItem(LAST_OPERATION_DATE_KEY));
    } catch {
      // Storage unavailable — the in-memory value below.
    }
    // A write that failed leaves the storage behind the memory (and another tab may be ahead of it): the newer one wins.
    if (this.memory && (!stored || this.memory.savedAt > stored.savedAt)) {
      stored = this.memory;
    }
    return stored;
  }
}
