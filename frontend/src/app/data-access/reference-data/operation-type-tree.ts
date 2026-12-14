import { OperationType, OperationTypeBehavior } from './reference-data-api.models';

/** Separator of a full path «Еда / Сладкое / К чаю» (the same as the server's archive-preview path). */
export const OPERATION_TYPE_PATH_SEPARATOR = ' / ';

/** The two directions that have trees (ADR-0018 §1); DeltaAdjustment stays a flat list. */
export type OperationTypeDirection = Extract<OperationTypeBehavior, 'Expense' | 'Income'>;

/**
 * How siblings are shown (issue #110, ADR-0018 §3): `alphabetical` — by name, a presentation mode only; `manual` — the
 * stored order (`sortOrder`) that drag & drop and «Переместить» change. Switching never rewrites the stored order.
 */
export type OperationTypeSortMode = 'alphabetical' | 'manual';

/** The mode of a first visit (and of a missing/broken preference). */
export const DEFAULT_OPERATION_TYPE_SORT_MODE: OperationTypeSortMode = 'alphabetical';

/** Russian, case- and accent-insensitive («е» = «ё»), numbers by value («Кафе 2» before «Кафе 10»). */
const NAME_COLLATOR = new Intl.Collator('ru', { sensitivity: 'base', numeric: true });

