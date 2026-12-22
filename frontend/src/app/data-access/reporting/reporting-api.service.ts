import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  CashFlowForecast,
  DebtsSummaryReport,
  ForecastHorizon,
  FreeFunds,
  TotalAmount,
  UpcomingPayments,
} from './reporting-api.models';
import { FinancialPlan, FinancialPlanParams } from './financial-plan.models';
import { DailyFinance } from './daily-finance.models';
import { FundContributions } from './fund-contributions.models';

/**
 * HTTP client of the Reporting module (docs/api/openapi.yaml, tag Reporting; ADR-0010 §7). Every report is computed
 * on request in the primary wallet currency with the latest known rates; without a primary wallet the server
 * answers 404.
 */
@Injectable({ providedIn: 'root' })
export class ReportingApiService {
  private readonly baseUrl = `${environment.apiBaseUrl}/reporting`;

  constructor(private readonly http: HttpClient) {}

  /** Without `date` — the current total (= free funds, В9, UC-19); with `date` — a historical one (UC-21). */
  getTotalAmount(date?: string): Observable<TotalAmount> {
    let params = new HttpParams();
    if (date) {
      params = params.set('date', date);
    }
    return this.http.get<TotalAmount>(`${this.baseUrl}/total-amount`, { params });
  }

  /** The main page (ADR-0020 §3, R2): balances, spending, month-end amounts and the daily limit; 404 without a primary wallet. */
  getDailyFinance(currencyId?: string): Observable<DailyFinance> {
    // #138: another calculation currency for the card «Финансовое положение»; without it — the report currency.
    const params = currencyId ? new HttpParams().set('currencyId', currencyId) : undefined;
    return this.http.get<DailyFinance>(`${this.baseUrl}/daily-finance`, { params });
  }

  /** R3: open fund contributions of the shared projection from the business date to `to` (default: end of month + 2). */
  getFundContributions(options: { fundId?: string; to?: string } = {}): Observable<FundContributions> {
    let params = new HttpParams();
    if (options.fundId) {
      params = params.set('fundId', options.fundId);
    }
    if (options.to) {
      params = params.set('to', options.to);
    }
    return this.http.get<FundContributions>(`${this.baseUrl}/fund-contributions`, { params });
  }

  getFreeFunds(): Observable<FreeFunds> {
    return this.http.get<FreeFunds>(`${this.baseUrl}/free-funds`);
  }

  /** Planned expenses and unpaid loan schedule items up to today + `days` (1…366), overdue ones included. */
  getUpcomingPayments(days = 30): Observable<UpcomingPayments> {
    return this.http.get<UpcomingPayments>(`${this.baseUrl}/upcoming-payments`, {
      params: new HttpParams().set('days', days),
    });
  }

  getDebtsSummary(): Observable<DebtsSummaryReport> {
    return this.http.get<DebtsSummaryReport>(`${this.baseUrl}/debts-summary`);
  }

  getCashFlowForecast(months: ForecastHorizon = 3): Observable<CashFlowForecast> {
    return this.http.get<CashFlowForecast>(`${this.baseUrl}/cash-flow-forecast`, {
      params: new HttpParams().set('months', months),
    });
  }

  /**
   * Financial plan of a period — schedule, actual cash flow and balance forecast (issue #58, ADR-0017). Omitted
   * params take the server defaults (current month, primary wallet currency, IncludedInTotal). `walletIds` is sent as
   * a repeated parameter and only with `scope = 'Wallets'`.
   */
  getFinancialPlan(params: FinancialPlanParams = {}): Observable<FinancialPlan> {
    let query = new HttpParams();
    if (params.from && params.to) {
      query = query.set('from', params.from).set('to', params.to);
    }
    if (params.currencyId) {
      query = query.set('currencyId', params.currencyId);
    }
    if (params.scope) {
      query = query.set('scope', params.scope);
    }
    if (params.scope === 'Wallets') {
      for (const walletId of params.walletIds ?? []) {
        query = query.append('walletIds', walletId);
      }
    }
    return this.http.get<FinancialPlan>(`${this.baseUrl}/financial-plan`, { params: query });
  }
}
