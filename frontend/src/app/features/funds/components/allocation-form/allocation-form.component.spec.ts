import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { ExchangeRatesApiService } from '../../../../data-access/exchange-rates/exchange-rates-api.service';
import { FundAllocationRequest } from '../../../../data-access/funds/funds-api.models';
import {
  AllocationCurrencyOption,
  AllocationFormComponent,
  AllocationPositionOption,
  AllocationWalletOption,
} from './allocation-form.component';

const EUR = 'c-eur';
const USD = 'c-usd';
const GBP = 'c-gbp';

const currencies: AllocationCurrencyOption[] = [
  { id: EUR, code: 'EUR' },
  { id: USD, code: 'USD' },
  { id: GBP, code: 'GBP' },
];

/** «Карта»: USD primary + EUR; «Наличные»: one EUR account (primary). */
const card: AllocationWalletOption = {
  id: 'w-1',
  label: 'Карта',
  primaryCurrencyId: USD,
  free: '780.00',
  accounts: [
    { id: 'acc-usd', walletId: 'w-1', label: 'USD', currencyId: USD, currencyCode: 'USD', available: '100.00' },
    { id: 'acc-eur', walletId: 'w-1', label: 'EUR', currencyId: EUR, currencyCode: 'EUR', available: '500.00' },
  ],
};
const cash: AllocationWalletOption = {
  id: 'w-2',
  label: 'Наличные',
  primaryCurrencyId: EUR,
  free: '40.00',
  accounts: [{ id: 'acc-cash', walletId: 'w-2', label: 'EUR', currencyId: EUR, currencyCode: 'EUR', available: '40.00' }],
};

const positions: AllocationPositionOption[] = [
  { id: 'pos-general', label: 'Карта · весь кошелёк · EUR', currencyId: EUR, currencyCode: 'EUR', available: '700.00' },
  { id: 'pos-usd', label: 'Карта · USD · USD', currencyId: USD, currencyCode: 'USD', available: '100.00' },
];

