import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { CursorPageOptions, toCursorParams } from '../../shared/pagination/cursor-page';
import { CreateTransferRequest, Transfer, TransferPage } from './transfers-api.models';

export interface TransferListFilters extends CursorPageOptions {
  /** Wallet as the source OR the target (openapi.yaml). */
  walletId?: string;
  /** Account as the source OR the target (openapi.yaml). */
  accountId?: string;
}

@Injectable({ providedIn: 'root' })
export class TransfersApiService {
  constructor(private readonly http: HttpClient) {}

  list(filters: TransferListFilters = {}): Observable<TransferPage> {
    let params = new HttpParams();
    if (filters.walletId) {
      params = params.set('walletId', filters.walletId);
    }
    if (filters.accountId) {
      params = params.set('accountId', filters.accountId);
    }
    params = toCursorParams(filters, params);

    return this.http.get<TransferPage>(`${environment.apiBaseUrl}/transfers`, { params });
  }

  create(request: CreateTransferRequest): Observable<Transfer> {
    return this.http.post<Transfer>(`${environment.apiBaseUrl}/transfers`, request);
  }

  /** Soft delete (ADR-0002): both operation halves are marked deleted, any transfer date. */
  delete(transferId: string): Observable<void> {
    return this.http.delete<void>(`${environment.apiBaseUrl}/transfers/${transferId}`);
  }

  /** Restores a soft-deleted transfer together with both operation halves (200 Transfer). */
  restore(transferId: string): Observable<Transfer> {
    return this.http.post<Transfer>(`${environment.apiBaseUrl}/transfers/${transferId}/restore`, {});
  }
}
