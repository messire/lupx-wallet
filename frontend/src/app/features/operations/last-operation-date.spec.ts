import { TestBed } from '@angular/core/testing';
import { LAST_OPERATION_DATE_CLOCK, LAST_OPERATION_DATE_KEY, LAST_OPERATION_DATE_TTL_MS, LastOperationDate } from './last-operation-date';

describe('LastOperationDate', () => {
  let now: number;
  let service: LastOperationDate;

  beforeEach(() => {
    localStorage.clear();
    now = Date.UTC(2026, 11, 14, 10, 0, 0);
    TestBed.configureTestingModule({ providers: [{ provide: LAST_OPERATION_DATE_CLOCK, useValue: () => now }] });
    service = TestBed.inject(LastOperationDate);
  });

  afterEach(() => {
    vi.restoreAllMocks();
    localStorage.clear();
  });

  it('has no date before an operation is created', () => {
    expect(service.recent()).toBeNull();
  });

  it('offers the date of the last created operation within the hour', () => {
    service.remember('2026-12-01');
    expect(service.recent()).toBe('2026-12-01');
    now += LAST_OPERATION_DATE_TTL_MS - 1;
    expect(service.recent()).toBe('2026-12-01');
  });

  it('forgets the date after the hour', () => {
    service.remember('2026-12-01');
    now += LAST_OPERATION_DATE_TTL_MS;
    expect(service.recent()).toBeNull();
  });

  it('restarts the hour with each created operation and takes its date', () => {
    service.remember('2026-12-01');
    now += 50 * 60_000;
    service.remember('2026-12-02');
    now += 50 * 60_000;
    expect(service.recent()).toBe('2026-12-02');
  });

  it('keeps the date in localStorage, so a reloaded page still offers it', () => {
    service.remember('2026-12-01');
    expect(JSON.parse(localStorage.getItem(LAST_OPERATION_DATE_KEY)!)).toEqual({ operationDate: '2026-12-01', savedAt: now });

    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [{ provide: LAST_OPERATION_DATE_CLOCK, useValue: () => now }] });
    expect(TestBed.inject(LastOperationDate).recent()).toBe('2026-12-01');
  });

  it('ignores a broken or foreign stored value', () => {
    for (const raw of ['{oops', '[]', JSON.stringify({ operationDate: 'вчера', savedAt: now }), JSON.stringify({ operationDate: '2026-12-01' })]) {
      localStorage.setItem(LAST_OPERATION_DATE_KEY, raw);
      expect(service.recent(), raw).toBeNull();
    }
  });

  it('does not offer a date saved "in the future" (the clock was moved back)', () => {
    localStorage.setItem(LAST_OPERATION_DATE_KEY, JSON.stringify({ operationDate: '2026-12-01', savedAt: now + 60_000 }));
    expect(service.recent()).toBeNull();
  });

  it('ignores a date that is not yyyy-MM-dd', () => {
    service.remember('');
    expect(service.recent()).toBeNull();
  });

  it('keeps the date for the session when the storage is unavailable', () => {
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('QuotaExceededError');
    });
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('SecurityError');
    });

    expect(() => service.remember('2026-12-01')).not.toThrow();
    expect(service.recent()).toBe('2026-12-01');
    now += LAST_OPERATION_DATE_TTL_MS;
    expect(service.recent()).toBeNull();
  });

  it('prefers the newer in-memory date when writing to the storage failed', () => {
    localStorage.setItem(LAST_OPERATION_DATE_KEY, JSON.stringify({ operationDate: '2026-11-30', savedAt: now - 60_000 }));
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('QuotaExceededError');
    });

    service.remember('2026-12-01');

    expect(service.recent()).toBe('2026-12-01');
  });

  describe('the choice of the last created expense (issue #136)', () => {
    const choice = { walletId: 'w-usd', operationTypeId: 'cafe', currencyId: 'c-rsd' };

    it('is offered within the hour of the expense and forgotten at the hour', () => {
      expect(service.recentExpense()).toBeNull();
      service.remember('2026-12-01', choice);
      expect(service.recentExpense()).toEqual(choice);
      now += LAST_OPERATION_DATE_TTL_MS - 1;
      expect(service.recentExpense()).toEqual(choice);
      now += 1;
      expect(service.recentExpense()).toBeNull();
    });

    it('is kept in localStorage next to the date, so a reloaded page still offers it', () => {
      service.remember('2026-12-01', choice);
      expect(JSON.parse(localStorage.getItem(LAST_OPERATION_DATE_KEY)!)).toEqual({
        operationDate: '2026-12-01',
        savedAt: now,
        expense: { ...choice, savedAt: now },
      });
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({ providers: [{ provide: LAST_OPERATION_DATE_CLOCK, useValue: () => now }] });
      expect(TestBed.inject(LastOperationDate).recentExpense()).toEqual(choice);
    });

    it('an income or an adjustment keeps the expense choice without prolonging it, and takes the date', () => {
      service.remember('2026-12-01', choice);
      now += 50 * 60_000;
      service.remember('2026-12-05');
      expect(service.recent()).toBe('2026-12-05');
      expect(service.recentExpense()).toEqual(choice);
      now += 10 * 60_000;
      expect(service.recentExpense()).toBeNull();
      expect(service.recent()).toBe('2026-12-05');
    });

    it('the next expense replaces the choice and restarts its hour', () => {
      service.remember('2026-12-01', choice);
      now += 50 * 60_000;
      const next = { walletId: 'w-eur', operationTypeId: 'taxi', currencyId: 'c-eur' };
      service.remember('2026-12-01', next);
      now += 50 * 60_000;
      expect(service.recentExpense()).toEqual(next);
    });

    it('a record of an older version (the date only) is read: the date without a choice', () => {
      localStorage.setItem(LAST_OPERATION_DATE_KEY, JSON.stringify({ operationDate: '2026-12-01', savedAt: now }));
      expect(service.recent()).toBe('2026-12-01');
      expect(service.recentExpense()).toBeNull();
    });

    it('a broken choice is ignored, the date of the record stays', () => {
      for (const expense of [null, 'x', { walletId: 'w', operationTypeId: 't' }, { ...choice, savedAt: 'now' }, { ...choice, walletId: '', savedAt: now }]) {
        localStorage.setItem(LAST_OPERATION_DATE_KEY, JSON.stringify({ operationDate: '2026-12-01', savedAt: now, expense }));
        expect(service.recentExpense(), JSON.stringify(expense)).toBeNull();
        expect(service.recent()).toBe('2026-12-01');
      }
    });

    it('a choice with an empty field is not remembered (the date is)', () => {
      service.remember('2026-12-01', { ...choice, currencyId: '' });
      expect(service.recent()).toBe('2026-12-01');
      expect(service.recentExpense()).toBeNull();
    });

    it('is kept for the session when the storage is unavailable', () => {
      vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
        throw new Error('QuotaExceededError');
      });
      vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
        throw new Error('SecurityError');
      });
      service.remember('2026-12-01', choice);
      expect(service.recentExpense()).toEqual(choice);
      now += LAST_OPERATION_DATE_TTL_MS;
      expect(service.recentExpense()).toBeNull();
    });
  });
});
