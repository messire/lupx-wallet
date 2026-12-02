import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, Subject, of, throwError } from 'rxjs';
import { dateInputBounds, selectTrigger } from '@shared/testing/form-controls.testing';
import { ExchangeRatesApiService } from '../../../data-access/exchange-rates/exchange-rates-api.service';
import { ExchangeRatePair } from '../../../data-access/transfers/accounts-contract';
import { LegacyTransferWalletOption, TransferFormComponent, TransferWalletOption } from './transfer-form.component';

const EUR = 'currency-eur';
const USD = 'currency-usd';
const GBP = 'currency-gbp';

function pair(from: string, to: string, rate: string, isCross = false): ExchangeRatePair {
  return { fromCurrencyId: from, toCurrencyId: to, rate, ratesAsOfDate: '2026-12-01', source: 'Frankfurter', isCross };
}

describe('TransferFormComponent', () => {
  let fixture: ComponentFixture<TransferFormComponent>;
  let component: TransferFormComponent;
  let getRate: ReturnType<typeof vi.fn<(from: string, to: string) => Observable<ExchangeRatePair>>>;

  // «Наличные» has EUR and USD (and an archived GBP); «Карта» has only EUR; «Вклад» only USD.
  const wallets: TransferWalletOption[] = [
    {
      id: 'wallet-cash',
      name: 'Наличные',
      accounts: [
        { id: 'acc-cash-eur', currencyId: EUR, currencyCode: 'EUR', accountingStartDate: '2026-01-01', isArchived: false },
        { id: 'acc-cash-usd', currencyId: USD, currencyCode: 'USD', accountingStartDate: '2026-03-01', isArchived: false },
        { id: 'acc-cash-gbp', currencyId: GBP, currencyCode: 'GBP', accountingStartDate: '2026-01-01', isArchived: true },
      ],
    },
    { id: 'wallet-card', name: 'Карта', accounts: [{ id: 'acc-card-eur', currencyId: EUR, currencyCode: 'EUR', accountingStartDate: '2026-02-01', isArchived: false }] },
    { id: 'wallet-deposit', name: 'Вклад', accounts: [{ id: 'acc-deposit-usd', currencyId: USD, currencyCode: 'USD', accountingStartDate: '2026-01-01', isArchived: false }] },
  ];

  function create(options: TransferWalletOption[] | LegacyTransferWalletOption[] = wallets): void {
    fixture = TestBed.createComponent(TransferFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('wallets', options);
    fixture.detectChanges();
  }

  function choose(source: string, sourceAccount: string | null, target: string, currency?: string): void {
    const controls = component.form.controls;
    controls.sourceWalletId.setValue(source);
    if (sourceAccount) {
      controls.sourceAccountId.setValue(sourceAccount);
    }
    controls.targetWalletId.setValue(target);
    if (currency) {
      controls.targetCurrencyId.setValue(currency);
    }
    fixture.detectChanges();
  }

  beforeEach(async () => {
    getRate = vi.fn((from: string, to: string) => of(pair(from, to, from === EUR ? '1.0832' : '0.9232')));
    await TestBed.configureTestingModule({
      imports: [TransferFormComponent],
      providers: [{ provide: ExchangeRatesApiService, useValue: { getRate } }],
    }).compileComponents();
    create();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('selects the only account of the source wallet at once and asks for the account of a multi-currency wallet', () => {
    component.form.controls.sourceWalletId.setValue('wallet-card');
    expect(component.form.controls.sourceAccountId.value).toBe('acc-card-eur');

    component.form.controls.sourceWalletId.setValue('wallet-cash');
    fixture.detectChanges();
    expect(component.form.controls.sourceAccountId.value).toBe('');
    // Archived accounts are not offered (К8).
    expect(component.sourceAccountOptions().map((account) => account.id)).toEqual(['acc-cash-eur', 'acc-cash-usd']);
    expect(selectTrigger(fixture.nativeElement, 'sourceAccountId').disabled).toBe(false);
  });

  it('offers every wallet as the target, the source wallet too while it has another account (ADR-0012 §3)', () => {
    choose('wallet-cash', 'acc-cash-eur', '');
    expect(component.targetWalletOptions().map((wallet) => wallet.id)).toEqual(['wallet-cash', 'wallet-card', 'wallet-deposit']);

    choose('wallet-card', null, '');
    expect(component.targetWalletOptions().map((wallet) => wallet.id)).toEqual(['wallet-cash', 'wallet-deposit']);
  });

  it('within one wallet offers only its other accounts as the target currency', () => {
    choose('wallet-cash', 'acc-cash-eur', 'wallet-cash');

    expect(component.targetCurrencyOptions().map((option) => option.accountId)).toEqual(['acc-cash-usd']);
    expect(component.form.controls.targetCurrencyId.value).toBe(USD);
  });

  it('defaults the target currency to the source currency and offers to create a missing account (К7)', () => {
    choose('wallet-card', null, 'wallet-deposit');

    expect(component.targetCurrencyOptions()).toEqual([
      { currencyId: EUR, currencyCode: 'EUR', accountId: null, accountingStartDate: null, label: 'EUR — новый счёт' },
      { currencyId: USD, currencyCode: 'USD', accountId: 'acc-deposit-usd', accountingStartDate: '2026-01-01', label: 'USD' },
    ]);
    expect(component.form.controls.targetCurrencyId.value).toBe(EUR);
    expect(component.targetCurrencyHint()).toBe('В кошельке нет счёта EUR — он будет создан при переводе');
    expect(component.isConversion()).toBe(false);
  });

  it('К10 (variant A): a currency whose account in the target wallet is archived is labelled as such', () => {
    const withGbp: TransferWalletOption[] = [
      ...wallets,
      { id: 'wallet-gbp', name: 'Фунты', accounts: [{ id: 'acc-gbp', currencyId: GBP, currencyCode: 'GBP', accountingStartDate: '2026-01-01', isArchived: false }] },
    ];
    create(withGbp);
    choose('wallet-gbp', null, 'wallet-cash');

    expect(component.targetCurrencyOptions()[0].label).toBe('GBP — счёт в архиве');
    expect(component.targetCurrencyHint()).toContain('в архиве');
  });

  it('emits the target wallet and currency when the target account does not exist yet (К7)', () => {
    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    choose('wallet-card', null, 'wallet-deposit', EUR);
    component.form.controls.amount.setValue('250.50');
    component.form.controls.transferDate.setValue('2026-09-01');

    component.submit();

    expect(emitted).toEqual([
      { sourceAccountId: 'acc-card-eur', targetWalletId: 'wallet-deposit', targetCurrencyId: EUR, amount: '250.50', targetAmount: null, transferDate: '2026-09-01' },
    ]);
  });

  it('emits the existing target account for one currency, without a target amount', () => {
    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    choose('wallet-cash', 'acc-cash-eur', 'wallet-card', EUR);
    component.form.controls.amount.setValue('100');
    component.form.controls.transferDate.setValue('2026-09-01');

    component.submit();

    expect(emitted).toEqual([
      { sourceAccountId: 'acc-cash-eur', targetWalletId: 'wallet-card', targetAccountId: 'acc-card-eur', amount: '100', targetAmount: null, transferDate: '2026-09-01' },
    ]);
    expect(getRate).not.toHaveBeenCalled();
  });

  it('prefills the target amount by the current rate and shows the rate with its date (М2)', () => {
    choose('wallet-cash', 'acc-cash-eur', 'wallet-deposit', USD);
    component.form.controls.amount.setValue('100');
    fixture.detectChanges();

    expect(getRate).toHaveBeenCalledWith(EUR, USD);
    expect(component.isConversion()).toBe(true);
    expect(component.form.controls.targetAmount.value).toBe('108.32');
    expect(component.rateText()).toBe('Курс: 1 EUR = 1.0832 USD на 01.12.2026');
    expect(fixture.nativeElement.textContent).toContain('Сумма зачисления');

    // The amount changes — the untouched target amount follows it.
    component.form.controls.amount.setValue('50');
    fixture.detectChanges();
    expect(component.form.controls.targetAmount.value).toBe('54.16');
  });

  it('keeps the target amount the user typed, shows the own rate and sends it; «По курсу» restores the current one', () => {
    const emitted: { targetAmount?: string | null }[] = [];
    component.save.subscribe((value) => emitted.push(value));
    choose('wallet-cash', 'acc-cash-eur', 'wallet-deposit', USD);
    component.form.controls.amount.setValue('100');
    component.form.controls.targetAmount.setValue('110');
    component.form.controls.amount.setValue('100.00');
    fixture.detectChanges();

    expect(component.form.controls.targetAmount.value).toBe('110');
    expect(component.ownRateText()).toBe('Ваш курс: 1 EUR = 1.1 USD');
    expect(component.canUseCurrentRate()).toBe(true);

    component.submit();
    expect(emitted[0].targetAmount).toBe('110');

    component.useCurrentRate();
    expect(component.form.controls.targetAmount.value).toBe('108.32');
    expect(component.ownRateText()).toBeNull();
  });

  it('names a cross rate and asks for the target amount when there is no rate for the pair', () => {
    getRate.mockReturnValueOnce(of(pair(EUR, USD, '1.08', true)));
    choose('wallet-cash', 'acc-cash-eur', 'wallet-deposit', USD);
    expect(component.rateText()).toContain('(через основную валюту)');

    getRate.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 404 })));
    choose('wallet-deposit', null, 'wallet-card', EUR);
    component.form.controls.amount.setValue('100');
    fixture.detectChanges();

    expect(component.rateText()).toBe('Курса USD → EUR пока нет — укажите сумму зачисления сами');
    expect(component.form.controls.targetAmount.value).toBe('');
    expect(component.form.invalid).toBe(true);
    component.form.controls.targetAmount.markAsTouched();
    expect(component.targetAmountError()).toBe('Курса для этих валют нет — укажите сумму зачисления');
  });

  it('shows «Загружаем курс…» while the rate is on its way', () => {
    const pending = new Subject<ExchangeRatePair>();
    getRate.mockReturnValueOnce(pending);
    choose('wallet-cash', 'acc-cash-eur', 'wallet-deposit', USD);

    expect(component.rateText()).toBe('Загружаем курс…');
    pending.next(pair(EUR, USD, '2'));
    component.form.controls.amount.setValue('3');
    fixture.detectChanges();
    expect(component.form.controls.targetAmount.value).toBe('6.00');
  });

  it('selects the preset source and target together (a card dropped onto another on the wallets page)', () => {
    fixture.componentRef.setInput('presetSourceWalletId', 'wallet-card');
    fixture.componentRef.setInput('presetTargetWalletId', 'wallet-deposit');
    fixture.detectChanges();

    const raw = component.form.getRawValue();
    expect(raw.sourceWalletId).toBe('wallet-card');
    expect(raw.sourceAccountId).toBe('acc-card-eur');
    expect(raw.targetWalletId).toBe('wallet-deposit');
    expect(raw.targetCurrencyId).toBe(EUR);
    expect(component.form.dirty).toBe(false);
  });

  it('selects preset accounts with their wallets and currencies', () => {
    fixture.componentRef.setInput('presetSourceAccountId', 'acc-cash-usd');
    fixture.componentRef.setInput('presetTargetAccountId', 'acc-cash-eur');
    fixture.detectChanges();

    const raw = component.form.getRawValue();
    expect(raw.sourceWalletId).toBe('wallet-cash');
    expect(raw.sourceAccountId).toBe('acc-cash-usd');
    expect(raw.targetWalletId).toBe('wallet-cash');
    expect(raw.targetCurrencyId).toBe(EUR);
  });

  it('ignores a preset target that cannot receive (the source wallet with a single account)', () => {
    fixture.componentRef.setInput('presetSourceWalletId', 'wallet-card');
    fixture.componentRef.setInput('presetTargetWalletId', 'wallet-card');
    fixture.detectChanges();

    expect(component.form.getRawValue().sourceWalletId).toBe('wallet-card');
    expect(component.form.getRawValue().targetWalletId).toBe('');
  });

  it('resets the target whenever the source account changes', () => {
    choose('wallet-card', null, 'wallet-deposit', EUR);

    component.form.controls.sourceWalletId.setValue('wallet-cash');

    expect(component.form.controls.targetWalletId.value).toBe('');
    expect(component.form.controls.targetCurrencyId.value).toBe('');
  });

  it('shows "Сначала выберите источник" before any source is selected, and disables the target select', () => {
    expect(component.targetWalletHint()).toBe('Сначала выберите источник');
    expect(selectTrigger(fixture.nativeElement, 'targetWalletId').disabled).toBe(true);
  });

  it('keeps the form invalid with no target, even though disabled controls are skipped by FormGroup.invalid', () => {
    const single: TransferWalletOption[] = [wallets[1]];
    create(single);
    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    component.form.controls.sourceWalletId.setValue('wallet-card');
    component.form.controls.amount.setValue('100.00');
    fixture.detectChanges();

    expect(component.targetWalletOptions()).toEqual([]);
    expect(component.targetWalletHint()).toBe('Нет других кошельков и счетов, куда можно перевести');
    expect(component.form.controls.targetWalletId.disabled).toBe(true);
    expect(component.form.invalid).toBe(true);
    expect((fixture.nativeElement.querySelector('button[type="submit"]') as HTMLButtonElement).disabled).toBe(true);

    component.submit();
    expect(emitted).toEqual([]);
  });

  it('computes the date lower bound from the source account and the existing target account', () => {
    choose('wallet-cash', 'acc-cash-usd', 'wallet-deposit', USD); // 2026-03-01 and 2026-01-01
    expect(component.minTransferDate()).toBe('2026-03-01');
    expect(dateInputBounds(fixture.debugElement).min).toBe('2026-03-01');

    component.form.controls.transferDate.setValue('2026-02-15');
    expect(component.form.controls.transferDate.errors?.['transferDateTooEarly']).toBe(true);
  });

  it('has no lower bound before a source is selected, and an upper bound of today', () => {
    expect(component.minTransferDate()).toBeNull();
    const today = new Date().toISOString().slice(0, 10);
    expect(component.maxTransferDate).toBe(today);
    expect(dateInputBounds(fixture.debugElement).max).toBe(today);
  });

  it('shows the source account currency next to the amount field', () => {
    expect(fixture.nativeElement.querySelector('.input-suffix__code')).toBeNull();

    choose('wallet-cash', 'acc-cash-usd', '');
    const suffix = fixture.nativeElement.querySelector('.input-suffix__code') as HTMLElement;
    expect(suffix.textContent?.trim()).toBe('USD');
  });

  it.each(['-100.00', 'abc', '0', '0.00'])('does not submit with the amount "%s"', (amount) => {
    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    choose('wallet-card', null, 'wallet-deposit', EUR);
    component.form.controls.amount.setValue(amount);

    expect(component.form.controls.amount.valid).toBe(false);
    component.submit();
    expect(emitted).toEqual([]);
  });

  it('accepts the single-currency wallet options of a page not moved to accounts yet', () => {
    const legacy: LegacyTransferWalletOption[] = [
      { id: 'wallet-1', name: 'Наличные USD', currencyId: USD, currencyCode: 'USD', accountingStartDate: '2026-01-01' },
      { id: 'wallet-2', name: 'Карта USD', currencyId: USD, currencyCode: 'USD', accountingStartDate: '2026-02-01' },
    ];
    create(legacy);
    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    choose('wallet-1', null, 'wallet-2');
    component.form.controls.amount.setValue('10');
    component.form.controls.transferDate.setValue('2026-09-01');

    component.submit();

    expect(emitted).toEqual([
      { sourceAccountId: 'wallet-1', targetWalletId: 'wallet-2', targetAccountId: 'wallet-2', amount: '10', targetAmount: null, transferDate: '2026-09-01' },
    ]);
  });

  it('emits cancel', () => {
    const emitted: unknown[] = [];
    component.cancel.subscribe(() => emitted.push(true));
    component.onCancel();
    expect(emitted.length).toBe(1);
  });
});
