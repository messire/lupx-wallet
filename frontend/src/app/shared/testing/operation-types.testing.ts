import { HttpTestingController } from '@angular/common/http/testing';
import { environment } from '../../../environments/environment';
import { OperationType } from '../../data-access/reference-data/reference-data-api.models';

/** URL of the full tree the shared OperationTypesStore loads (ADR-0018). */
export const OPERATION_TYPE_TREE_URL = `${environment.apiBaseUrl}/operation-types/tree?includeInactive=true`;

/** Answers the store's pending tree requests (none — nothing to do), so `httpMock.verify()` passes. */
export function flushOperationTypeTree(httpMock: HttpTestingController, types: OperationType[] = []): void {
  for (const request of httpMock.match((req) => req.url === `${environment.apiBaseUrl}/operation-types/tree`)) {
    if (!request.cancelled) {
      request.flush({ data: types });
    }
  }
}

/** A tree node fixture: Expense root unless said otherwise, active, sortOrder 0. */
export function typeNode(id: string, name: string, overrides: Partial<OperationType> = {}): OperationType {
  return { id, name, behaviorKind: 'Expense', isActive: true, parentId: null, sortOrder: 0, icon: null, color: null, ...overrides };
}
