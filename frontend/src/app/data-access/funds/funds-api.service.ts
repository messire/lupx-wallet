import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { CursorPageOptions, toCursorParams } from '../../shared/pagination/cursor-page';
import {
  Fund,
  FundAllocationRequest,
  FundContributionExecution,
  FundContributionRequest,
  FundKind,
  FundPage,
  FundReservePlan,
  FundReservePlanRequest,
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

  /** From an account of any currency, in its currency; not more than the account's free funds (409 `fund-insufficient-free-funds`, the available amount in `detail`). */
  reserve(id: string, request: FundAllocationRequest): Observable<Fund> {
    return this.http.post<Fund>(`${this.baseUrl}/${id}/reserve`, request);
  }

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

  // ---- reserve plans (ADR-0017 §14) ----

  /** Every plan of the fund in creation order; no pagination. */
  listReservePlans(fundId: string): Observable<FundReservePlan[]> {
    return this.http.get<FundReservePlan[]>(this.reservePlansUrl(fundId));
  }

  getReservePlan(fundId: string, reservePlanId: string): Observable<FundReservePlan> {
    return this.http.get<FundReservePlan>(`${this.reservePlansUrl(fundId)}/${reservePlanId}`);
  }

  /** 400 `fund-validation-error` (amount ≤ 0, endDate with Once or before startDate…); 409 a closed fund or an archived account. */
  createReservePlan(fundId: string, request: FundReservePlanRequest): Observable<FundReservePlan> {
    return this.http.post<FundReservePlan>(this.reservePlansUrl(fundId), request);
  }

  /** All fields are sent as a whole. */
  updateReservePlan(fundId: string, reservePlanId: string, request: FundReservePlanRequest): Observable<FundReservePlan> {
    return this.http.patch<FundReservePlan>(`${this.reservePlansUrl(fundId)}/${reservePlanId}`, request);
  }

  /** Physical delete; the fund's reserves do not change. A plan of a closed fund can be deleted. */
  deleteReservePlan(fundId: string, reservePlanId: string): Observable<void> {
    return this.http.delete<void>(`${this.reservePlansUrl(fundId)}/${reservePlanId}`);
  }

  // ---- contributions (R3, ADR-0020 §4) ----

  /** History of executions (all funds, or one); never deleted. */
  listContributionExecutions(fundId?: string): Observable<FundContributionExecution[]> {
    const params = fundId ? new HttpParams().set('fundId', fundId) : undefined;
    return this.http.get<FundContributionExecution[]>(`${this.baseUrl}/contribution-executions`, { params });
  }

  /**
   * Sets the TOTAL executed amount of an occurrence (0 undoes it); the allocation changes by the difference atomically.
   * A repeat with the same total changes nothing. 409: not enough free money, a future date, a cancelled remainder.
   */
  executeContribution(fundId: string, request: FundContributionRequest): Observable<FundContributionExecution> {
    return this.http.post<FundContributionExecution>(this.contributionsUrl(fundId, 'execute'), request);
  }

  /** A legacy occurrence: records how much of the existing reserve it already was; no new allocation. */
  reconcileContribution(fundId: string, request: FundContributionRequest): Observable<FundContributionExecution> {
    return this.http.post<FundContributionExecution>(this.contributionsUrl(fundId, 'reconcile'), request);
  }

  /** Explicitly cancels the unexecuted remainder of a partially executed occurrence. */
  cancelContributionRemainder(fundId: string, request: FundContributionRequest): Observable<FundContributionExecution> {
    return this.http.post<FundContributionExecution>(this.contributionsUrl(fundId, 'cancel-remainder'), request);
  }

  restoreContributionRemainder(fundId: string, request: FundContributionRequest): Observable<FundContributionExecution> {
    return this.http.post<FundContributionExecution>(this.contributionsUrl(fundId, 'restore-remainder'), request);
  }

  private contributionsUrl(fundId: string, action: string): string {
    return `${this.baseUrl}/${encodeURIComponent(fundId)}/contributions/${action}`;
  }

  private reservePlansUrl(fundId: string): string {
    return `${this.baseUrl}/${encodeURIComponent(fundId)}/reserve-plans`;
  }
}
