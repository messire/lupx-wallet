import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from '../../../environments/environment';
import { CursorPageOptions, toCursorParams } from '../../shared/pagination/cursor-page';
import {
  AvailableCurrency,
  Currency,
  CurrencyPage,
  OperationBehaviorKind,
  OperationType,
  OperationTypeArchivePreview,
  OperationTypeBehavior,
  OperationTypeCreateRequest,
  OperationTypeMergePreview,
  OperationTypeMergeResult,
  OperationTypeMoveRequest,
  OperationTypePage,
  OperationTypeUpdateRequest,
  OperationTypeUsage,
  ReferenceItem,
  ReferenceItemPage,
} from './reference-data-api.models';

/**
 * Single HTTP access point for reference data (docs/api/openapi.yaml: /wallet-types,
 * /operation-types, /currencies, /operation-behavior-kinds). Reused both by the quick-add
 * mini-forms in features/wallets and by the full reference-data management screen in
 * features/reference-data — no consumer duplicates these HTTP calls.
 */
@Injectable({ providedIn: 'root' })
export class ReferenceDataApiService {
  constructor(private readonly http: HttpClient) {}

  listWalletTypes(options: { includeInactive?: boolean; limit?: number } = {}): Observable<ReferenceItemPage> {
    return this.http.get<ReferenceItemPage>(`${environment.apiBaseUrl}/wallet-types`, { params: this.toParams(options) });
  }

  createWalletType(name: string): Observable<ReferenceItem> {
    return this.http.post<ReferenceItem>(`${environment.apiBaseUrl}/wallet-types`, { name });
  }

  deactivateWalletType(id: string): Observable<ReferenceItem> {
    return this.http.post<ReferenceItem>(`${environment.apiBaseUrl}/wallet-types/${id}/deactivate`, {});
  }

  deleteWalletType(id: string): Observable<void> {
    return this.http.delete<void>(`${environment.apiBaseUrl}/wallet-types/${id}`);
  }

  listOperationTypes(options: { includeInactive?: boolean; behaviorKind?: OperationTypeBehavior; limit?: number } = {}): Observable<OperationTypePage> {
    let params = this.toParams(options);
    if (options.behaviorKind) {
      params = params.set('behaviorKind', options.behaviorKind);
    }
    return this.http.get<OperationTypePage>(`${environment.apiBaseUrl}/operation-types`, { params });
  }

  /**
   * GET /operation-types/tree — the whole reference without pagination (ADR-0018, no 100 limit); roots first, then
   * nodes grouped by parentId, each group by sortOrder. Consumers read it through `OperationTypesStore`.
   */
  getOperationTypeTree(options: { includeInactive?: boolean; behaviorKind?: OperationTypeBehavior } = {}): Observable<OperationType[]> {
    let params = new HttpParams();
    if (options.includeInactive) {
      params = params.set('includeInactive', 'true');
    }
    if (options.behaviorKind) {
      params = params.set('behaviorKind', options.behaviorKind);
    }
    return this.http
      .get<{ data: OperationType[] }>(`${environment.apiBaseUrl}/operation-types/tree`, { params })
      .pipe(map((tree) => tree.data));
  }

  /** POST /operation-types; `parentId` — an active type of the same behavior (a DeltaAdjustment type is a root only). */
  createOperationType(request: OperationTypeCreateRequest): Observable<OperationType> {
    return this.http.post<OperationType>(`${environment.apiBaseUrl}/operation-types`, request);
  }

  /** PATCH /operation-types/{id}: name, icon, color. */
  updateOperationType(id: string, request: OperationTypeUpdateRequest): Observable<OperationType> {
    return this.http.patch<OperationType>(`${environment.apiBaseUrl}/operation-types/${id}`, request);
  }

  /** POST /operation-types/{id}/move: the whole branch moves, ids and references stay. */
  moveOperationType(id: string, request: OperationTypeMoveRequest): Observable<OperationType> {
    return this.http.post<OperationType>(`${environment.apiBaseUrl}/operation-types/${id}/move`, request);
  }

