// Mirrors docs/api/openapi.yaml (ReferenceItem, OperationType, Currency,
// AvailableCurrency, OperationBehaviorKind schemas and their *Page variants).

import { CursorPage } from '../../shared/pagination/cursor-page';
import { OperationTypeBehavior } from '../operations/operations-api.models';

export type { OperationTypeBehavior };

export interface ReferenceItem {
  id: string;
  name: string;
  isActive: boolean;
}

export type ReferenceItemPage = CursorPage<ReferenceItem>;

export interface OperationType {
  id: string;
  name: string;
  /**
   * The kind of transaction the type creates (ADR-0014 §2). `Transfer` only on deactivated types created before
   * issue #46 (the former system type «Перевод»): a transfer no longer uses an operation type.
   */
  behaviorKind: OperationTypeBehavior | 'Transfer';
  isActive: boolean;
  /**
   * ADR-0018: the parent of the same behavior; null — a root. The server always sends the four hierarchy fields;
   * they are optional here only so that flat fixtures stay valid (a missing value means a root at position 0).
   */
  parentId?: string | null;
  /** Manual order among siblings (ascending). */
  sortOrder?: number;
  /** Key of the operation type icon catalog (`OPERATION_TYPE_ICON_CATALOG`), `^[a-z0-9-]{1,40}$`. */
  icon?: string | null;
  /** `#RRGGBB`, stored upper-case. */
  color?: string | null;
}

export type OperationTypePage = CursorPage<OperationType>;

/** POST /operation-types (ADR-0018: optional parent of the same behavior, icon and color). */
export interface OperationTypeCreateRequest {
  name: string;
  behaviorKind: OperationTypeBehavior;
  parentId?: string | null;
  icon?: string | null;
  color?: string | null;
}

/** PATCH /operation-types/{id}: an absent field is kept; an explicit null clears icon/color. */
export interface OperationTypeUpdateRequest {
  name?: string;
  icon?: string | null;
  color?: string | null;
  /** New parent (null — the root): the branch moves to the end of its children in the same transaction. */
  parentId?: string | null;
}

/** POST /operation-types/{id}/move: the new parent (null — root) and the position among its siblings. */
export interface OperationTypeMoveRequest {
  parentId: string | null;
  index: number;
}

export interface OperationTypeBudgetCategoryRef {
  id: string;
  name: string;
}

/** GET /operation-types/{id}/usage. */
export interface OperationTypeUsage {
  /** Not deleted operations of the node itself (descendants excluded). */
  operationCount: number;
  deletedOperationCount: number;
  planCount: number;
  activePlanCount: number;
  /** Direct subcategories, archived included. */
  childCount: number;
  activeChildCount: number;
  budgetCategory: OperationTypeBudgetCategoryRef | null;
}

/** GET /operation-types/{id}/archive-preview: active nodes of the branch that go to the archive, and their active plans. */
export interface OperationTypeArchivePreview {
  nodes: { id: string; name: string; path: string }[];
  activePlanCount: number;
  plans: { id: string; name: string }[];
}

/** GET /operation-types/{id}/merge-preview?targetId= — changes nothing. */
export interface OperationTypeMergePreview {
  source: OperationType;
  target: OperationType;
  movedChildren: OperationType[];
  operationCount: number;
  deletedOperationCount: number;
  planCount: number;
  budget: {
    sourceCategory: OperationTypeBudgetCategoryRef | null;
    targetCategory: OperationTypeBudgetCategoryRef | null;
    conflict: boolean;
  };
  nameConflicts: string[];
  canMerge: boolean;
  blockingReasons: string[];
}

/** POST /operation-types/{id}/merge. */
export interface OperationTypeMergeResult {
  target: OperationType;
  archivedSource: OperationType;
  movedOperations: number;
  movedPlans: number;
  movedChildren: number;
}

/** An active currency — presence in the list means it is active, there is no deactivation. */
export interface Currency {
  id: string;
  code: string;
  name: string;
}

export type CurrencyPage = CursorPage<Currency>;

/** An entry of the currency list provided by the exchange-rate service (GET /currencies/available). */
export interface AvailableCurrency {
  code: string;
  /** English name, as published by the service. */
  name: string;
  /** The currency has already been added to the active ones. */
  isActive: boolean;
}

/** An entry of the computed list of operation type behaviors (GET /operation-behavior-kinds); no id. */
export interface OperationBehaviorKind {
  code: OperationTypeBehavior;
  name: string;
}
