import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { CursorPageOptions, toCursorParams } from '../../shared/pagination/cursor-page';
import {
  Fund,
  FundAllocationRequest,
  FundKind,
  FundPage,
  FundSpendingRequest,
  FundWriteRequest,
  WalletReservation,
} from './funds-api.models';

/** HTTP client of the Funds module (docs/api/openapi.yaml, tag Funds; ADR-0010 §4). */
@Injectable({ providedIn: 'root' })
export class FundsApiService {
  private readonly baseUrl = `${environment.apiBaseUrl}/funds`;

  constructor(private readonly http: HttpClient) {}

  /** Closed funds are listed only with `includeClosed`. */
  list(options: { includeClosed?: boolean; kind?: FundKind | null } & CursorPageOptions = {}): Observable<FundPage> {
    let params = toCursorParams(options);
    if (options.includeClosed) {
      params = params.set('includeClosed', 'true');
    }
    if (options.kind) {
      // #125: one type only (Unclassified — the funds that still need a choice).
      params = params.set('kind', options.kind);
    }
    return this.http.get<FundPage>(this.baseUrl, { params });
  }

  get(id: string): Observable<Fund> {
    return this.http.get<Fund>(`${this.baseUrl}/${id}`);
  }

  create(request: FundWriteRequest): Observable<Fund> {
    return this.http.post<Fund>(this.baseUrl, request);
  }

  /** All fields are sent as a whole (an omitted loan link, creditor or start date is removed). */
  update(id: string, request: FundWriteRequest): Observable<Fund> {
    return this.http.patch<Fund>(`${this.baseUrl}/${id}`, request);
  }

  /** Only a fund without reserve history and spendings (409 otherwise — close it instead). */
  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/${id}`);
  }

  /** Releases every reserve; final. */
  close(id: string): Observable<Fund> {
    return this.http.post<Fund>(`${this.baseUrl}/${id}/close`, {});
  }

  /** #161 (ADR-0032 §2): the whole wallet (`accountId` null) or an account, in `currencyId`; 409 `fund-insufficient-free-funds` with the available amount in `detail` when the coverage (§3) would get a deficit. */
  reserve(id: string, request: FundAllocationRequest): Observable<Fund> {
    return this.http.post<Fund>(`${this.baseUrl}/${id}/reserve`, request);
  }

  /** #161 (ADR-0032 §4): `allocationId` — that position, in its currency; the legacy `accountId` form still works. */
  release(id: string, request: FundAllocationRequest): Observable<Fund> {
    return this.http.post<Fund>(`${this.baseUrl}/${id}/release`, request);
  }

  /**
   * An expense against the fund's goal: creates a regular expense operation (any wallet, `currencyId` or the fund
   * currency, parts over the accounts as POST /operations) and releases the fund's reserve on every account it touches
   * (not more than the allocation). The amount is converted into the fund currency by `manualRate` or the current rate
   * (ADR-0012 М8). 400: a missing field, an amount or a manual rate ≤ 0, an unknown wallet or operation type, an
   * inactive or non-expense type, a date outside [account accounting start .. today] (`fund-validation-error`), no rate
   * and no manual rate (`rate-required`). 409 (`fund-conflict`): a closed fund, nothing left of the goal, the converted
   * amount more than `remaining` (in `detail`).
   */
  recordSpending(id: string, request: FundSpendingRequest): Observable<Fund> {
    return this.http.post<Fund>(`${this.baseUrl}/${id}/spendings`, request);
  }

  /** Every wallet, archived ones included; no pagination. */
  listWalletReservations(): Observable<WalletReservation[]> {
    return this.http.get<WalletReservation[]>(`${this.baseUrl}/wallet-reservations`);
  }
}
