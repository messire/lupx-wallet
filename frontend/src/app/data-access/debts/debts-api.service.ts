import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { CursorPageOptions, toCursorParams } from '../../shared/pagination/cursor-page';
import {
  Creditor,
  CreditorPage,
  Loan,
  LoanCreateRequest,
  LoanPage,
  LoanScheduleAmountChangeRequest,
  LoanScheduleChangePreview,
  LoanScheduleGenerateRequest,
  LoanSchedulePreview,
  LoanScheduleReplaceRequest,
  LoanScheduleTerms,
  LoanUpdateRequest,
  PaymentCreateRequest,
} from './debts-api.models';

export interface ObligationListFilters extends CursorPageOptions {
  creditorId?: string;
}

/**
 * HTTP client of the Debts module (docs/api/openapi.yaml, tags Creditors, Loans; ADR-0010 §3): the creditor dictionary
 * of loans and loans with a schedule and payments. A payment creates a regular expense operation on the server — the
 * client never creates it separately. Debts are funds since ADR-0010 В13 (`/debts` is gone; see FundsApiService).
 */
@Injectable({ providedIn: 'root' })
export class DebtsApiService {
  private readonly baseUrl = environment.apiBaseUrl;

  constructor(private readonly http: HttpClient) {}

  listCreditors(options: { includeInactive?: boolean } & CursorPageOptions = {}): Observable<CreditorPage> {
    let params = toCursorParams(options);
    if (options.includeInactive) {
      params = params.set('includeInactive', 'true');
    }
    return this.http.get<CreditorPage>(`${this.baseUrl}/creditors`, { params });
  }

  createCreditor(name: string): Observable<Creditor> {
    return this.http.post<Creditor>(`${this.baseUrl}/creditors`, { name });
  }

  renameCreditor(id: string, name: string): Observable<Creditor> {
    return this.http.patch<Creditor>(`${this.baseUrl}/creditors/${id}`, { name });
  }

  deactivateCreditor(id: string): Observable<Creditor> {
    return this.http.post<Creditor>(`${this.baseUrl}/creditors/${id}/deactivate`, {});
  }

  /** 409 while a loan uses the creditor (ADR-0002 §4) — deactivate instead. */
  deleteCreditor(id: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/creditors/${id}`);
  }

  listLoans(filters: ObligationListFilters = {}): Observable<LoanPage> {
    return this.http.get<LoanPage>(`${this.baseUrl}/loans`, { params: this.obligationParams(filters) });
  }

  getLoan(id: string): Observable<Loan> {
    return this.http.get<Loan>(`${this.baseUrl}/loans/${id}`);
  }

  createLoan(request: LoanCreateRequest): Observable<Loan> {
    return this.http.post<Loan>(`${this.baseUrl}/loans`, request);
  }

  updateLoan(id: string, request: LoanUpdateRequest): Observable<Loan> {
    return this.http.patch<Loan>(`${this.baseUrl}/loans/${id}`, request);
  }

  deleteLoan(id: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/loans/${id}`);
  }

  cancelLoan(id: string): Observable<Loan> {
    return this.http.post<Loan>(`${this.baseUrl}/loans/${id}/cancel`, {});
  }

  /** The schedule of new terms with its total and derived term — the same server rules as creation (ADR-0026 §2). */
  previewSchedule(terms: LoanScheduleTerms): Observable<LoanSchedulePreview> {
    return this.http.post<LoanSchedulePreview>(`${this.baseUrl}/loans/schedule-preview`, terms);
  }

  /** «Change the payment amount» of the item at `position` (Single) or of it and every following open item. */
  changeScheduleAmount(id: string, position: number, request: LoanScheduleAmountChangeRequest): Observable<Loan> {
    return this.http.patch<Loan>(`${this.baseUrl}/loans/${id}/schedule/${position}/amount`, request);
  }

  previewScheduleAmountChange(id: string, position: number, request: LoanScheduleAmountChangeRequest): Observable<LoanScheduleChangePreview> {
    return this.http.post<LoanScheduleChangePreview>(`${this.baseUrl}/loans/${id}/schedule/${position}/amount/preview`, request);
  }

  /** Explicit structure edit: items with a position are kept items, without — new ones; paid parts are protected. */
  replaceSchedule(id: string, request: LoanScheduleReplaceRequest): Observable<Loan> {
    return this.http.put<Loan>(`${this.baseUrl}/loans/${id}/schedule`, request);
  }

  previewReplaceSchedule(id: string, request: LoanScheduleReplaceRequest): Observable<LoanScheduleChangePreview> {
    return this.http.post<LoanScheduleChangePreview>(`${this.baseUrl}/loans/${id}/schedule/preview`, request);
  }

  /** «Fill the schedule» of a legacy loan with an empty schedule. */
  generateSchedule(id: string, request: LoanScheduleGenerateRequest): Observable<Loan> {
    return this.http.post<Loan>(`${this.baseUrl}/loans/${id}/schedule/generate`, request);
  }

  previewFillSchedule(id: string, terms: LoanScheduleTerms): Observable<LoanScheduleChangePreview> {
    return this.http.post<LoanScheduleChangePreview>(`${this.baseUrl}/loans/${id}/schedule/generate/preview`, terms);
  }

  recordLoanPayment(id: string, request: PaymentCreateRequest): Observable<Loan> {
    return this.http.post<Loan>(`${this.baseUrl}/loans/${id}/payments`, request);
  }

  private obligationParams(filters: ObligationListFilters): HttpParams {
    let params = toCursorParams(filters);
    if (filters.creditorId) {
      params = params.set('creditorId', filters.creditorId);
    }
    return params;
  }
}
