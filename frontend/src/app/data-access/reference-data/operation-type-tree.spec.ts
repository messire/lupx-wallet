import { OperationType } from './reference-data-api.models';
import { typeNode } from '@shared/testing/operation-types.testing';
import {
  ancestorsOf,
  buildOperationTypeIndex,
  childrenOf,
  compareOperationTypeNames,
  descendantsOf,
  flattenOperationTypeTree,
  isSelfOrDescendant,
  operationTypePath,
  searchOperationTypes,
} from './operation-type-tree';

// Example names from issue #65 — test data only, never seeded by the app.
const types = [
  typeNode('food', 'Еда', { sortOrder: 0 }),
  typeNode('sweet', 'Сладкое', { parentId: 'food', sortOrder: 1 }),
  typeNode('veg', 'Овощи', { parentId: 'food', sortOrder: 0 }),
  typeNode('tea', 'К чаю', { parentId: 'sweet', sortOrder: 0 }),
  typeNode('ice', 'Мороженое', { parentId: 'sweet', sortOrder: 1 }),
  typeNode('old', 'Старое', { parentId: 'food', sortOrder: 2, isActive: false }),
  typeNode('car', 'Авто', { sortOrder: 1 }),
  typeNode('salary', 'Зарплата', { behaviorKind: 'Income' }),
];
const index = buildOperationTypeIndex(types);

