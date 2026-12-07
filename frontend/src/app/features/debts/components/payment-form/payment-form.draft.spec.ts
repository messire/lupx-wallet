import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { FormDraftService } from '@shared/forms/form-draft';
import { OperationsApiService } from '../../../../data-access/operations/operations-api.service';
import { PAYMENT_FORM_DRAFT_KEY, PaymentFormComponent } from './payment-form.component';

/** «Открыть справочник» from a loan payment keeps the values and reopens the loan's payment form (issue #65 §6). */
describe('PaymentFormComponent — draft across the reference editor', () => {
  async function create(options: { loanId?: string | null; restoreDraft?: boolean } = {}) {
    await TestBed.configureTestingModule({
      imports: [PaymentFormComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: OperationsApiService, useValue: { proposeExpenseSplit: () => of(null) } }],
    }).compileComponents();
    const fixture = TestBed.createComponent(PaymentFormComponent);
    fixture.componentRef.setInput('wallets', [{ id: 'w-1', name: 'Карта', currencyId: 'c-rub', accountingStartDate: '2026-03-01' }]);
    fixture.componentRef.setInput('operationTypes', []);
    fixture.componentRef.setInput('remainingAmount', '1000.00');
    fixture.componentRef.setInput('currencyId', 'c-rub');
    fixture.componentRef.setInput('loanId', options.loanId ?? null);
    fixture.componentRef.setInput('restoreDraft', options.restoreDraft ?? false);
    fixture.detectChanges();
    return fixture;
  }

  afterEach(() => sessionStorage.clear());

  it('saves the values and returns to `loanId=&action=pay`', async () => {
    const fixture = await create({ loanId: 'loan-1' });
    vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture.componentInstance.form.patchValue({ amount: '150' });
    fixture.componentInstance.openTypesEditor('Expense');

    const draft = TestBed.inject(FormDraftService).peek<Record<string, unknown>>(PAYMENT_FORM_DRAFT_KEY);
    expect(draft?.value).toMatchObject({ walletId: 'w-1', amount: '150' });
    expect(draft?.returnUrl).toBe('/?loanId=loan-1&action=pay&draft=loan-payment');
  });

  it('reopened with the draft: the saved values come back, once', async () => {
    const saved = await create({ loanId: 'loan-1' });
    const value = { ...saved.componentInstance.form.getRawValue(), operationTypeId: 'ot-x', amount: '42' };
    TestBed.resetTestingModule();
    new FormDraftService().save(PAYMENT_FORM_DRAFT_KEY, value, '/obligations/loans');
    const fixture = await create({ loanId: 'loan-1', restoreDraft: true });
    expect(fixture.componentInstance.form.getRawValue()).toMatchObject({ operationTypeId: 'ot-x', amount: '42' });
    expect(new FormDraftService().peek(PAYMENT_FORM_DRAFT_KEY)).toBeNull();
  });
});
