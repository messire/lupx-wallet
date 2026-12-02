import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { ExchangeRatesApiService } from '../../../../data-access/exchange-rates/exchange-rates-api.service';
import { FundAllocationRequest } from '../../../../data-access/funds/funds-api.models';
import { AllocationAccountOption, AllocationFormComponent } from './allocation-form.component';

const EUR = 'c-eur';
const USD = 'c-usd';

const accounts: AllocationAccountOption[] = [
  { id: 'acc-eur', walletId: 'w-1', label: 'Карта · EUR', currencyId: EUR, currencyCode: 'EUR', available: '500.00' },
  { id: 'acc-usd', walletId: 'w-1', label: 'Карта · USD', currencyId: USD, currencyCode: 'USD', available: '100.00' },
];

describe('AllocationFormComponent', () => {
  let fixture: ComponentFixture<AllocationFormComponent>;
  let component: AllocationFormComponent;
  let getRate: ReturnType<typeof vi.fn>;
  let emitted: FundAllocationRequest | undefined;

  function create(options: AllocationAccountOption[] = accounts, mode: 'reserve' | 'release' = 'reserve'): void {
    fixture = TestBed.createComponent(AllocationFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('accounts', options);
    fixture.componentRef.setInput('mode', mode);
    fixture.componentRef.setInput('fundCurrencyId', EUR);
    fixture.componentRef.setInput('currencyCode', 'EUR');
    emitted = undefined;
    component.save.subscribe((value) => (emitted = value));
    fixture.detectChanges();
  }

  beforeEach(async () => {
    getRate = vi.fn(() => of({ fromCurrencyId: USD, toCurrencyId: EUR, rate: '0.92', ratesAsOfDate: '2026-12-01', source: 'Frankfurter', isCross: false }));
    await TestBed.configureTestingModule({
      imports: [AllocationFormComponent],
      providers: [{ provide: ExchangeRatesApiService, useValue: { getRate } }],
    }).compileComponents();
  });

  it('reserves from an account of the fund currency without any conversion', () => {
    create();
    component.form.setValue({ accountId: 'acc-eur', amount: '50' });
    fixture.detectChanges();

    expect(component.amountCurrencyCode()).toBe('EUR');
    expect(component.conversionText()).toBeNull();
    expect(getRate).not.toHaveBeenCalled();
    component.submit();
    expect(emitted).toEqual({ accountId: 'acc-eur', amount: '50' });
  });

  it('reserves from an account of another currency in its currency and shows the amount in the fund currency with the rate date (М3)', () => {
    create();
    component.form.setValue({ accountId: 'acc-usd', amount: '100' });
    fixture.detectChanges();

    expect(getRate).toHaveBeenCalledWith(USD, EUR);
    expect(component.amountCurrencyCode()).toBe('USD');
    expect(component.availableHint()).toBe('Свободно на счёте: 100.00 USD');
    expect(component.conversionText()).toBe(
      '≈ 92.00 EUR в валюте фонда по курсу 1 USD = 0.92 EUR на 01.12.2026; сумма в фонде меняется вместе с курсом',
    );
    component.submit();
    expect(emitted).toEqual({ accountId: 'acc-usd', amount: '100' });
  });

  it('allows a reserve without a rate and says it counts in the fund once the rate appears', () => {
    getRate.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 404 })));
    create();
    component.form.controls.accountId.setValue('acc-usd');
    fixture.detectChanges();

    expect(component.conversionText()).toBe('Курса USD → EUR пока нет — резерв войдёт в фонд, когда курс появится');
  });

  it('says the reserve is converted later when the rate could not be loaded (N2)', () => {
    getRate.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 500 })));
    create();
    component.form.controls.accountId.setValue('acc-usd');
    fixture.detectChanges();

    expect(component.conversionText()).toBe('Не удалось загрузить курс — резерв в валюте фонда посчитается позже');
  });

  it('does not reserve more than the free funds of the account, in its currency', () => {
    create();
    component.form.setValue({ accountId: 'acc-usd', amount: '100.01' });
    fixture.detectChanges();
    component.submit();

    expect(emitted).toBeUndefined();
    expect(component.amountError()).toBe('Не больше свободных средств счёта (100.00 USD)');
  });

  it('preselects the only account and fills the whole allocation for a release', () => {
    create([accounts[1]], 'release');
    expect(component.form.controls.accountId.value).toBe('acc-usd');

    component.fillAvailable();
    expect(component.form.controls.amount.value).toBe('100.00');
    expect(component.availableHint()).toBe('Зарезервировано на этом счёте: 100.00 USD');
  });
});
