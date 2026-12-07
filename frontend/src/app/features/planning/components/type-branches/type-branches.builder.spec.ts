import { buildOperationTypeIndex } from '../../../../data-access/reference-data/operation-type-tree';
import { FinancialPlanTypeBranch } from '../../../../data-access/reporting/financial-plan.models';
import { typeNode } from '@shared/testing/operation-types.testing';
import { buildTypeBranchSections } from './type-branches.builder';

const money = (amount: string) => ({ amount, currencyId: 'c-rub' });
const branch = (id: string, parentId: string | null, own: string, total: string, direction: 'Expense' | 'Income' = 'Expense'): FinancialPlanTypeBranch => ({
  operationTypeId: id,
  parentId,
  direction,
  own: money(own),
  branch: money(total),
});

// ADR-0018 §2 example (test data only): Еда 100, Сладкое 50, К чаю 20, Мороженое 30 → Еда 200, Сладкое 100.
const index = buildOperationTypeIndex([
  typeNode('food', 'Еда'),
  typeNode('sweet', 'Сладкое', { parentId: 'food' }),
  typeNode('tea', 'К чаю', { parentId: 'sweet', sortOrder: 0 }),
  typeNode('ice', 'Мороженое', { parentId: 'sweet', sortOrder: 1, isActive: false }),
  typeNode('salary', 'Зарплата', { behaviorKind: 'Income' }),
]);
const branches = [
  branch('ice', 'sweet', '30', '30'),
  branch('tea', 'sweet', '20', '20'),
  branch('sweet', 'food', '50', '100'),
  branch('food', null, '100', '200'),
  branch('salary', null, '500', '500', 'Income'),
];

describe('buildTypeBranchSections (ADR-0018 §2)', () => {
  it('shows the server own/branch values as a tree, collapsed by default', () => {
    const sections = buildTypeBranchSections(branches, index, new Set());
    expect(sections.map((section) => section.title)).toEqual(['Траты', 'Доходы']);
    expect(sections[0].rows.map((row) => [row.name, row.own.amount, row.branch.amount, row.hasChildren])).toEqual([['Еда', '100', '200', true]]);
  });

  it('expands branches in the manual order; an archived type keeps its history', () => {
    const rows = buildTypeBranchSections(branches, index, new Set(['food', 'sweet']))[0].rows;
    expect(rows.map((row) => [row.name, row.level, row.branch.amount])).toEqual([
      ['Еда', 0, '200'],
      ['Сладкое', 1, '100'],
      ['К чаю', 2, '20'],
      ['Мороженое', 2, '30'],
    ]);
    expect(rows[3].archived).toBe(true);
  });

  it('shows a node whose parent has no actual as a root', () => {
    const rows = buildTypeBranchSections([branch('tea', 'sweet', '20', '20')], index, new Set())[0].rows;
    expect(rows.map((row) => [row.name, row.level])).toEqual([['К чаю', 0]]);
  });
});