describe('operation type tree helpers (ADR-0018)', () => {
  it('orders siblings by sortOrder and builds the full path', () => {
    expect(index.children.get('food')?.map((type) => type.id)).toEqual(['veg', 'sweet', 'old']);
    expect(operationTypePath(index, 'ice')).toBe('Еда / Сладкое / Мороженое');
    expect(operationTypePath(index, 'unknown')).toBe('unknown');
    expect(ancestorsOf(index, 'tea').map((type) => type.id)).toEqual(['food', 'sweet']);
  });

  it('lists descendants and detects the own branch', () => {
    expect(descendantsOf(index, 'food').map((type) => type.id)).toEqual(['veg', 'sweet', 'tea', 'ice', 'old']);
    expect(isSelfOrDescendant(index, 'food', 'ice')).toBe(true);
    expect(isSelfOrDescendant(index, 'food', 'food')).toBe(true);
    expect(isSelfOrDescendant(index, 'sweet', 'veg')).toBe(false);
  });

  it('flattens only expanded branches of one behavior, hiding filtered nodes', () => {
    const collapsed = flattenOperationTypeTree(index, 'Expense', new Set());
    expect(collapsed.map((row) => row.type.id)).toEqual(['food', 'car']);
    const rows = flattenOperationTypeTree(index, 'Expense', new Set(['food', 'sweet']), (type) => type.isActive);
    expect(rows.map((row) => [row.type.id, row.level])).toEqual([
      ['food', 0],
      ['veg', 1],
      ['sweet', 1],
      ['tea', 2],
      ['ice', 2],
      ['car', 0],
    ]);
    expect(rows[0]).toMatchObject({ hasChildren: true, expanded: true, posInSet: 1, setSize: 2 });
  });

  it('searches every level case-insensitively and returns full paths in tree order', () => {
    expect(searchOperationTypes(index, 'Expense', 'ч').map((hit) => hit.path)).toEqual(['Еда / Сладкое / К чаю']);
    expect(searchOperationTypes(index, 'Expense', 'О').map((hit) => hit.path)).toEqual([
      'Еда / Овощи',
      'Еда / Сладкое',
      'Еда / Сладкое / Мороженое',
      'Еда / Старое',
      'Авто',
    ]);
    expect(searchOperationTypes(index, 'Expense', 'ста', (type) => type.isActive)).toEqual([]);
    expect(searchOperationTypes(index, 'Income', 'зар').map((hit) => hit.type.id)).toEqual(['salary']);
    expect(searchOperationTypes(index, 'Expense', '  ')).toEqual([]);
  });

  it('treats a node with a missing parent as a root (never lost)', () => {
    const orphan = buildOperationTypeIndex([typeNode('x', 'Сирота', { parentId: 'gone' })]);
    expect(flattenOperationTypeTree(orphan, 'Expense', new Set()).map((row) => row.type.id)).toEqual(['x']);
  });

  describe('presentation order (issue #110)', () => {
    const names = (list: { name: string }[]) => list.map((type) => type.name);

    it('the name comparator: Russian, case-insensitive, «ё» = «е», numbers by value, Cyrillic before Latin', () => {
      const mixed = ['Кафе 10', 'bank', 'Ёлка', 'еда', 'Zoo', '2 кофе', 'Кафе 2', 'Авто', 'apple', 'Ель'].map((name, position) =>
        typeNode(`id${position}`, name),
      );
      expect(names([...mixed].sort(compareOperationTypeNames))).toEqual([
        '2 кофе',
        'Авто',
        'еда',
        'Ёлка',
        'Ель',
        'Кафе 2',
        'Кафе 10',
        'apple',
        'bank',
        'Zoo',
      ]);
    });

    it('equal names (different case, archived twins) are ordered by id — deterministic for any input order', () => {
      const twins = [typeNode('b', 'Еда'), typeNode('c', 'ЕДА', { isActive: false }), typeNode('a', 'еда')];
      const expected = ['a', 'b', 'c'];
      expect([...twins].sort(compareOperationTypeNames).map((type) => type.id)).toEqual(expected);
      expect([...twins].reverse().sort(compareOperationTypeNames).map((type) => type.id)).toEqual(expected);
    });

    // Mixed roots and a 5-level branch; manual order differs from the names on every level.
    const deep = buildOperationTypeIndex([
      typeNode('r1', 'Транспорт', { sortOrder: 0 }),
      typeNode('r2', 'Bills', { sortOrder: 1 }),
      typeNode('r3', 'Аптека', { sortOrder: 2 }),
      typeNode('l1b', 'Такси', { parentId: 'r1', sortOrder: 0 }),
      typeNode('l1a', 'Метро', { parentId: 'r1', sortOrder: 1 }),
      typeNode('l2b', 'Ночь', { parentId: 'l1b', sortOrder: 0 }),
      typeNode('l2a', 'День', { parentId: 'l1b', sortOrder: 1 }),
      typeNode('l3b', 'Uber', { parentId: 'l2b', sortOrder: 0 }),
      typeNode('l3a', 'Яндекс', { parentId: 'l2b', sortOrder: 1 }),
      typeNode('l4b', 'Комфорт 10', { parentId: 'l3a', sortOrder: 0 }),
      typeNode('l4a', 'Комфорт 2', { parentId: 'l3a', sortOrder: 1 }),
      typeNode('l4x', 'Архив', { parentId: 'l3a', sortOrder: 2, isActive: false }),
    ]);
    const all = new Set(deep.byId.keys());
    const tree = (order: 'manual' | 'alphabetical', include: (type: OperationType) => boolean = () => true) =>
      flattenOperationTypeTree(deep, 'Expense', all, include, order).map((row) => `${'.'.repeat(row.level)}${row.type.name}`);

    it('manual: the stored order on every level (the default of the canonical helpers)', () => {
      expect(tree('manual')).toEqual([
        'Транспорт',
        '.Такси',
        '..Ночь',
        '...Uber',
        '...Яндекс',
        '....Комфорт 10',
        '....Комфорт 2',
        '....Архив',
        '..День',
        '.Метро',
        'Bills',
        'Аптека',
      ]);
      expect(flattenOperationTypeTree(deep, 'Expense', all).map((row) => row.type.id)).toEqual(
        flattenOperationTypeTree(deep, 'Expense', all, () => true, 'manual').map((row) => row.type.id),
      );
    });

    it('alphabetical: only siblings are sorted — depth, parents and whole branches are kept (5 levels)', () => {
      expect(tree('alphabetical', (type) => type.isActive)).toEqual([
        'Аптека',
        'Транспорт',
        '.Метро',
        '.Такси',
        '..День',
        '..Ночь',
        '...Яндекс',
        '....Комфорт 2',
        '....Комфорт 10',
        '...Uber',
        'Bills',
      ]);
      const rows = flattenOperationTypeTree(deep, 'Expense', all, (type) => type.isActive, 'alphabetical');
      expect(rows.find((row) => row.type.id === 'l4a')).toMatchObject({ level: 4, posInSet: 1, setSize: 2 });
    });

    it('search hits follow the tree order of the mode', () => {
      const hits = (order: 'manual' | 'alphabetical') => searchOperationTypes(deep, 'Expense', 'т', () => true, order).map((hit) => hit.type.name);
      expect(hits('manual')).toEqual(['Транспорт', 'Такси', 'Комфорт 10', 'Комфорт 2', 'Метро', 'Аптека']);
      expect(hits('alphabetical')).toEqual(['Аптека', 'Транспорт', 'Метро', 'Такси', 'Комфорт 2', 'Комфорт 10']);
    });

    it('the canonical children (move indexes, drag & drop) stay in the manual order', () => {
      expect(childrenOf(deep, 'l3a').map((type) => type.id)).toEqual(['l4b', 'l4a', 'l4x']);
      expect(childrenOf(deep, 'l3a', { order: 'alphabetical' }).map((type) => type.id)).toEqual(['l4x', 'l4a', 'l4b']);
      expect(deep.children.get('l3a')?.map((type) => type.id)).toEqual(['l4b', 'l4a', 'l4x']);
    });
  });
});
