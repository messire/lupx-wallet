import { OperationType, OperationTypeMoveRequest } from '../../../../data-access/reference-data/reference-data-api.models';
import {
  OperationTypeIndex,
  OperationTypeSortMode,
  childrenOf,
  isSelfOrDescendant,
} from '../../../../data-access/reference-data/operation-type-tree';
import { ContextMenuEntry } from '@shared/ui/context-menu/context-menu.models';

/**
 * Where a dragged node lands relative to the row under the pointer (ADR-0018 §3, issue #65 §6 «Drag & Drop»):
 * before/after the row on its level, inside it at the end, or inside it as the first child (`inside-first`).
 */
export type DropPosition = 'before' | 'after' | 'inside' | 'inside-first';

/**
 * The upper and lower quarter of a row mean «before»/«after»; the middle — «inside» (when nesting is allowed).
 *
 * `expandedWithChildren` — the row is an expanded parent whose children are shown right under it (review #65 R5): the
 * bottom edge of such a row is the top of its first child, so «after» there would land the node after the whole
 * subtree, far from the line. The lower quarter becomes «first child» instead (the line sits exactly where the node
 * lands); without nesting (an archived parent) the lower half is «before» the row — there is no honest «after» line.
 */
export function dropPositionFor(offsetY: number, height: number, canNest: boolean, expandedWithChildren = false): DropPosition {
  const after: DropPosition = expandedWithChildren ? (canNest ? 'inside-first' : 'before') : 'after';
  if (height <= 0) {
    return canNest ? 'inside' : after;
  }
  const ratio = offsetY / height;
  if (!canNest) {
    return ratio < 0.5 ? 'before' : after;
  }
  if (ratio < 0.25) return 'before';
  if (ratio > 0.75) return after;
  return 'inside';
}

/**
 * Siblings a moved node is positioned among (the server's index rule, OpenAPI `moveOperationType`): without the node
 * itself; for an active node only the active siblings count, for an archived one — all.
 */
export function siblingsForMove(index: OperationTypeIndex, node: OperationType, parentId: string | null): OperationType[] {
  return childrenOf(index, parentId, { behavior: node.behaviorKind }).filter(
    (sibling) => sibling.id !== node.id && (!node.isActive || sibling.isActive),
  );
}

/**
 * The move request of a drop of `dragged` on `target` at `position`; null when the drop is not allowed: on itself or
 * its own branch, another direction, inside an archived node, or a subcategory of a manual adjustment type.
 */
export function moveRequestForDrop(
  index: OperationTypeIndex,
  dragged: OperationType,
  target: OperationType | null,
  position: DropPosition,
): OperationTypeMoveRequest | null {
  if (!target) {
    // The root drop zone: the end of the roots.
    return { parentId: null, index: siblingsForMove(index, dragged, null).length };
  }
  if (target.behaviorKind !== dragged.behaviorKind || isSelfOrDescendant(index, dragged.id, target.id)) {
    return null;
  }
  if (position === 'inside' || position === 'inside-first') {
    if (!target.isActive || dragged.behaviorKind === 'DeltaAdjustment') {
      return null;
    }
    return { parentId: target.id, index: position === 'inside-first' ? 0 : siblingsForMove(index, dragged, target.id).length };
  }
  const parentId = target.parentId ?? null;
  const siblings = siblingsForMove(index, dragged, parentId);
  const targetPosition = siblings.findIndex((sibling) => sibling.id === target.id);
  if (targetPosition < 0) {
    // An archived target among active-only siblings: put the node at the end of the parent.
    return { parentId, index: siblings.length };
  }
  return { parentId, index: position === 'before' ? targetPosition : targetPosition + 1 };
}

/** A drop that changes nothing (same parent, same position) — no request is sent. */
export function isNoopMove(index: OperationTypeIndex, node: OperationType, request: OperationTypeMoveRequest): boolean {
  if ((node.parentId ?? null) !== request.parentId) {
    return false;
  }
  const all = childrenOf(index, request.parentId, { behavior: node.behaviorKind }).filter(
    (sibling) => !node.isActive || sibling.isActive || sibling.id === node.id,
  );
  return all.findIndex((sibling) => sibling.id === node.id) === request.index;
}

/** Valid new parents of a node for the «Переместить» dialog: active nodes of its direction outside its branch. */
export function parentCandidates(index: OperationTypeIndex, node: OperationType): OperationType[] {
  if (node.behaviorKind === 'DeltaAdjustment') {
    return [];
  }
  return [...index.byId.values()].filter(
    (candidate) => candidate.behaviorKind === node.behaviorKind && candidate.isActive && !isSelfOrDescendant(index, node.id, candidate.id),
  );
}

/** Ids of the context menu items. */
export type OperationTypeMenuAction = 'add-child' | 'rename' | 'move' | 'merge' | 'history' | 'archive' | 'restore';

/**
 * Context menu of a node (issue #65 §6): «Добавить подкатегорию», «Переименовать», «Переместить», «Объединить с другой»,
 * separator, «История операций», separator, «Архивировать» (an archived node — «Восстановить»). In the alphabetical
 * mode (issue #110) a manual adjustment type has nothing to move: no parent, and its position is the name.
 */
export function operationTypeMenuEntries(node: OperationType, sortMode: OperationTypeSortMode = 'manual'): ContextMenuEntry[] {
  const adjustment = node.behaviorKind === 'DeltaAdjustment';
  const archived = !node.isActive;
  const nothingToMove = adjustment && sortMode === 'alphabetical';
  return [
    {
      id: 'add-child',
      label: 'Добавить подкатегорию',
      disabled: adjustment || archived,
      disabledReason: adjustment ? 'У ручных корректировок нет подкатегорий' : archived ? 'Сначала восстановите тип' : null,
    },
    { id: 'rename', label: 'Переименовать' },
    {
      id: 'move',
      label: 'Переместить',
      disabled: nothingToMove,
      disabledReason: nothingToMove ? 'Порядок меняется в ручном режиме' : null,
    },
    {
      id: 'merge',
      label: 'Объединить с другой',
      disabled: archived,
      disabledReason: archived ? 'Сначала восстановите тип' : null,
    },
    { separator: true },
    { id: 'history', label: 'История операций' },
    { separator: true },
    archived ? { id: 'restore', label: 'Восстановить' } : { id: 'archive', label: 'Архивировать', danger: true },
  ];
}
