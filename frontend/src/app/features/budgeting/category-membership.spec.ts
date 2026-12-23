import { buildOperationTypeIndex } from '../../data-access/reference-data/operation-type-tree';
import { OperationType } from '../../data-access/reference-data/reference-data-api.models';
import { SELF, minimalSelection, nodeState, otherAssignments, selectionSummary, toggleSelection } from './category-membership';

const type = (id: string, name: string, parentId: string | null = null): OperationType =>
  ({ id, name, behaviorKind: 'Expense', isActive: true, parentId }) as OperationType;

// «Еда и напитки» / «Мясо» / «Курица», «Еда и напитки» / «Алкоголь» / «Пиво», «Дом».
const index = buildOperationTypeIndex([
  type('drinks', 'Еда и напитки'),
  type('meat', 'Мясо', 'drinks'),
  type('chicken', 'Курица', 'meat'),
  type('alcohol', 'Алкоголь', 'drinks'),
  type('beer', 'Пиво', 'alcohol'),
  type('home', 'Дом'),
]);

describe('category membership by branches (issue #141)', () => {
  const none = new Map<string, string>();
  const boozeTakesAlcohol = new Map([['alcohol', 'c-booze']]);

  it('replaces selected descendants by their parent, whatever the order, and adds nothing for a covered descendant', () => {
    let selection: string[] = [];
    selection = toggleSelection(index, selection, none, 'meat');
    selection = toggleSelection(index, selection, none, 'chicken');
    expect(selection).toEqual(['meat']);
    selection = toggleSelection(index, selection, none, 'drinks');
    expect(selection).toEqual(['drinks']);

    expect(minimalSelection(index, ['drinks', 'chicken', 'meat', 'drinks'], none)).toEqual(['drinks']);
  });

  it('never replaces all selected children by the parent', () => {
    expect(minimalSelection(index, ['meat', 'alcohol'], none)).toEqual(['meat', 'alcohol']);
  });

  it('after unselecting the parent no hidden duplicate comes back', () => {
    let selection = toggleSelection(index, ['chicken'], none, 'drinks');
    selection = toggleSelection(index, selection, none, 'drinks');
    expect(selection).toEqual([]);
  });

  it('shows inherited, taken and exception states', () => {
    const selection = ['drinks'];
    expect(nodeState(index, boozeTakesAlcohol, selection, 'drinks')).toEqual({ kind: 'selected', exceptionOf: null });
    expect(nodeState(index, boozeTakesAlcohol, selection, 'chicken')).toEqual({ kind: 'inherited' });
    expect(nodeState(index, boozeTakesAlcohol, selection, 'alcohol')).toEqual({ kind: 'taken', categoryId: 'c-booze' });
    expect(nodeState(index, boozeTakesAlcohol, selection, 'beer')).toEqual({ kind: 'free', inheritedFrom: 'c-booze' });
    expect(nodeState(index, boozeTakesAlcohol, ['drinks', 'beer'], 'beer')).toEqual({ kind: 'selected', exceptionOf: 'c-booze' });
    expect(nodeState(index, new Map([['drinks', 'c-food']]), [], 'alcohol')).toEqual({ kind: 'free', inheritedFrom: 'c-food' });
  });

  it('keeps a selection inside another category exception', () => {
    expect(minimalSelection(index, ['drinks', 'beer'], boozeTakesAlcohol)).toEqual(['drinks', 'beer']);
  });

  it('summarises the selection with the branches other categories took out', () => {
    const summary = selectionSummary(index, boozeTakesAlcohol, ['drinks']);
    expect(summary).toEqual([
      { id: 'drinks', path: 'Еда и напитки', exceptionOf: null, exclusions: [{ id: 'alcohol', path: 'Еда и напитки / Алкоголь', categoryId: 'c-booze' }] },
    ]);
  });

  it('reads the explicit assignments of the other categories only', () => {
    const owners = otherAssignments(
      [
        { id: 'c-food', name: 'Еда', isActive: true, operationTypeIds: ['drinks'] },
        { id: 'c-booze', name: 'Алкоголь', isActive: true, operationTypeIds: ['alcohol'] },
      ],
      'c-food',
    );
    expect([...owners]).toEqual([['alcohol', 'c-booze']]);
    expect(SELF).not.toBe('c-food');
  });
});
