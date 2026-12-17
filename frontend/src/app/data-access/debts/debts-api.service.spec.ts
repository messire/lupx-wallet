import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { DebtsApiService } from './debts-api.service';

const base = environment.apiBaseUrl;

describe('DebtsApiService', () => {
  let service: DebtsApiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [HttpClientTestingModule] });
    service = TestBed.inject(DebtsApiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  it('listCreditors sends includeInactive only when requested', () => {
    service.listCreditors().subscribe();
    const plain = httpMock.expectOne((req) => req.url === `${base}/creditors`);
    expect(plain.request.params.has('includeInactive')).toBe(false);
    plain.flush({ items: [], nextCursor: null });

    service.listCreditors({ includeInactive: true }).subscribe();
    const withInactive = httpMock.expectOne((req) => req.url === `${base}/creditors`);
    expect(withInactive.request.params.get('includeInactive')).toBe('true');
    withInactive.flush({ items: [], nextCursor: null });
  });

  it('listLoans passes the creditor filter as a query parameter', () => {
    service.listLoans({ creditorId: 'cr-1' }).subscribe();
    const req = httpMock.expectOne((r) => r.url === `${base}/loans`);
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('creditorId')).toBe('cr-1');
    req.flush({ items: [], nextCursor: null });
  });

  it('cancelLoan posts an empty body to /loans/{id}/cancel', () => {
    service.cancelLoan('l-1').subscribe();
    const req = httpMock.expectOne(`${base}/loans/l-1/cancel`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({});
    req.flush({});
  });

  it('replaceSchedule sends PUT and generateSchedule sends POST to the loan schedule', () => {
    service.replaceSchedule('l-1', { items: [] } as never).subscribe();
    const put = httpMock.expectOne(`${base}/loans/l-1/schedule`);
    expect(put.request.method).toBe('PUT');
    put.flush({});

    const generate = { monthlyPaymentAmount: '300', firstPaymentDate: '2026-12-01', numberOfPayments: 3, expectedRevision: 'r', acceptLegacyReconciliation: true };
    service.generateSchedule('l-1', generate as never).subscribe();
    const post = httpMock.expectOne(`${base}/loans/l-1/schedule/generate`);
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual(generate);
    post.flush({});
  });

  it('changeScheduleAmount targets the item by position with PATCH; its preview is a POST with the same body', () => {
    const body = { amount: '300', scope: 'ThisAndFollowing' as const, expectedRevision: 'rev-1' };
    service.changeScheduleAmount('l-1', 4, body).subscribe();
    const patch = httpMock.expectOne(`${base}/loans/l-1/schedule/4/amount`);
    expect(patch.request.method).toBe('PATCH');
    expect(patch.request.body).toEqual(body);
    patch.flush({});

    service.previewScheduleAmountChange('l-1', 4, { amount: '300', scope: 'ThisAndFollowing' }).subscribe();
    const preview = httpMock.expectOne(`${base}/loans/l-1/schedule/4/amount/preview`);
    expect(preview.request.method).toBe('POST');
    preview.flush({});
  });

  it('previewSchedule posts the terms; previews of a structure edit and of a fill go to their own routes', () => {
    const terms = { monthlyPaymentAmount: '500', firstPaymentDate: '2027-01-15', numberOfPayments: 12 };
    service.previewSchedule(terms).subscribe();
    const req = httpMock.expectOne(`${base}/loans/schedule-preview`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(terms);
    req.flush({});

    service.previewReplaceSchedule('l-1', { items: [] }).subscribe();
    httpMock.expectOne(`${base}/loans/l-1/schedule/preview`).flush({});
    service.previewFillSchedule('l-1', terms).subscribe();
    httpMock.expectOne(`${base}/loans/l-1/schedule/generate/preview`).flush({});
  });

  it('recordLoanPayment posts to /loans/{id}/payments', () => {
    service.recordLoanPayment('l-1', { amount: '1.00' } as never).subscribe();
    const req = httpMock.expectOne(`${base}/loans/l-1/payments`);
    expect(req.request.method).toBe('POST');
    req.flush({});
  });

  it('deleteCreditor propagates 409 (creditor in use)', () => {
    let status: number | undefined;
    service.deleteCreditor('cr-1').subscribe({ error: (error) => (status = error.status) });
    httpMock
      .expectOne(`${base}/creditors/cr-1`)
      .flush({ title: 'Conflict', status: 409 }, { status: 409, statusText: 'Conflict' });
    expect(status).toBe(409);
  });
});
