import { buildOperationTypeIndex } from '../../../../data-access/reference-data/operation-type-tree';
import { isContextMenuSeparator } from '@shared/ui/context-menu/context-menu.models';
import { typeNode } from '@shared/testing/operation-types.testing';
import {
  dropPositionFor,
  isNoopMove,
  moveRequestForDrop,
  operationTypeMenuEntries,
  parentCandidates,
  siblingsForMove,
} from './operation-types-editor.logic';

const index = buildOperationTypeIndex([
  typeNode('food', 'Еда', { sortOrder: 0 }),
  typeNode('veg', 'Овощи', { parentId: 'food', sortOrder: 0 }),
  typeNode('sweet', 'Сладкое', { parentId: 'food', sortOrder: 1 }),
  typeNode('old', 'Старое', { parentId: 'food', sortOrder: 2, isActive: false }),
  typeNode('fruit', 'Фрукты', { parentId: 'food', sortOrder: 3 }),
  typeNode('tea', 'К чаю', { parentId: 'sweet' }),
  typeNode('car', 'Авто', { sortOrder: 1 }),
  typeNode('gone', 'Архив', { sortOrder: 2, isActive: false }),
  typeNode('salary', 'Зарплата', { behaviorKind: 'Income' }),
  typeNode('adj', 'Корректировка', { behaviorKind: 'DeltaAdjustment' }),
  typeNode('adj2', 'Корректировка 2', { behaviorKind: 'DeltaAdjustment', sortOrder: 1 }),
]);
const node = (id: string) => index.byId.get(id)!;

describe('editor drop position', () => {
  it('splits a row into before / inside / after quarters; halves without nesting', () => {
    expect(dropPositionFor(2, 40, true)).toBe('before');
    expect(dropPositionFor(20, 40, true)).toBe('inside');
    expect(dropPositionFor(38, 40, true)).toBe('after');
    expect(dropPositionFor(10, 40, false)).toBe('before');
    expect(dropPositionFor(30, 40, false)).toBe('after');
    expect(dropPositionFor(0, 0, true)).toBe('inside');
  });

  it('an expanded parent with visible children: the lower quarter is «first child», never «after the subtree» (R5)', () => {
    expect(dropPositionFor(2, 40, true, true)).toBe('before');
    expect(dropPositionFor(20, 40, true, true)).toBe('inside');
    expect(dropPositionFor(38, 40, true, true)).toBe('inside-first');
    expect(dropPositionFor(30, 40, false, true)).toBe('before');
    expect(dropPositionFor(38, 40, true, false)).toBe('after');
  });

  it('«first child» lands at index 0 of the target, the line under the row is where the node really goes', () => {
    expect(moveRequestForDrop(index, node('car'), node('food'), 'inside-first')).toEqual({ parentId: 'food', index: 0 });
    expect(moveRequestForDrop(index, node('tea'), node('food'), 'inside-first')).toEqual({ parentId: 'food', index: 0 });
    expect(moveRequestForDrop(index, node('car'), node('gone'), 'inside-first')).toBeNull();
  });
});

describe('moveRequestForDrop (server index rule: siblings without the node, active only for an active node)', () => {
  it('reorders before/after a sibling', () => {
    expect(moveRequestForDrop(index, node('fruit'), node('veg'), 'before')).toEqual({ parentId: 'food', index: 0 });
    expect(moveRequestForDrop(index, node('veg'), node('fruit'), 'after')).toEqual({ parentId: 'food', index: 2 });
    expect(moveRequestForDrop(index, node('veg'), node('sweet'), 'after')).toEqual({ parentId: 'food', index: 1 });
  });

  it('nests inside another node at its end and moves to the root zone', () => {
    expect(moveRequestForDrop(index, node('car'), node('sweet'), 'inside')).toEqual({ parentId: 'sweet', index: 1 });
    expect(moveRequestForDrop(index, node('sweet'), null, 'after')).toEqual({ parentId: null, index: 2 });
    expect(moveRequestForDrop(index, node('tea'), node('food'), 'before')).toEqual({ parentId: null, index: 0 });
  });

  it('rejects its own branch, another direction, an archived parent and adjustment subcategories', () => {
    expect(moveRequestForDrop(index, node('food'), node('tea'), 'inside')).toBeNull();
    expect(moveRequestForDrop(index, node('food'), node('food'), 'before')).toBeNull();
    expect(moveRequestForDrop(index, node('car'), node('salary'), 'after')).toBeNull();
    expect(moveRequestForDrop(index, node('car'), node('gone'), 'inside')).toBeNull();
    expect(moveRequestForDrop(index, node('adj'), node('adj2'), 'inside')).toBeNull();
    expect(moveRequestForDrop(index, node('adj2'), node('adj'), 'before')).toEqual({ parentId: null, index: 0 });
  });

  it('detects a no-op drop', () => {
    expect(isNoopMove(index, node('veg'), { parentId: 'food', index: 0 })).toBe(true);
    expect(isNoopMove(index, node('veg'), { parentId: 'food', index: 1 })).toBe(false);
    expect(isNoopMove(index, node('veg'), { parentId: null, index: 0 })).toBe(false);
  });

  it('counts all siblings for an archived node', () => {
    expect(siblingsForMove(index, node('old'), 'food').map((type) => type.id)).toEqual(['veg', 'sweet', 'fruit']);
    expect(siblingsForMove(index, node('veg'), 'food').map((type) => type.id)).toEqual(['sweet', 'fruit']);
  });

  it('offers as new parents only active nodes of the direction outside the branch', () => {
    expect(parentCandidates(index, node('sweet')).map((type) => type.id).sort()).toEqual(['car', 'food', 'fruit', 'veg']);
    expect(parentCandidates(index, node('adj'))).toEqual([]);
  });
});

