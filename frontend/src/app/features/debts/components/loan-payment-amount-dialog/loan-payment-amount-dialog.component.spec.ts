import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { environment } from '../../../../../environments/environment';
import {
  Loan,
  LoanScheduleChangePreview,
  LoanScheduleItem,
  SCHEDULE_REVISION_CONFLICT_TYPE,
} from '../../../../data-access/debts/debts-api.models';
import { LoanPaymentAmountDialogComponent } from './loan-payment-amount-dialog.component';

const api = environment.apiBaseUrl;
const money = (amount: string) => ({ amount, currencyId: 'usd', currencyCode: 'USD' });

function item(position: number, dueDate: string, amount: string, paid = '0', canChange = true): LoanScheduleItem {
  return {
    position,
    dueDate,
    amount: money(amount),
    paidAmount: money(paid),
    outstandingAmount: money(amount),
    status: paid === amount ? 'Paid' : paid === '0' ? 'Expected' : 'Partial',
    canChangeAmount: canChange,
    changeAmountUnavailableReason: canChange ? null : 'ItemPaid',
    isExecuted: false,
  };
}

function loanWith(schedule: LoanScheduleItem[], extra: Partial<Loan> = {}): Loan {
  return { id: 'l-1', currencyId: 'usd', status: 'Active', schedule, scheduleRevision: 'rev-1', isLegacy: false, legacyKind: null, ...extra } as Loan;
}

function previewOf(extra: Partial<LoanScheduleChangePreview> = {}): LoanScheduleChangePreview {
  return {
    loanId: 'l-1',
    kind: 'Amount',
    scheduleRevision: 'rev-1',
    isLegacy: false,
    legacyKind: null,
    requiresLegacyReconciliation: false,
    affectedCount: 1,
    excludedPaidCount: 0,
    before: { amountToRepay: money('3000'), scheduledAmount: money('3000'), paidAmount: money('1000'), remainingAmount: money('2000'), executedAmount: money('0') },
    after: { amountToRepay: money('2600'), scheduledAmount: money('2600'), paidAmount: money('1000'), remainingAmount: money('1600'), executedAmount: money('0') },
    rows: [],
    ...extra,
  };
}

