import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { FormDraftService } from '@shared/forms/form-draft';
import { ExchangeRatesApiService } from '../../../../data-access/exchange-rates/exchange-rates-api.service';
import { OperationsApiService } from '../../../../data-access/operations/operations-api.service';
import { SPENDING_FORM_DRAFT_KEY, SpendingFormComponent } from './spending-form.component';

/** «Открыть справочник» from «Расход в счёт фонда» keeps the values and reopens the fund's form (issue #65 §6). */
describe('SpendingFormComponent — draft across the reference editor', () => {
  async function create(options: { fundId?: string | null; restoreDraft?: boolean } = {}) {
    await TestBed.configureTestingModule({
      imports: [SpendingFormComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ExchangeRatesApiService, useValue: { getRate: () => of(null) } },
        { provide: OperationsApiService, useValue: { proposeExpenseSplit: () => of(null) } },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(SpendingFormComponent);
    fixture.componentRef.setInput('wallets', [{ id: 'w-1', name: 'Карта', accountingStartDate: '2026-03-01', accounts: [] }]);
    fixture.componentRef.setInput('operationTypes', []);
    fixture.componentRef.setInput('remainingAmount', '750.00');
    fixture.componentRef.setInput('fundCurrencyId', 'c-rub');
    fixture.componentRef.setInput('fundId', options.fundId ?? null);
    fixture.componentRef.setInput('restoreDraft', options.restoreDraft ?? false);
    fixture.detectChanges();
    return fixture;
  }

  afterEach(() => sessionStorage.clear());

  it('saves the values and returns to the spending form of the fund', async () => {
    const fixture = await create({ fundId: 'fund-1' });
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture.componentInstance.form.patchValue({ amount: '120' });
    fixture.componentInstance.openTypesEditor('Expense');

    const draft = TestBed.inject(FormDraftService).peek<Record<string, unknown>>(SPENDING_FORM_DRAFT_KEY);
    expect(draft?.value).toMatchObject({ walletId: 'w-1', amount: '120', currencyId: 'c-rub' });
    expect(draft?.returnUrl).toBe('/?spendFundId=fund-1&draft=fund-spending');
    expect(navigate).toHaveBeenCalledWith(['/settings/reference-data'], expect.objectContaining({ queryParams: expect.objectContaining({ returnTo: draft?.returnUrl }) }));
  });

  it('without a fund the editor link is not offered', async () => {
    const fixture = await create();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture.componentInstance.openTypesEditor('Expense');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('reopened with the draft: the saved values come back, once', async () => {
    new FormDraftService().save(SPENDING_FORM_DRAFT_KEY, { walletId: 'w-1', operationTypeId: 'ot-x', currencyId: 'c-rub', amount: '99', manualRate: '', spendingDate: '2026-12-02' }, '/funds');
    const fixture = await create({ fundId: 'fund-1', restoreDraft: true });
    expect(fixture.componentInstance.form.getRawValue()).toMatchObject({ operationTypeId: 'ot-x', amount: '99', spendingDate: '2026-12-02' });
    expect(new FormDraftService().peek(SPENDING_FORM_DRAFT_KEY)).toBeNull();
  });
});
