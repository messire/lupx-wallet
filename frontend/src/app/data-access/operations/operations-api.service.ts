import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from '../../../environments/environment';
import { CursorPageOptions, toCursorParams } from '../../shared/pagination/cursor-page';
import {
  CreateOperationRequest,
  DescriptionSuggestions,
  ExpenseSplitProposal,
  ExpenseSplitRequest,
  Operation,
  OperationKind,
  OperationPage,
  StatedBalanceRequest,
  StatedBalanceResult,
  UpdateOperationRequest,
} from './operations-api.models';

export interface OperationListFilters extends CursorPageOptions {
  /** Transactions with a posting on any account of the wallet (a transfer matches both its source and its target). */
  walletId?: string;
  /** Transactions with any posting on the account (ADR-0014 §1). */
  accountId?: string;
  /** Only transactions of this kind. */
  kind?: OperationKind;
  operationTypeId?: string;
  /** With `operationTypeId`: the whole branch of the type (the node and all its descendants, ADR-0018 §2). */
  includeTypeDescendants?: boolean;
  dateFrom?: string;
  dateTo?: string;
  /** Issue #130: a case-insensitive substring of the description (the server applies it before pagination). */
  search?: string;
}

@Injectable({ providedIn: 'root' })
export class OperationsApiService {
  constructor(private readonly http: HttpClient) {}

  list(filters: OperationListFilters = {}): Observable<OperationPage> {
    let params = new HttpParams();
    if (filters.walletId) {
      params = params.set('walletId', filters.walletId);
    }
    if (filters.accountId) {
      params = params.set('accountId', filters.accountId);
    }
    if (filters.kind) {
      params = params.set('kind', filters.kind);
    }
    if (filters.operationTypeId) {
      params = params.set('operationTypeId', filters.operationTypeId);
      if (filters.includeTypeDescendants) {
        params = params.set('includeTypeDescendants', 'true');
      }
    }
    if (filters.dateFrom) {
      params = params.set('dateFrom', filters.dateFrom);
    }
    if (filters.dateTo) {
      params = params.set('dateTo', filters.dateTo);
    }
    if (filters.search?.trim()) {
      params = params.set('search', filters.search.trim());
    }
    params = toCursorParams(filters, params);

    return this.http.get<OperationPage>(`${environment.apiBaseUrl}/operations`, { params });
  }

  /**
   * GET /operations/description-suggestions (issue #130): descriptions already used in operations of the type, those
   * containing `query` (case-insensitive), distinct, the ones starting with it first, then the most recent.
   */
  descriptionSuggestions(operationTypeId: string, query: string, limit = 8): Observable<string[]> {
    let params = new HttpParams().set('operationTypeId', operationTypeId).set('limit', limit);
    if (query.trim()) {
      params = params.set('query', query.trim());
    }
    return this.http
      .get<DescriptionSuggestions>(`${environment.apiBaseUrl}/operations/description-suggestions`, { params })
      .pipe(map((response) => response.data));
  }

  create(request: CreateOperationRequest): Observable<Operation> {
    return this.http.post<Operation>(`${environment.apiBaseUrl}/operations`, request);
  }

  update(operationId: string, request: UpdateOperationRequest): Observable<Operation> {
    return this.http.patch<Operation>(`${environment.apiBaseUrl}/operations/${operationId}`, request);
  }

  /**
   * POST /operations/expense-split — the parts the server would write off for an expense (ADR-0012 §2), nothing is
   * stored. The client shows them, lets the user correct a rate (М7) and sends the parts in POST/PATCH /operations.
   */
  proposeExpenseSplit(request: ExpenseSplitRequest): Observable<ExpenseSplitProposal> {
    return this.http.post<ExpenseSplitProposal>(`${environment.apiBaseUrl}/operations/expense-split`, request);
  }

  /** Soft delete (ADR-0002 §3) of a transaction of any kind except a correction amount (409); a transfer is deleted whole. */
  delete(operationId: string): Observable<void> {
    return this.http.delete<void>(`${environment.apiBaseUrl}/operations/${operationId}`);
  }

  /**
   * States the balance of an account at the end of `date` (ADR-0003 §6, ADR-0012 §1). A repeated call for the same
   * date replaces the previous value: 201 means the balance was stated for the first time, 200 that it was replaced.
   * The account is required: the path without an account was removed (ADR-0014 §7).
   */
  setStatedBalance(walletId: string, accountId: string, date: string, amount: string): Observable<StatedBalanceResult> {
    const body: StatedBalanceRequest = { amount };
    const path = `${environment.apiBaseUrl}/wallets/${walletId}/accounts/${accountId}/stated-balances/${date}`;
    return this.http
      .put<Operation>(path, body, { observe: 'response' })
      .pipe(map((response) => ({ correction: response.body as Operation, created: response.status === 201 })));
  }

  /** Restores a soft-deleted transaction of any kind, a transfer whole (409 if it is not deleted or is a correction amount). */
  restore(operationId: string): Observable<Operation> {
    return this.http.post<Operation>(`${environment.apiBaseUrl}/operations/${operationId}/restore`, {});
  }
}
