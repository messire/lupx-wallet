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
});
