import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { OPERATION_TYPE_TREE_URL, typeNode } from '@shared/testing/operation-types.testing';
import { OperationTypesStore } from './operation-types.store';
import { RECENT_OPERATION_TYPES_KEY, RecentOperationTypes } from './recent-operation-types';

describe('OperationTypesStore', () => {
  let store: OperationTypesStore;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    store = TestBed.inject(OperationTypesStore);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  it('loads the whole tree with archived nodes once — no 100 limit, one request for concurrent callers', () => {
    const many = Array.from({ length: 150 }, (_, i) => typeNode(`t${i}`, `Тип ${i}`));
    let first: number | undefined;
    let second: number | undefined;
    store.load().subscribe((list) => (first = list.length));
    store.load().subscribe((list) => (second = list.length));
    const request = httpMock.expectOne(OPERATION_TYPE_TREE_URL);
    expect(request.request.params.has('limit')).toBe(false);
    request.flush({ data: many });
    expect([first, second]).toEqual([150, 150]);

    let cached: number | undefined;
    store.load().subscribe((list) => (cached = list.length));
    httpMock.expectNone(OPERATION_TYPE_TREE_URL);
    expect(cached).toBe(150);
  });

  it('refresh re-reads; upsert shows a created type at once; path/name fall back for unknown ids', () => {
    store.load().subscribe();
    httpMock.expectOne(OPERATION_TYPE_TREE_URL).flush({ data: [typeNode('food', 'Еда')] });
    store.upsert([typeNode('sweet', 'Сладкое', { parentId: 'food' })]);
    expect(store.path('sweet')).toBe('Еда / Сладкое');
    expect(store.path('nope', '—')).toBe('—');
    expect(store.name(null, 'нет')).toBe('нет');

    store.refresh().subscribe();
    httpMock.expectOne(OPERATION_TYPE_TREE_URL).flush({ data: [typeNode('food', 'Еда (новое)')] });
    expect(store.all().map((type) => type.name)).toEqual(['Еда (новое)']);
    expect(store.byId('sweet')).toBeNull();
  });
});

describe('RecentOperationTypes', () => {
  beforeEach(() => localStorage.clear());

  it('keeps the most recent first per direction, without duplicates, at most 5, persisted', () => {
    const recent = new RecentOperationTypes();
    for (const id of ['a', 'b', 'a', 'c', 'd', 'e', 'f']) {
      recent.record('Expense', id);
    }
    recent.record('Income', 'z');
    expect(recent.ids('Expense')).toEqual(['f', 'e', 'd', 'c', 'a']);
    expect(recent.ids('Income')).toEqual(['z']);
    expect(new RecentOperationTypes().ids('Expense')).toEqual(['f', 'e', 'd', 'c', 'a']);
  });

  it('survives a broken stored value', () => {
    localStorage.setItem(RECENT_OPERATION_TYPES_KEY, '{oops');
    expect(new RecentOperationTypes().ids('Expense')).toEqual([]);
    localStorage.setItem(RECENT_OPERATION_TYPES_KEY, JSON.stringify({ Expense: ['x', 'x', 7] }));
    expect(new RecentOperationTypes().ids('Expense')).toEqual(['x']);
  });
});
