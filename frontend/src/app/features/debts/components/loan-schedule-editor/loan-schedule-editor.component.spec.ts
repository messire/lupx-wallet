import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { environment } from '../../../../../environments/environment';
import { Loan, LoanScheduleChangePreview, LoanScheduleItem } from '../../../../data-access/debts/debts-api.models';
import { LoanScheduleEditorComponent } from './loan-schedule-editor.component';

const api = environment.apiBaseUrl;
const money = (amount: string) => ({ amount, currencyId: 'usd', currencyCode: 'USD' });

function item(position: number, dueDate: string, amount: string, paid: string, status: LoanScheduleItem['status']): LoanScheduleItem {
  return { position, dueDate, amount: money(amount), paidAmount: money(paid), outstandingAmount: money(amount), status, canChangeAmount: status !== 'Paid', changeAmountUnavailableReason: status === 'Paid' ? 'ItemPaid' : null, isExecuted: false };
}

const totals = (total: string, remaining: string) => ({ amountToRepay: money(total), scheduledAmount: money(total), paidAmount: money('450'), remainingAmount: money(remaining), executedAmount: money('0') });

function preview(extra: Partial<LoanScheduleChangePreview> = {}): LoanScheduleChangePreview {
  return {
    loanId: 'l-1', kind: 'Structure', scheduleRevision: 'rev-1', isLegacy: false, legacyKind: null, requiresLegacyReconciliation: false,
    affectedCount: 1, excludedPaidCount: 0, before: totals('1300', '850'), after: totals('1100', '650'),
    rows: [{ position: 2, oldDueDate: '2027-03-31', oldAmount: money('500'), newDueDate: '2027-04-15', newAmount: money('300'), paidAmount: money('0'), status: 'Expected', affected: true, isExecuted: false }],
    ...extra,
  };
}