  getOperationTypeUsage(id: string): Observable<OperationTypeUsage> {
    return this.http.get<OperationTypeUsage>(`${environment.apiBaseUrl}/operation-types/${id}/usage`);
  }

  getOperationTypeArchivePreview(id: string): Observable<OperationTypeArchivePreview> {
    return this.http.get<OperationTypeArchivePreview>(`${environment.apiBaseUrl}/operation-types/${id}/archive-preview`);
  }

  /** POST /operation-types/{id}/archive: the node and its active descendants; returns the archived ones. */
  archiveOperationType(id: string): Observable<OperationType[]> {
    return this.http.post<OperationType[]>(`${environment.apiBaseUrl}/operation-types/${id}/archive`, {});
  }

  /** POST /operation-types/{id}/restore: the node and its archived ancestors; descendants only when asked. */
  restoreOperationType(id: string, includeDescendants: boolean): Observable<OperationType[]> {
    return this.http.post<OperationType[]>(`${environment.apiBaseUrl}/operation-types/${id}/restore`, { includeDescendants });
  }

  getOperationTypeMergePreview(id: string, targetId: string): Observable<OperationTypeMergePreview> {
    return this.http.get<OperationTypeMergePreview>(`${environment.apiBaseUrl}/operation-types/${id}/merge-preview`, {
      params: new HttpParams().set('targetId', targetId),
    });
  }

  /** POST /operation-types/{id}/merge — atomic; 409 with the reason and nothing changed on a conflict. */
  mergeOperationType(id: string, targetId: string): Observable<OperationTypeMergeResult> {
    return this.http.post<OperationTypeMergeResult>(`${environment.apiBaseUrl}/operation-types/${id}/merge`, { targetId });
  }

  /** Compatibility synonym of `archiveOperationType` (archives the branch, returns the type itself). */
  deactivateOperationType(id: string): Observable<OperationType> {
    return this.http.post<OperationType>(`${environment.apiBaseUrl}/operation-types/${id}/deactivate`, {});
  }

  deleteOperationType(id: string): Observable<void> {
    return this.http.delete<void>(`${environment.apiBaseUrl}/operation-types/${id}`);
  }

  /** Active currencies only (the API has no inactive state for currencies). */
  listCurrencies(options: CursorPageOptions = {}): Observable<CurrencyPage> {
    return this.http.get<CurrencyPage>(`${environment.apiBaseUrl}/currencies`, { params: toCursorParams(options) });
  }

  /** The full list of currencies from the exchange-rate service, read from the database (empty until the first rates refresh). */
  listAvailableCurrencies(): Observable<AvailableCurrency[]> {
    return this.http.get<AvailableCurrency[]>(`${environment.apiBaseUrl}/currencies/available`);
  }

  /** Adds an available currency to the active ones; the name is taken from the available list on the server. */
  createCurrency(code: string): Observable<Currency> {
    return this.http.post<Currency>(`${environment.apiBaseUrl}/currencies`, { code });
  }

  /** Removes the currency from the active ones (409 while a wallet or an operation, including deleted ones, uses it). */
  deleteCurrency(id: string): Observable<void> {
    return this.http.delete<void>(`${environment.apiBaseUrl}/currencies/${id}`);
  }

  /** The computed list of operation type behaviors: Income, Expense, DeltaAdjustment with Russian names (ADR-0014 §2). */
  listOperationBehaviorKinds(): Observable<OperationBehaviorKind[]> {
    return this.http.get<OperationBehaviorKind[]>(`${environment.apiBaseUrl}/operation-behavior-kinds`);
  }

  private toParams(options: { includeInactive?: boolean; limit?: number }): HttpParams {
    let params = new HttpParams();
    if (options.includeInactive) {
      params = params.set('includeInactive', 'true');
    }
    return toCursorParams(options, params);
  }
}