describe('AllocationFormComponent', () => {
  let fixture: ComponentFixture<AllocationFormComponent>;
  let component: AllocationFormComponent;
  let getRate: ReturnType<typeof vi.fn>;
  let emitted: FundAllocationRequest | undefined;

  function create(options: { wallets?: AllocationWalletOption[]; positions?: AllocationPositionOption[]; mode?: 'reserve' | 'release' } = {}): void {
    fixture = TestBed.createComponent(AllocationFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('mode', options.mode ?? 'reserve');
    fixture.componentRef.setInput('wallets', options.wallets ?? [card, cash]);
    fixture.componentRef.setInput('currencies', currencies);
    fixture.componentRef.setInput('positions', options.positions ?? positions);
    fixture.componentRef.setInput('fundCurrencyId', EUR);
    fixture.componentRef.setInput('currencyCode', 'EUR');
    emitted = undefined;
    component.save.subscribe((value) => (emitted = value));
    fixture.detectChanges();
  }

  /** An explicit choice of the user (as the select does: value + dirty). */
  function pickCurrency(id: string): void {
    component.form.controls.currencyId.setValue(id);
    component.form.controls.currencyId.markAsDirty();
  }

  beforeEach(async () => {
    getRate = vi.fn((from: string) =>
      of({ fromCurrencyId: from, toCurrencyId: EUR, rate: '0.92', ratesAsOfDate: '2026-12-01', source: 'Frankfurter', isCross: false }),
    );
    await TestBed.configureTestingModule({
      imports: [AllocationFormComponent],
      providers: [{ provide: ExchangeRatesApiService, useValue: { getRate } }],
    }).compileComponents();
  });

  describe('reserve (#161, ADR-0032 §2)', () => {
    it('defaults to «Весь кошелёк» even with one account, in the currency of the primary account, and sends no account', () => {
      create({ wallets: [cash] });

      expect(component.form.controls.walletId.value).toBe('w-2');
      expect(component.form.controls.accountId.value).toBe(component.wholeWallet);
      expect(component.form.controls.currencyId.value).toBe(EUR);
      const accountSelect = fixture.nativeElement.querySelector('app-select[formcontrolname="accountId"] button[role="combobox"]') as HTMLElement;
      expect(accountSelect.textContent).toContain('Весь кошелёк');

      component.form.controls.amount.setValue('25');
      component.submit();
      expect(emitted).toEqual({ walletId: 'w-2', accountId: null, currencyId: EUR, amount: '25' });
    });

    it('requires a wallet, a currency and an amount; the account is optional', () => {
      create();
      component.submit();

      expect(emitted).toBeUndefined();
      expect(component.walletError()).toBe('Выберите кошелёк');
      expect(component.currencyError()).toBe('Выберите валюту');
      expect(component.amountError()).toBe('Укажите сумму');
    });

    it('checks the whole wallet against its free funds in the wallet currency', () => {
      create();
      component.form.patchValue({ walletId: 'w-1', amount: '780.01' });
      fixture.detectChanges();

      expect(component.availableHint()).toBe('Свободно в кошельке: 780.00 USD');
      component.submit();
      expect(emitted).toBeUndefined();
      expect(component.amountError()).toBe('Не больше свободных средств кошелька (780.00 USD)');
    });

    it('accepts a currency the wallet has no account of and shows it converted into the fund currency', () => {
      create();
      component.form.controls.walletId.setValue('w-1');
      pickCurrency(GBP);
      component.form.controls.amount.setValue('100');
      fixture.detectChanges();

      expect(getRate).toHaveBeenCalledWith(GBP, EUR);
      expect(component.amountCurrencyCode()).toBe('GBP');
      expect(component.availableHint()).toBeNull();
      expect(component.conversionText()).toBe(
        '≈ 92.00 EUR в валюте фонда по курсу 1 GBP = 0.92 EUR на 01.12.2026; сумма в фонде меняется вместе с курсом',
      );
      component.submit();
      expect(emitted).toEqual({ walletId: 'w-1', accountId: null, currencyId: GBP, amount: '100' });
    });

    it('an addressed reserve takes the account currency by default, shows the account free funds and is not limited by them', () => {
      // ADR-0032 §3 / §5 example 2: the account's free funds are net of the whole-wallet reserves it covers now; those move to
      // other accounts, so only the server's coverage check decides (409).
      create();
      component.form.patchValue({ walletId: 'w-1', accountId: 'acc-usd', amount: '100.01' });
      fixture.detectChanges();

      expect(component.form.controls.currencyId.value).toBe(USD);
      expect(component.availableHint()).toBe('Свободно на счёте: 100.00 USD');
      expect(component.amountError()).toBeNull();
      component.submit();
      expect(emitted).toEqual({ walletId: 'w-1', accountId: 'acc-usd', currencyId: USD, amount: '100.01' });

      emitted = undefined;
      component.form.controls.amount.setValue('100');
      component.submit();
      expect(emitted).toEqual({ walletId: 'w-1', accountId: 'acc-usd', currencyId: USD, amount: '100' });
    });

    it('keeps an explicitly chosen currency when the account or the wallet changes', () => {
      create();
      component.form.controls.walletId.setValue('w-1');
      pickCurrency(GBP);
      component.form.controls.accountId.setValue('acc-eur');
      expect(component.form.controls.currencyId.value).toBe(GBP);

      component.form.controls.walletId.setValue('w-2');
      expect(component.form.controls.currencyId.value).toBe(GBP);
    });

    it('resets an account of the previous wallet to «Весь кошелёк» when the wallet changes (the currency follows the new primary)', () => {
      create();
      component.form.patchValue({ walletId: 'w-1', accountId: 'acc-usd' });
      expect(component.form.controls.currencyId.value).toBe(USD);

      component.form.controls.walletId.setValue('w-2');

      expect(component.form.controls.accountId.value).toBe(component.wholeWallet);
      expect(component.selectedAccount()).toBeNull();
      expect(component.form.controls.currencyId.value).toBe(EUR);
      component.form.controls.amount.setValue('10');
      component.submit();
      expect(emitted).toEqual({ walletId: 'w-2', accountId: null, currencyId: EUR, amount: '10' });
    });

    it('allows a reserve without a rate and says it counts in the fund once the rate appears', () => {
      getRate.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 404 })));
      create();
      component.form.patchValue({ walletId: 'w-1' });
      fixture.detectChanges();

      expect(component.conversionText()).toBe('Курса USD → EUR пока нет — резерв войдёт в фонд, когда курс появится');
    });

    it('says the reserve is converted later when the rate could not be loaded (N2)', () => {
      getRate.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 500 })));
      create();
      component.form.patchValue({ walletId: 'w-1' });
      fixture.detectChanges();

      expect(component.conversionText()).toBe('Не удалось загрузить курс — резерв в валюте фонда посчитается позже');
    });

    it('has no explanatory intro paragraph', () => {
      create();
      expect(fixture.nativeElement.querySelector('.entity-form__intro')).toBeNull();
    });
  });

  describe('release by position (#161, ADR-0032 §4)', () => {
    it('preselects the only position and releases it by id in its currency, not more than its nominal', () => {
      create({ mode: 'release', positions: [positions[0]] });

      expect(component.form.controls.positionId.value).toBe('pos-general');
      expect(component.amountCurrencyCode()).toBe('EUR');
      expect(component.availableHint()).toBe('Зарезервировано: 700.00 EUR');

      component.form.controls.amount.setValue('700.01');
      component.submit();
      expect(emitted).toBeUndefined();
      expect(component.amountError()).toBe('Не больше резерва (700.00 EUR)');

      component.fillAvailable();
      component.submit();
      expect(emitted).toEqual({ allocationId: 'pos-general', amount: '700.00' });
    });

    it('requires a position when there are several and does not ask for a wallet or a currency', () => {
      create({ mode: 'release' });
      component.form.controls.amount.setValue('5');
      component.submit();

      expect(emitted).toBeUndefined();
      expect(component.positionError()).toBe('Выберите резерв');
      expect(component.walletError()).toBeNull();

      component.form.controls.positionId.setValue('pos-usd');
      fixture.detectChanges();
      expect(getRate).toHaveBeenCalledWith(USD, EUR);
      component.submit();
      expect(emitted).toEqual({ allocationId: 'pos-usd', amount: '5' });
    });
  });
});
