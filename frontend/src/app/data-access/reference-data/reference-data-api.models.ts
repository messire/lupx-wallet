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
}

export type OperationTypePage = CursorPage<OperationType>;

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