/** #121 (ADR-0026 §5): the explicit structure edit — positions kept, paid parts protected, server preview before the write. */
describe('LoanScheduleEditorComponent', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<LoanScheduleEditorComponent>;
  let component: LoanScheduleEditorComponent;
  let saved: Loan[];

  function open(loan: Partial<Loan>): void {
    fixture = TestBed.createComponent(LoanScheduleEditorComponent);
    fixture.componentRef.setInput('loan', { id: 'l-1', currencyId: 'usd', status: 'Active', scheduleRevision: 'rev-1', isLegacy: false, legacyKind: null, schedule: [], ...loan });
    fixture.componentRef.setInput('currencyCode', 'USD');
    component = fixture.componentInstance;
    saved = [];
    component.saved.subscribe((value) => saved.push(value));
    fixture.detectChanges();
  }

  const schedule = [item(0, '2027-01-31', '300', '300', 'Paid'), item(1, '2027-02-28', '500', '150', 'Partial'), item(2, '2027-03-31', '500', '0', 'Expected')];

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({ imports: [LoanScheduleEditorComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });

  it('a paid row is read-only, a partial row keeps its date; no generate-from-total', () => {
    open({ schedule });
    const [paid, partial, open3] = component.rows.controls;
    expect(paid.controls.dueDate.disabled && paid.controls.amount.disabled).toBe(true);
    expect(partial.controls.dueDate.disabled).toBe(true);
    expect(partial.controls.amount.enabled).toBe(true);
    expect(open3.controls.dueDate.enabled && open3.controls.amount.enabled).toBe(true);
    expect((fixture.nativeElement as HTMLElement).textContent).not.toContain('Сгенерировать');
  });

  it('an executed row (paidAmount 0) is protected like a paid one: date and amount locked, no «Удалить» (R3, ADR-0026 §10)', () => {
    const executed: LoanScheduleItem = { ...item(0, '2026-10-31', '500', '0', 'Paid'), isExecuted: true, changeAmountUnavailableReason: 'ItemExecuted' };
    open({ schedule: [executed, item(1, '2027-02-28', '500', '0', 'Expected')] });
    const [row, open2] = component.rows.controls;
    expect(row.controls.dueDate.disabled && row.controls.amount.disabled).toBe(true);
    expect(open2.controls.dueDate.enabled).toBe(true);
    const element = fixture.nativeElement as HTMLElement;
    const rows = Array.from(element.querySelectorAll('li.schedule-row')) as HTMLElement[];
    expect(rows[0].querySelector('[data-testid="schedule-row-executed"]')?.textContent).toContain('Исполнен');
    expect(rows[0].textContent).not.toContain('Удалить');
    expect(rows[1].textContent).toContain('Удалить');
  });

  it('previews the change with positions, then writes with the previewed revision', () => {
    open({ schedule });
    component.rows.at(2).patchValue({ dueDate: '2027-04-15', amount: '300' });
    component.addRow();
    component.rows.at(3).patchValue({ dueDate: '2027-05-15', amount: '100' });
    component.review();
    const previewRequest = http.expectOne((r) => r.method === 'POST' && r.url === `${api}/loans/l-1/schedule/preview`);
    expect(previewRequest.request.body).toEqual({
      items: [
        { position: 0, dueDate: '2027-01-31', amount: '300' },
        { position: 1, dueDate: '2027-02-28', amount: '500' },
        { position: 2, dueDate: '2027-04-15', amount: '300' },
        { position: null, dueDate: '2027-05-15', amount: '100' },
      ],
    });
    previewRequest.flush(preview({ scheduleRevision: 'rev-7' }));
    fixture.detectChanges();
    expect(component.step()).toBe('confirm');
    expect(component.canConfirm()).toBe(true);

    component.confirm();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === `${api}/loans/l-1/schedule`);
    expect(put.request.body).toMatchObject({ expectedRevision: 'rev-7', acceptLegacyReconciliation: false });
    put.flush({ id: 'l-1' });
    expect(saved.length).toBe(1);
  });

  it('a legacy loan needs the explicit acceptance before the write', () => {
    open({ schedule, isLegacy: true, legacyKind: 'Mismatch' });
    component.review();
    http.expectOne((r) => r.url === `${api}/loans/l-1/schedule/preview`).flush(preview({ isLegacy: true, legacyKind: 'Mismatch', requiresLegacyReconciliation: true }));
    expect(component.canConfirm()).toBe(false);
    component.acceptLegacy.setValue(true);
    expect(component.canConfirm()).toBe(true);
    component.confirm();
    expect(http.expectOne((r) => r.method === 'PUT').request.body).toMatchObject({ acceptLegacyReconciliation: true });
  });

  it('an empty legacy schedule is filled from the terms: preview with FIFO of the facts, then generate', () => {
    open({ schedule: [], isLegacy: true, legacyKind: 'EmptySchedule' });
    expect(component.fillMode()).toBe(true);
    component.termsForm.patchValue({ monthlyPaymentAmount: '300', firstPaymentDate: '2026-10-01', numberOfPayments: '3' });
    vi.advanceTimersByTime(300);
    http.expectOne((r) => r.url === `${api}/loans/schedule-preview`).flush({ items: [], numberOfPayments: 3, firstPaymentDate: '2026-10-01', lastPaymentDate: '2026-12-01', totalAmount: '900' });

    component.review();
    const fill = http.expectOne((r) => r.method === 'POST' && r.url === `${api}/loans/l-1/schedule/generate/preview`);
    expect(fill.request.body).toEqual({ monthlyPaymentAmount: '300', firstPaymentDate: '2026-10-01', numberOfPayments: 3 });
    fill.flush(preview({ kind: 'Fill', isLegacy: true, legacyKind: 'EmptySchedule', requiresLegacyReconciliation: true }));
    component.acceptLegacy.setValue(true);
    component.confirm();
    const write = http.expectOne((r) => r.method === 'POST' && r.url === `${api}/loans/l-1/schedule/generate`);
    expect(write.request.body).toEqual({ monthlyPaymentAmount: '300', firstPaymentDate: '2026-10-01', numberOfPayments: 3, expectedRevision: 'rev-1', acceptLegacyReconciliation: true });
    write.flush({ id: 'l-1' });
  });

  it('«Отмена» before the confirmation writes nothing', () => {
    open({ schedule });
    let cancelled = 0;
    component.cancel.subscribe(() => cancelled++);
    component.rows.at(2).patchValue({ amount: '100' });
    component.cancel.emit();
    expect(cancelled).toBe(1);
    http.expectNone((r) => r.method === 'PUT');
  });
});
