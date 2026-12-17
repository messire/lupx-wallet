import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { NonNullableFormBuilder } from '@angular/forms';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { environment } from '../../../../../environments/environment';
import { LoanScheduleTermsComponent, createLoanTermsGroup } from './loan-schedule-terms.component';

const api = environment.apiBaseUrl;

/** #121 (ADR-0026 §2): exactly one term variant; the total, count and last date come from the server preview. */
describe('LoanScheduleTermsComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({ imports: [LoanScheduleTermsComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });

  function render() {
    const group = createLoanTermsGroup(TestBed.inject(NonNullableFormBuilder), { firstPaymentDate: '2027-01-31' });
    const fixture = TestBed.createComponent(LoanScheduleTermsComponent);
    fixture.componentRef.setInput('group', group);
    fixture.componentRef.setInput('currencyCode', 'USD');
    fixture.detectChanges();
    return { fixture, group };
  }

  it('shows the server total, count and last date for the last-date variant; only that variant is sent', () => {
    const { fixture, group } = render();
    group.patchValue({ monthlyPaymentAmount: '500', termMode: 'last', lastPaymentDate: '2027-04-15' });
    vi.advanceTimersByTime(300);
    const request = http.expectOne((r) => r.method === 'POST' && r.url === `${api}/loans/schedule-preview`);
    expect(request.request.body).toEqual({ monthlyPaymentAmount: '500', firstPaymentDate: '2027-01-31', lastPaymentDate: '2027-04-15' });
    request.flush({ items: [], numberOfPayments: 4, firstPaymentDate: '2027-01-31', lastPaymentDate: '2027-04-15', totalAmount: '2000' });
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).querySelector('[data-testid="loan-terms-preview"]')?.textContent ?? '';
    expect(text).toContain('Платежей');
    expect(text).toContain('4');
    expect(text).toMatch(/2\s000/);
  });

  it('the inactive variant does not block the form; an invalid count sends no preview', () => {
    const { group } = render();
    group.patchValue({ monthlyPaymentAmount: '500', termMode: 'count', numberOfPayments: '601', lastPaymentDate: '' });
    vi.advanceTimersByTime(300);
    http.expectNone((r) => r.url.endsWith('/schedule-preview'));
    expect(group.controls.lastPaymentDate.valid).toBe(true);
    expect(group.controls.numberOfPayments.valid).toBe(false);

    group.controls.numberOfPayments.setValue('12');
    vi.advanceTimersByTime(300);
    http.expectOne((r) => r.url.endsWith('/schedule-preview')).flush({ items: [], numberOfPayments: 12, firstPaymentDate: '2027-01-31', lastPaymentDate: '2027-12-31', totalAmount: '6000' });
  });

  it('shows how many past items will be executed and the remaining after creation (ADR-0026 §10); not in «fill the schedule»', () => {
    const { fixture, group } = render();
    group.patchValue({ monthlyPaymentAmount: '500', termMode: 'count', numberOfPayments: '12' });
    vi.advanceTimersByTime(300);
    const preview = {
      items: [], numberOfPayments: 12, firstPaymentDate: '2027-01-31', lastPaymentDate: '2027-12-31', totalAmount: '6000',
      executedCount: 3, executedAmount: '1500', remainingAmount: '4500',
    };
    http.expectOne((r) => r.url.endsWith('/schedule-preview')).flush(preview);
    fixture.detectChanges();
    const executed = (fixture.nativeElement as HTMLElement).querySelector('[data-testid="loan-terms-executed"]')?.textContent ?? '';
    expect(executed).toContain('Исполнено платежей');
    expect(executed).toContain('3');
    expect(executed).toMatch(/4\s500/);

    fixture.componentRef.setInput('forCreation', false);
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).querySelector('[data-testid="loan-terms-executed"]')).toBeNull();
  });

  it('without a currency the money rows of the preview are not shown (no amount without its code)', () => {
    const { fixture, group } = render();
    fixture.componentRef.setInput('currencyCode', '');
    group.patchValue({ monthlyPaymentAmount: '500', termMode: 'count', numberOfPayments: '12' });
    vi.advanceTimersByTime(300);
    http.expectOne((r) => r.url.endsWith('/schedule-preview')).flush({ items: [], numberOfPayments: 12, firstPaymentDate: '2027-01-31', lastPaymentDate: '2027-12-31', totalAmount: '6000', executedCount: 0, executedAmount: '0', remainingAmount: '6000' });
    fixture.detectChanges();
    const text = (fixture.nativeElement as HTMLElement).querySelector('[data-testid="loan-terms-preview"]')?.textContent ?? '';
    expect(text).toContain('Платежей');
    expect(text).not.toContain('К выплате');
  });
});
