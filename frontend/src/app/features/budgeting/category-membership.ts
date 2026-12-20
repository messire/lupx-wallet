import { ExpenseCategory } from '../../data-access/budgeting/budgeting-api.models';
import { OperationTypeIndex, ancestorsOf, descendantsOf, operationTypePath } from '../../data-access/reference-data/operation-type-tree';

/**
 * Budget category membership by branches of the operation type tree (issue #141, ADR-0010 §5) — the client mirror of the
 * server's `ExpenseCategoryMembershipResolver`, for the editor and the categories table only (the server decides the
 * execution). A category stores selected nodes; a type belongs to the category of the nearest explicitly selected node
 * among the type itself and its ancestors, so a more specific assignment of another category wins for its sub-branch.
 * Pure functions, no Angular.
 */

/** Key standing for the edited category itself (a new one has no id yet). */
export const SELF = '\u0000self';

/** Explicit assignments of the other categories: node id → category id. */
export function otherAssignments(categories: readonly ExpenseCategory[], selfId: string | null): Map<string, string> {
  const owners = new Map<string, string>();
  for (const category of categories) {
    if (category.id !== selfId) {
      for (const typeId of category.operationTypeIds) {
        if (!owners.has(typeId)) owners.set(typeId, category.id);
      }
    }
  }
  return owners;
}

/** The owner of the nearest explicitly assigned node among the type (when `includeSelf`) and its ancestors. */
export function nearestOwner(index: OperationTypeIndex, owners: ReadonlyMap<string, string>, typeId: string, includeSelf: boolean): string | null {
  if (includeSelf && owners.has(typeId)) {
    return owners.get(typeId)!;
  }
  const ancestors = ancestorsOf(index, typeId);
  for (let i = ancestors.length - 1; i >= 0; i--) {
    const owner = owners.get(ancestors[i].id);
    if (owner !== undefined) return owner;
  }
  return null;
}

/** Owners with the selection of the edited category marked as {@link SELF}. */
export function ownersWithSelection(others: ReadonlyMap<string, string>, selection: Iterable<string>): Map<string, string> {
  const owners = new Map(others);
  for (const id of selection) owners.set(id, SELF);
  return owners;
}

/**
 * The minimal selection: repeats and nodes already covered by a selected ancestor of this category are dropped; a node
 * under another category's exception stays (it is a nearer assignment). Children are never replaced by their parent.
 */
export function minimalSelection(index: OperationTypeIndex, selection: Iterable<string>, others: ReadonlyMap<string, string>): string[] {
  const distinct = [...new Set(selection)];
  const owners = ownersWithSelection(others, distinct);
  return distinct.filter((id) => nearestOwner(index, owners, id, false) !== SELF);
}

/** Selection after a click on a node: unselect it, or select it and drop its descendants this selection already covered. */
export function toggleSelection(
  index: OperationTypeIndex,
  selection: readonly string[],
  others: ReadonlyMap<string, string>,
  typeId: string,
): string[] {
  if (selection.includes(typeId)) {
    return selection.filter((id) => id !== typeId);
  }
  return minimalSelection(index, [...selection, typeId], others);
}

/** What a tree row of the editor shows for one node. */
export type NodeState =
  /** Selected in this category. */
  | { kind: 'selected'; exceptionOf: string | null }
  /** Covered by a selected ancestor of this category — shown checked, nothing to add. */
  | { kind: 'inherited' }
  /** Explicitly assigned to another category (one node — one category): not selectable here. */
  | { kind: 'taken'; categoryId: string }
  /** Free (`inheritedFrom` null) or inside another category's branch — selecting it makes an exception. */
  | { kind: 'free'; inheritedFrom: string | null };

export function nodeState(index: OperationTypeIndex, others: ReadonlyMap<string, string>, selection: readonly string[], typeId: string): NodeState {
  const owners = ownersWithSelection(others, selection);
  if (selection.includes(typeId)) {
    const parentOwner = nearestOwner(index, owners, typeId, false);
    return { kind: 'selected', exceptionOf: parentOwner && parentOwner !== SELF ? parentOwner : null };
  }
  const taken = others.get(typeId);
  if (taken !== undefined) {
    return { kind: 'taken', categoryId: taken };
  }
  const owner = nearestOwner(index, owners, typeId, false);
  return owner === SELF ? { kind: 'inherited' } : { kind: 'free', inheritedFrom: owner };
}

/** A selected node of the summary: its path and the sub-branches other categories took out of it. */
export interface SelectionSummaryItem {
  readonly id: string;
  readonly path: string;
  /** Category this node is an exception from (it lies inside that category's branch), or null. */
  readonly exceptionOf: string | null;
  /** Explicit assignments of other categories inside this node's branch that win over it. */
  readonly exclusions: readonly { readonly id: string; readonly path: string; readonly categoryId: string }[];
}

export function selectionSummary(index: OperationTypeIndex, others: ReadonlyMap<string, string>, selection: readonly string[]): SelectionSummaryItem[] {
  const owners = ownersWithSelection(others, selection);
  return selection
    .map((id) => {
      const parentOwner = nearestOwner(index, owners, id, false);
      const exclusions = descendantsOf(index, id)
        .filter((node) => others.has(node.id) && ownerPathIs(index, owners, node.id, id))
        .map((node) => ({ id: node.id, path: operationTypePath(index, node.id), categoryId: others.get(node.id)! }));
      return {
        id,
        path: operationTypePath(index, id),
        exceptionOf: parentOwner && parentOwner !== SELF ? parentOwner : null,
        exclusions,
      };
    })
    .sort((a, b) => a.path.localeCompare(b.path, 'ru'));
}

/** The nearest selected node of this category above `typeId` is exactly `ancestorId`. */
function ownerPathIs(index: OperationTypeIndex, owners: ReadonlyMap<string, string>, typeId: string, ancestorId: string): boolean {
  const ancestors = ancestorsOf(index, typeId);
  for (let i = ancestors.length - 1; i >= 0; i--) {
    if (owners.has(ancestors[i].id)) return ancestors[i].id === ancestorId;
  }
  return false;
}
