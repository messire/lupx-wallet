import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { ReportingApiService } from './reporting-api.service';
import { decemberFinancialPlan } from './financial-plan.testing';
import { FinancialPlan } from './financial-plan.models';

const base = `${environment.apiBaseUrl}/reporting`;

describe('ReportingApiService', () => {
  let service: ReportingApiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [HttpClientTestingModule] });
    service = TestBed.inject(ReportingApiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  it('getTotalAmount sends date only for a historical total', () => {
    service.getTotalAmount().subscribe();
    const current = httpMock.expectOne((req) => req.url === `${base}/total-amount`);
    expect(current.request.params.has('date')).toBe(false);
    current.flush({});

    service.getTotalAmount('2026-05-01').subscribe();
    const historical = httpMock.expectOne((req) => req.url === `${base}/total-amount`);
    expect(historical.request.params.get('date')).toBe('2026-05-01');
    historical.flush({});
  });

  it('getFreeFunds and getDebtsSummary read their reports', () => {
    service.getFreeFunds().subscribe();
    expect(httpMock.expectOne(`${base}/free-funds`).request.method).toBe('GET');

    service.getDebtsSummary().subscribe();
    expect(httpMock.expectOne(`${base}/debts-summary`).request.method).toBe('GET');

    httpMock.match(() => true).forEach((req) => req.flush({}));
  });

  it('getDailyFinance reads the main page model without parameters (R2)', () => {
    service.getDailyFinance().subscribe();
    const request = httpMock.expectOne(`${base}/daily-finance`);
    expect(request.request.method).toBe('GET');
    expect(request.request.params.keys()).toEqual([]);
    request.flush({});
  });

  it('getDailyFinance passes the calculation currency of the card (#138)', () => {
    service.getDailyFinance('eur-id').subscribe();
    const request = httpMock.expectOne((req) => req.url === `${base}/daily-finance`);
    expect(request.request.params.get('currencyId')).toBe('eur-id');
    request.flush({});
  });

  it('getUpcomingPayments passes days (30 by default)', () => {
    service.getUpcomingPayments().subscribe();
    const byDefault = httpMock.expectOne((req) => req.url === `${base}/upcoming-payments`);
    expect(byDefault.request.params.get('days')).toBe('30');
    byDefault.flush({});

    service.getUpcomingPayments(7).subscribe();
    expect(httpMock.expectOne((req) => req.url === `${base}/upcoming-payments`).request.params.get('days')).toBe('7');
    httpMock.match(() => true).forEach((req) => req.flush({}));
  });

  it('getCashFlowForecast passes the horizon in months', () => {
    service.getCashFlowForecast(12).subscribe();
    const req = httpMock.expectOne((r) => r.url === `${base}/cash-flow-forecast`);
    expect(req.request.params.get('months')).toBe('12');
    req.flush({});
  });

  it('getFinancialPlan without params sends no query (server defaults)', () => {
    let plan: FinancialPlan | undefined;
    service.getFinancialPlan().subscribe((value) => (plan = value));
    const req = httpMock.expectOne((r) => r.url === `${base}/financial-plan`);
    expect(req.request.method).toBe('GET');
    expect(req.request.params.keys()).toEqual([]);
    req.flush(decemberFinancialPlan());
    // Amounts stay strings exactly as the contract sends them (ADR-0005, ADR-0011 п. 9).
    expect(plan?.totals.schedule.activeIncome).toEqual({ amount: '4000', currencyId: plan?.currencyId });
    expect(plan?.totals.schedule.activeExpense.amount).toBe('1815');
    expect(plan?.totals.schedule.netPlannedFlow.amount).toBe('2185');
  });

  it('getFinancialPlan passes the period, currency and repeated walletIds for scope=Wallets', () => {
    service
      .getFinancialPlan({ from: '2026-12-01', to: '2027-02-28', currencyId: 'c-1', scope: 'Wallets', walletIds: ['w-1', 'w-2'] })
      .subscribe();
    const req = httpMock.expectOne((r) => r.url === `${base}/financial-plan`);
    expect(req.request.params.get('from')).toBe('2026-12-01');
    expect(req.request.params.get('to')).toBe('2027-02-28');
    expect(req.request.params.get('currencyId')).toBe('c-1');
    expect(req.request.params.get('scope')).toBe('Wallets');
    expect(req.request.params.getAll('walletIds')).toEqual(['w-1', 'w-2']);
    req.flush(decemberFinancialPlan());
  });

  it('getFinancialPlan drops walletIds for another scope and a half-open period', () => {
    service.getFinancialPlan({ from: '2026-12-01', scope: 'AllWallets', walletIds: ['w-1'] }).subscribe();
    const req = httpMock.expectOne((r) => r.url === `${base}/financial-plan`);
    expect(req.request.params.has('walletIds')).toBe(false);
    expect(req.request.params.has('from')).toBe(false);
    expect(req.request.params.get('scope')).toBe('AllWallets');
    req.flush(decemberFinancialPlan());
  });

  it('propagates 404 when there is no primary wallet', () => {
    let status: number | undefined;
    service.getFreeFunds().subscribe({ error: (error) => (status = error.status) });
    httpMock.expectOne(`${base}/free-funds`).flush(null, { status: 404, statusText: 'Not Found' });
    expect(status).toBe(404);
  });
});
