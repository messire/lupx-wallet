import { ICON_RECENTS_KEY, ICON_RECENTS_LIMIT, readIconRecents, rememberIconRecent } from './operation-type-icon-recents';

const known = (id: string) => id !== 'gone';

describe('icon picker recents (issue #108)', () => {
  beforeEach(() => localStorage.clear());
  afterEach(() => vi.restoreAllMocks());

  it('puts the chosen icon first without repeats and keeps the limit', () => {
    let list = rememberIconRecent('beer', []);
    list = rememberIconRecent('taxi', list);
    list = rememberIconRecent('beer', list);
    expect(list).toEqual(['beer', 'taxi']);
    expect(readIconRecents(known)).toEqual(['beer', 'taxi']);
    for (let i = 0; i < ICON_RECENTS_LIMIT + 5; i++) list = rememberIconRecent(`icon-${i}`, list);
    expect(list).toHaveLength(ICON_RECENTS_LIMIT);
    expect(list[0]).toBe(`icon-${ICON_RECENTS_LIMIT + 4}`);
  });

  it('drops unknown ids, duplicates and garbage from the storage', () => {
    localStorage.setItem(ICON_RECENTS_KEY, JSON.stringify(['beer', 'gone', 'beer', 42, 'taxi']));
    expect(readIconRecents(known)).toEqual(['beer', 'taxi']);
    localStorage.setItem(ICON_RECENTS_KEY, '{not json');
    expect(readIconRecents(known)).toEqual([]);
    localStorage.setItem(ICON_RECENTS_KEY, '{"a":1}');
    expect(readIconRecents(known)).toEqual([]);
  });

  it('tolerates a storage that throws', () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('denied');
    });
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('quota');
    });
    expect(readIconRecents(known)).toEqual([]);
    expect(rememberIconRecent('beer', ['taxi'])).toEqual(['beer', 'taxi']);
  });
});
