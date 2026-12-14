import { TestBed } from '@angular/core/testing';
import { OPERATION_TYPE_SORT_MODE_KEY, OperationTypeSortPreference } from './operation-type-sort-preference';

describe('OperationTypeSortPreference (issue #110)', () => {
  beforeEach(() => localStorage.clear());
  afterEach(() => vi.restoreAllMocks());

  const create = () => {
    TestBed.resetTestingModule();
    return TestBed.inject(OperationTypeSortPreference);
  };

  it('is alphabetical on the first visit and for an unknown stored value', () => {
    expect(create().mode()).toBe('alphabetical');
    localStorage.setItem(OPERATION_TYPE_SORT_MODE_KEY, 'by-color');
    expect(create().mode()).toBe('alphabetical');
  });

  it('keeps the choice across reloads (a new instance reads it)', () => {
    create().set('manual');
    expect(localStorage.getItem(OPERATION_TYPE_SORT_MODE_KEY)).toBe('manual');
    expect(create().mode()).toBe('manual');
    create().set('alphabetical');
    expect(create().mode()).toBe('alphabetical');
  });

  it('a broken storage does not break the UI: alphabetical on read, the choice lives for the session', () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('denied');
    });
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('quota');
    });
    const preference = create();
    expect(preference.mode()).toBe('alphabetical');
    expect(() => preference.set('manual')).not.toThrow();
    expect(preference.mode()).toBe('manual');
  });

  it('follows a change made in another tab', () => {
    const preference = create();
    window.dispatchEvent(new StorageEvent('storage', { key: OPERATION_TYPE_SORT_MODE_KEY, newValue: 'manual' }));
    expect(preference.mode()).toBe('manual');
  });
});