/** #121 §3 acceptance: the shared «Изменить сумму платежа» dialog — position, server preview, confirmations, 409, cancel. */
describe('LoanPaymentAmountDialogComponent', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<LoanPaymentAmountDialogComponent>;
  let component: LoanPaymentAmountDialogComponent;
  let saved: Loan[];
  let cancelled: number;

  function open(loan: Loan, position: number): void {
    fixture = TestBed.createComponent(LoanPaymentAmountDialogComponent);
    fixture.componentRef.setInput('loan', loan);
    fixture.componentRef.setInput('position', position);
    fixture.componentRef.setInput('currencyCode', 'USD');
    component = fixture.componentInstance;
    saved = [];
    cancelled = 0;
    component.saved.subscribe((value) => saved.push(value));
    component.cancel.subscribe(() => cancelled++);
    fixture.detectChanges();
  }

  function flushPreview(position: number, preview: LoanScheduleChangePreview) {
    vi.advanceTimersByTime(300);
    const request = http.expectOne((r) => r.method === 'POST' && r.url === `${api}/loans/l-1/schedule/${position}/amount/preview`);
    request.flush(preview);
    fixture.detectChanges();
    return request.request.body as { amount: string; scope: string };
  }

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({ imports: [LoanPaymentAmountDialogComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });

  it('targets the item by position even with equal dates, prefilled with its amount; Single saves with the previewed revision', () => {
    open(loanWith([item(0, '2027-01-31', '1000'), item(1, '2027-02-28', '1000'), item(2, '2027-02-28', '700')]), 2);
    expect(component.form.controls.amount.value).toBe('700');

    component.form.controls.amount.setValue('600');
    const body = flushPreview(2, previewOf({ scheduleRevision: 'rev-1' }));
    expect(body).toEqual({ amount: '600', scope: 'Single' });
    expect(component.canSave()).toBe(true);

    component.submit();
    const patch = http.expectOne((r) => r.method === 'PATCH' && r.url === `${api}/loans/l-1/schedule/2/amount`);
    expect(patch.request.body).toEqual({ amount: '600', scope: 'Single', expectedRevision: 'rev-1', acceptLegacyReconciliation: false });
    patch.flush(loanWith([], { scheduleRevision: 'rev-2' }));
    expect(saved.length).toBe(1);
  });

  it('the unchanged amount (the server counts 0 changing payments) cannot be saved (R-121-3)', () => {
    open(loanWith([item(0, '2027-01-31', '500')]), 0);
    expect(component.form.controls.amount.value).toBe('500');
    flushPreview(0, previewOf({ affectedCount: 0 }));
    expect(component.canSave()).toBe(false);
  });

  it('ThisAndFollowing requires the overwrite confirmation; the counts come from the server', () => {
    open(loanWith([item(0, '2027-01-31', '1000', '1000', false), item(1, '2027-02-28', '1000'), item(2, '2027-03-31', '1000')]), 1);
    component.form.patchValue({ amount: '600', scope: 'ThisAndFollowing' });
    flushPreview(1, previewOf({ affectedCount: 2, excludedPaidCount: 1 }));

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Изменится платежей');
    expect(text).toContain('Оплаченные не меняются');
    expect(component.canSave()).toBe(false);

    component.form.controls.confirmOverwrite.setValue(true);
    expect(component.canSave()).toBe(true);
  });

  it('a legacy loan needs the explicit acceptance, sent together with the change', () => {
    open(loanWith([item(0, '2027-01-31', '300', '300', false), item(1, '2027-02-28', '300'), item(2, '2027-03-31', '300')], { isLegacy: true, legacyKind: 'Mismatch' }), 1);
    component.form.patchValue({ amount: '200', scope: 'ThisAndFollowing', confirmOverwrite: true });
    flushPreview(1, previewOf({
      isLegacy: true,
      legacyKind: 'Mismatch',
      requiresLegacyReconciliation: true,
      affectedCount: 2,
      before: { amountToRepay: money('1000'), scheduledAmount: money('900'), paidAmount: money('300'), remainingAmount: money('700'), executedAmount: money('0') },
      after: { amountToRepay: money('700'), scheduledAmount: money('700'), paidAmount: money('300'), remainingAmount: money('400'), executedAmount: money('0') },
    }));
    component.form.controls.confirmOverwrite.setValue(true);
    expect(component.canSave()).toBe(false);

    component.form.controls.acceptLegacy.setValue(true);
    component.submit();
    const patch = http.expectOne((r) => r.method === 'PATCH');
    expect(patch.request.body).toMatchObject({ amount: '200', scope: 'ThisAndFollowing', acceptLegacyReconciliation: true });
    patch.flush(loanWith([]));
  });

  it('a stale revision: 409 → message, the loan is read again, confirmations reset, no automatic retry', () => {
    open(loanWith([item(0, '2027-01-31', '1000'), item(1, '2027-02-28', '1000')]), 0);
    component.form.patchValue({ amount: '600', scope: 'ThisAndFollowing' });
    flushPreview(0, previewOf({ affectedCount: 2 }));
    component.form.controls.confirmOverwrite.setValue(true);
    component.submit();

    http.expectOne((r) => r.method === 'PATCH').flush({ type: SCHEDULE_REVISION_CONFLICT_TYPE, detail: 'conflict' }, { status: 409, statusText: 'Conflict' });
    expect(component.conflictMessage()).not.toBeNull();
    expect(component.form.controls.confirmOverwrite.value).toBe(false);

    http.expectOne((r) => r.method === 'GET' && r.url === `${api}/loans/l-1`).flush(loanWith([item(0, '2027-01-31', '1000', '200'), item(1, '2027-02-28', '1000')], { scheduleRevision: 'rev-2' }));
    expect(component.preview()).toBeNull();
    flushPreview(0, previewOf({ scheduleRevision: 'rev-2', affectedCount: 2 }));
    expect(component.canSave()).toBe(false);
    http.expectNone((r) => r.method === 'PATCH');
  });

  it('a paid item cannot be changed: the reason is shown, nothing is requested', () => {
    open(loanWith([item(0, '2027-01-31', '1000', '1000', false)]), 0);
    vi.advanceTimersByTime(300);
    http.expectNone((r) => r.url.includes('/amount'));
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Платёж уже оплачен');
    expect(component.canSave()).toBe(false);
  });

  it('a server rejection of the preview (an amount below the paid part) blocks the save', () => {
    open(loanWith([item(0, '2027-01-31', '500', '150')]), 0);
    component.form.controls.amount.setValue('100');
    vi.advanceTimersByTime(300);
    http
      .expectOne((r) => r.url === `${api}/loans/l-1/schedule/0/amount/preview`)
      .flush({ detail: 'Сумма меньше уже оплаченной части' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(component.previewError()).toBe('Сумма меньше уже оплаченной части');
    expect(component.canSave()).toBe(false);
  });

  it('«Отмена» sends no write', () => {
    open(loanWith([item(0, '2027-01-31', '1000')]), 0);
    component.form.controls.amount.setValue('600');
    flushPreview(0, previewOf());
    component.cancel.emit();
    expect(cancelled).toBe(1);
    http.expectNone((r) => r.method === 'PATCH');
  });
});
