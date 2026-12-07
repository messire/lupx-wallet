import { Params } from '@angular/router';
import { OperationTypeDirection } from '../../data-access/reference-data/operation-type-tree';

/** The operation type editor: «Настройки → Справочники → Типы операций» (ADR-0018 §3). */
export const OPERATION_TYPES_EDITOR_PATH = '/settings/reference-data';

/** Sub-tab of the editor: the two trees and the flat list of manual adjustments. */
export type OperationTypesEditorKind = OperationTypeDirection | 'DeltaAdjustment';

/**
 * Query of an addressable link into the editor: `tab=operation-types`, the sub-tab (`kind`), the selected node
 * (`type`) and the URL of a saved form draft to return to (`returnTo`, shown as «Вернуться к операции»).
 */
export function operationTypesEditorQuery(options: { kind?: OperationTypesEditorKind | null; typeId?: string | null; returnTo?: string | null } = {}): Params {
  return {
    tab: 'operation-types',
    ...(options.kind ? { kind: options.kind } : {}),
    ...(options.typeId ? { type: options.typeId } : {}),
    ...(options.returnTo ? { returnTo: options.returnTo } : {}),
  };
}

/** Only an in-app path is accepted as a return target (no open redirect). */
export function safeReturnUrl(value: string | null | undefined): string | null {
  return value && value.startsWith('/') && !value.startsWith('//') ? value : null;
}
