import { typeNode } from '@shared/testing/operation-types.testing';
import {
  ancestorsOf,
  buildOperationTypeIndex,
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
});