describe('move indexes vs. the presentation order (issue #110)', () => {
  // Stored order Яблоки, Бананы, (archived) Абрикосы, Вишня — the alphabetical presentation is Бананы, Вишня, Яблоки.
  const fruitIndex = buildOperationTypeIndex([
    typeNode('p', 'Фрукты', { sortOrder: 0 }),
    typeNode('ya', 'Яблоки', { parentId: 'p', sortOrder: 0 }),
    typeNode('ba', 'Бананы', { parentId: 'p', sortOrder: 1 }),
    typeNode('ab', 'Абрикосы', { parentId: 'p', sortOrder: 2, isActive: false }),
    typeNode('vi', 'Вишня', { parentId: 'p', sortOrder: 3 }),
    typeNode('x', 'Другое', { sortOrder: 1 }),
  ]);
  const fruit = (id: string) => fruitIndex.byId.get(id)!;

  it('drop and «Переместить» indexes count the stored order of active siblings, not the sorted names', () => {
    expect(moveRequestForDrop(fruitIndex, fruit('x'), fruit('vi'), 'before')).toEqual({ parentId: 'p', index: 2 });
    expect(moveRequestForDrop(fruitIndex, fruit('x'), fruit('ba'), 'after')).toEqual({ parentId: 'p', index: 2 });
    expect(moveRequestForDrop(fruitIndex, fruit('x'), fruit('p'), 'inside')).toEqual({ parentId: 'p', index: 3 });
    expect(siblingsForMove(fruitIndex, fruit('x'), 'p').map((type) => type.id)).toEqual(['ya', 'ba', 'vi']);
    expect(siblingsForMove(fruitIndex, fruit('ab'), 'p').map((type) => type.id)).toEqual(['ya', 'ba', 'vi']);
    expect(isNoopMove(fruitIndex, fruit('vi'), { parentId: 'p', index: 2 })).toBe(true);
  });

  it('«Переместить» of a manual adjustment type is unavailable in the alphabetical mode only', () => {
    const move = (sortMode: 'manual' | 'alphabetical') =>
      operationTypeMenuEntries(node('adj'), sortMode).find((entry) => !isContextMenuSeparator(entry) && entry.id === 'move') as {
        disabled?: boolean;
      };
    expect(move('alphabetical').disabled).toBe(true);
    expect(move('manual').disabled).toBe(false);
    expect((operationTypeMenuEntries(node('food'), 'alphabetical')[2] as { disabled?: boolean }).disabled).toBe(false);
  });
});

describe('context menu of a node (issue #65 §6)', () => {
  const shape = (entries: ReturnType<typeof operationTypeMenuEntries>) =>
    entries.map((entry) => (isContextMenuSeparator(entry) ? '—' : entry.label));

  it('has the items in the required order with separators', () => {
    expect(shape(operationTypeMenuEntries(node('food')))).toEqual([
      'Добавить подкатегорию',
      'Переименовать',
      'Переместить',
      'Объединить с другой',
      '—',
      'История операций',
      '—',
      'Архивировать',
    ]);
  });

  it('offers «Восстановить» for an archived node and explains disabled items', () => {
    const entries = operationTypeMenuEntries(node('gone'));
    expect(shape(entries).at(-1)).toBe('Восстановить');
    const add = entries[0] as { disabled?: boolean; disabledReason?: string | null };
    expect(add.disabled).toBe(true);
    expect(add.disabledReason).toBeTruthy();
    const adjustment = operationTypeMenuEntries(node('adj'))[0] as { disabled?: boolean; disabledReason?: string | null };
    expect(adjustment.disabledReason).toBe('У ручных корректировок нет подкатегорий');
  });
});