function compareIds(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/**
 * The one name comparator of the operation type trees (issue #110): locale-aware by name, then by id — equal names
 * (allowed in different branches and among archived nodes) still get a stable order.
 */
export function compareOperationTypeNames(a: OperationType, b: OperationType): number {
  return NAME_COLLATOR.compare(a.name, b.name) || compareIds(a.id, b.id);
}

/** The stored manual order: `sortOrder`, then the name comparator (equal sortOrder in old data stays deterministic). */
export function compareOperationTypesManual(a: OperationType, b: OperationType): number {
  return (a.sortOrder ?? 0) - (b.sortOrder ?? 0) || compareOperationTypeNames(a, b);
}

/**
 * Read index of the operation type reference built from GET /operation-types/tree (ADR-0018). Pure data, no Angular:
 * the store, the selector and the editor share it, so the tree is built in one place.
 */
export interface OperationTypeIndex {
  readonly byId: ReadonlyMap<string, OperationType>;
  /**
   * Children by parent id (`null` — roots) in the canonical manual order (sortOrder, then name). All behaviors
   * together. The server's move index and drag & drop are computed on this order, whatever mode is shown.
   */
  readonly children: ReadonlyMap<string | null, readonly OperationType[]>;
  /** The same children by name (presentation order of the alphabetical mode only). */
  readonly alphabeticalChildren: ReadonlyMap<string | null, readonly OperationType[]>;
}

export function parentIdOf(type: OperationType): string | null {
  return type.parentId ?? null;
}

export function buildOperationTypeIndex(types: readonly OperationType[]): OperationTypeIndex {
  const byId = new Map(types.map((type) => [type.id, type]));
  const children = new Map<string | null, OperationType[]>();
  for (const type of types) {
    // A parent missing from the list (should not happen) makes the node a root, so it is never lost.
    const parent = parentIdOf(type);
    const key = parent && byId.has(parent) ? parent : null;
    const list = children.get(key) ?? [];
    list.push(type);
    children.set(key, list);
  }
  const alphabeticalChildren = new Map<string | null, OperationType[]>();
  for (const [parent, list] of children) {
    list.sort(compareOperationTypesManual);
    alphabeticalChildren.set(parent, [...list].sort(compareOperationTypeNames));
  }
  return { byId, children, alphabeticalChildren };
}

/**
 * Children of `parentId` (null — roots), optionally of one behavior and only active ones. `order` — the presentation
 * order; without it the canonical manual order (move indexes, drag & drop).
 */
export function childrenOf(
  index: OperationTypeIndex,
  parentId: string | null,
  options: { behavior?: OperationType['behaviorKind']; activeOnly?: boolean; order?: OperationTypeSortMode } = {},
): OperationType[] {
  const lists = options.order === 'alphabetical' ? index.alphabeticalChildren : index.children;
  return (lists.get(parentId) ?? []).filter(
    (type) => (!options.behavior || type.behaviorKind === options.behavior) && (!options.activeOnly || type.isActive),
  );
}

/** Ancestors of the node from the root down to its parent. A cycle in bad data stops the walk. */
export function ancestorsOf(index: OperationTypeIndex, id: string): OperationType[] {
  const result: OperationType[] = [];
  const seen = new Set<string>([id]);
  let parent = index.byId.get(id)?.parentId ?? null;
  while (parent && !seen.has(parent)) {
    const node = index.byId.get(parent);
    if (!node) break;
    result.unshift(node);
    seen.add(parent);
    parent = node.parentId ?? null;
  }
  return result;
}

/** «Родитель / Ребёнок» by the current reference; the id itself when the type is unknown. */
export function operationTypePath(index: OperationTypeIndex, id: string): string {
  const node = index.byId.get(id);
  if (!node) {
    return id;
  }
  return [...ancestorsOf(index, id), node].map((type) => type.name).join(OPERATION_TYPE_PATH_SEPARATOR);
}

/** Every descendant of the node (depth-first, in tree order), archived ones included. */
export function descendantsOf(index: OperationTypeIndex, id: string): OperationType[] {
  const result: OperationType[] = [];
  const visit = (parent: string) => {
    for (const child of index.children.get(parent) ?? []) {
      if (result.includes(child)) continue;
      result.push(child);
      visit(child.id);
    }
  };
  visit(id);
  return result;
}

/** `candidate` is the node itself or one of its descendants — not a valid new parent / merge target. */
export function isSelfOrDescendant(index: OperationTypeIndex, id: string, candidate: string): boolean {
  return candidate === id || ancestorsOf(index, candidate).some((ancestor) => ancestor.id === id);
}

export function depthOf(index: OperationTypeIndex, id: string): number {
  return ancestorsOf(index, id).length;
}

/** A visible row of a rendered tree. */
export interface OperationTypeTreeRow {
  readonly type: OperationType;
  /** 0 — a root. */
  readonly level: number;
  readonly hasChildren: boolean;
  readonly expanded: boolean;
  /** Position among the visible siblings (1-based) and their count — aria-posinset/aria-setsize. */
  readonly posInSet: number;
  readonly setSize: number;
}

/**
 * Rows of a tree of one behavior, depth-first, children shown only under expanded nodes — the one tree builder of the
 * editor, the selectors, search and the parent fields (issue #110). `order` sorts siblings only (depth and branches
 * are kept); `manual` by default. `includeNode` hides nodes (e.g. archived ones); a hidden node hides its branch too.
 */
export function flattenOperationTypeTree(
  index: OperationTypeIndex,
  behavior: OperationType['behaviorKind'],
  expanded: ReadonlySet<string>,
  includeNode: (type: OperationType) => boolean = () => true,
  order: OperationTypeSortMode = 'manual',
): OperationTypeTreeRow[] {
  const rows: OperationTypeTreeRow[] = [];
  const visit = (parent: string | null, level: number) => {
    const siblings = childrenOf(index, parent, { behavior, order }).filter(includeNode);
    siblings.forEach((type, position) => {
      const hasChildren = childrenOf(index, type.id, { behavior }).some(includeNode);
      const isExpanded = hasChildren && expanded.has(type.id);
      rows.push({ type, level, hasChildren, expanded: isExpanded, posInSet: position + 1, setSize: siblings.length });
      if (isExpanded) {
        visit(type.id, level + 1);
      }
    });
  };
  visit(null, 0);
  return rows;
}

/** Search hit: the node and its full path. */
export interface OperationTypeSearchHit {
  readonly type: OperationType;
  readonly path: string;
}

/**
 * Case-insensitive search over every level of one behavior by name; each hit carries its full path. Results keep the
 * tree order of `order`, so a parent comes before its children.
 */
export function searchOperationTypes(
  index: OperationTypeIndex,
  behavior: OperationType['behaviorKind'],
  query: string,
  includeNode: (type: OperationType) => boolean = () => true,
  order: OperationTypeSortMode = 'manual',
): OperationTypeSearchHit[] {
  const needle = query.trim().toLocaleLowerCase('ru');
  if (!needle) {
    return [];
  }
  const all = flattenOperationTypeTree(index, behavior, new Set(index.byId.keys()), includeNode, order);
  return all
    .filter((row) => row.type.name.toLocaleLowerCase('ru').includes(needle))
    .map((row) => ({ type: row.type, path: operationTypePath(index, row.type.id) }));
}
