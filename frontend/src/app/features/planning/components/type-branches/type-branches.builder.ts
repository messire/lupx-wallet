import { FinancialPlanTypeBranch } from '../../../../data-access/reporting/financial-plan.models';
import { OperationTypeIndex, OperationTypeSortMode, childrenOf } from '../../../../data-access/reference-data/operation-type-tree';

/** A row of the hierarchical «by type» actual (ADR-0018 §2): the amounts are the server's, never summed here. */
export interface TypeBranchRow {
  readonly id: string;
  readonly name: string;
  readonly level: number;
  readonly hasChildren: boolean;
  readonly expanded: boolean;
  readonly archived: boolean;
  readonly own: FinancialPlanTypeBranch['own'];
  readonly branch: FinancialPlanTypeBranch['branch'];
}

export interface TypeBranchSection {
  readonly direction: FinancialPlanTypeBranch['direction'];
  readonly title: string;
  readonly rows: TypeBranchRow[];
}

/**
 * Orders the server's `typeBranches` as a tree (sibling order of the current reference in the shared sort mode of issue
 * #110, manual by default; an unknown type goes last by id) and keeps the rows under collapsed nodes hidden. A node whose parent is not in the list is shown as a root.
 */
export function buildTypeBranchSections(
  branches: readonly FinancialPlanTypeBranch[],
  index: OperationTypeIndex,
  expanded: ReadonlySet<string>,
  sortMode: OperationTypeSortMode = 'manual',
): TypeBranchSection[] {
  const byId = new Map(branches.map((branch) => [branch.operationTypeId, branch]));
  const order = (id: string): number => {
    const type = index.byId.get(id);
    if (!type) return Number.MAX_SAFE_INTEGER;
    const siblings = childrenOf(index, type.parentId ?? null, { order: sortMode });
    return siblings.indexOf(type);
  };
  const childrenIn = (parentId: string | null, direction: string) =>
    branches
      .filter((branch) => branch.direction === direction)
      .filter((branch) => (parentId === null ? !branch.parentId || !byId.has(branch.parentId) : branch.parentId === parentId))
      .sort((a, b) => order(a.operationTypeId) - order(b.operationTypeId) || a.operationTypeId.localeCompare(b.operationTypeId));

  const sections: TypeBranchSection[] = [];
  for (const [direction, title] of [
    ['Expense', 'Траты'],
    ['Income', 'Доходы'],
  ] as const) {
    const rows: TypeBranchRow[] = [];
    const visit = (parentId: string | null, level: number, seen: Set<string>) => {
      for (const branch of childrenIn(parentId, direction)) {
        if (seen.has(branch.operationTypeId)) continue;
        seen.add(branch.operationTypeId);
        const type = index.byId.get(branch.operationTypeId);
        const hasChildren = branches.some((other) => other.parentId === branch.operationTypeId && other.direction === direction);
        const isExpanded = hasChildren && expanded.has(branch.operationTypeId);
        rows.push({
          id: branch.operationTypeId,
          name: type?.name ?? 'Тип операции',
          level,
          hasChildren,
          expanded: isExpanded,
          archived: type ? !type.isActive : false,
          own: branch.own,
          branch: branch.branch,
        });
        if (isExpanded) {
          visit(branch.operationTypeId, level + 1, seen);
        }
      }
    };
    visit(null, 0, new Set());
    if (rows.length) {
      sections.push({ direction, title, rows });
    }
  }
  return sections;
}
