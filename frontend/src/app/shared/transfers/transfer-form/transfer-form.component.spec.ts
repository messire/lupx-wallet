import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, Subject, of, throwError } from 'rxjs';
import { dateInputBounds, selectTrigger } from '@shared/testing/form-controls.testing';
import { ExchangeRatesApiService } from '../../../data-access/exchange-rates/exchange-rates-api.service';
import { ExchangeRatePair } from '../../../data-access/exchange-rates/exchange-rates-api.models';
import { TransferFormComponent, TransferMode, TransferWalletOption } from './transfer-form.component';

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

  // «Наличные» (shown in EUR) has EUR and USD (and an archived GBP); «Карта» (EUR) has only EUR; «Вклад» (USD) only USD.
  const wallets: TransferWalletOption[] = [
    {
      id: 'wallet-cash',
      name: 'Наличные',
      displayCurrencyId: EUR,
      displayCurrencyCode: 'EUR',
      accounts: [
        { id: 'acc-cash-eur', currencyId: EUR, currencyCode: 'EUR', accountingStartDate: '2026-01-01', isArchived: false },
        { id: 'acc-cash-usd', currencyId: USD, currencyCode: 'USD', accountingStartDate: '2026-03-01', isArchived: false },
        { id: 'acc-cash-gbp', currencyId: GBP, currencyCode: 'GBP', accountingStartDate: '2026-01-01', isArchived: true },
      ],
    },
    { id: 'wallet-card', name: 'Карта', displayCurrencyId: EUR, displayCurrencyCode: 'EUR', accounts: [{ id: 'acc-card-eur', currencyId: EUR, currencyCode: 'EUR', accountingStartDate: '2026-02-01', isArchived: false }] },
    { id: 'wallet-deposit', name: 'Вклад', displayCurrencyId: USD, displayCurrencyCode: 'USD', accounts: [{ id: 'acc-deposit-usd', currencyId: USD, currencyCode: 'USD', accountingStartDate: '2026-01-01', isArchived: false }] },
  ];

  function create(options: TransferWalletOption[] = wallets): void {
    fixture = TestBed.createComponent(TransferFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('wallets', options);
    fixture.detectChanges();
  }

  /** `currency` — within one wallet the target account's currency; between wallets the mode is chosen instead. */
  function choose(source: string, sourceAccount: string | null, target: string, currency?: string, mode?: TransferMode): void {
    const controls = component.form.controls;
    controls.sourceWalletId.setValue(source);
    if (sourceAccount) {
      controls.sourceAccountId.setValue(sourceAccount);
    }
    controls.targetWalletId.setValue(target);
    if (mode) {
      controls.mode.setValue(mode);
    }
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

  it('К13: to another wallet «Конвертация» is the default — the display currency of the receiver, at the rate', () => {
    choose('wallet-card', null, 'wallet-deposit');
    fixture.detectChanges();

    expect(component.form.controls.mode.value).toBe('convert');
    expect(component.showModeSwitch()).toBe(true);
    expect(component.form.controls.targetCurrencyId.value).toBe(USD);
    expect(component.isConversion()).toBe(true);
    expect(component.targetAccountText()).toBe('Зачисление на счёт USD');
    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Конвертация в USD — валюту кошелька');
    expect(text).toContain('Перемещение в EUR — без конвертации');
    // Between two wallets the mode decides the currency — there is no currency select.
    expect((fixture.nativeElement as HTMLElement).querySelector('app-select[formcontrolname="targetCurrencyId"]')).toBeNull();
  });

  it('К13: «Перемещение» keeps the source currency and creates the account in the receiver when it is missing (К7)', () => {
    choose('wallet-card', null, 'wallet-deposit', undefined, 'move');

    expect(component.form.controls.targetCurrencyId.value).toBe(EUR);
    expect(component.selectedTargetCurrency()).toEqual({ currencyId: EUR, currencyCode: 'EUR', accountId: null, accountingStartDate: null, label: 'EUR — новый счёт' });
    expect(component.isConversion()).toBe(false);
    expect(component.targetAccountText()).toBe('Счёта в EUR в кошельке нет — он будет создан при переводе');

    // Back to «Конвертация» — the display currency again.
    component.form.controls.mode.setValue('convert');
    expect(component.form.controls.targetCurrencyId.value).toBe(USD);
  });

  it('К13: «Конвертация» creates the display-currency account when the receiver has none (М15)', () => {
    const shownInGbp: TransferWalletOption[] = [
      ...wallets,
      { id: 'wallet-trip', name: 'Поездка', displayCurrencyId: GBP, displayCurrencyCode: 'GBP', accounts: [{ id: 'acc-trip-eur', currencyId: EUR, currencyCode: 'EUR', accountingStartDate: '2026-01-01', isArchived: false }] },
    ];
    create(shownInGbp);
    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    choose('wallet-deposit', null, 'wallet-trip');
    component.form.controls.amount.setValue('10');
    component.form.controls.transferDate.setValue('2026-09-01');
    fixture.detectChanges();

    expect(getRate).toHaveBeenCalledWith(USD, GBP);
    expect(component.targetAccountText()).toBe('Счёта в GBP в кошельке нет — он будет создан при переводе');
    component.submit();
    expect(emitted).toEqual([
      { sourceAccountId: 'acc-deposit-usd', targetWalletId: 'wallet-trip', targetCurrencyId: GBP, amount: '10', targetAmount: '9.23', transferDate: '2026-09-01' },
    ]);
  });

  it('К13: when the source currency is the receiver display currency both modes credit the same account, no conversion', () => {
    choose('wallet-cash', 'acc-cash-eur', 'wallet-card');

    expect(component.form.controls.targetCurrencyId.value).toBe(EUR);
    expect(component.isConversion()).toBe(false);
    expect(component.targetAccountText()).toBe('Зачисление на счёт EUR — без конвертации');
    component.form.controls.mode.setValue('move');
    expect(component.selectedTargetCurrency()?.accountId).toBe('acc-card-eur');
  });

  it('К13: within one wallet there is no mode — the display-currency account is offered first, other accounts can be chosen', () => {
    choose('wallet-cash', 'acc-cash-usd', 'wallet-cash');
    fixture.detectChanges();

    expect(component.showModeSwitch()).toBe(false);
    expect(component.form.controls.targetCurrencyId.value).toBe(EUR);
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Счёт зачисления');
    expect((fixture.nativeElement as HTMLElement).querySelector('app-radio-group')).toBeNull();
  });

  it('К13: within one wallet a display currency without an account is offered as a new account', () => {
    const shownInGbp: TransferWalletOption[] = [
      {
        id: 'wallet-trip',
        name: 'Поездка',
        displayCurrencyId: GBP,
        displayCurrencyCode: 'GBP',
        accounts: [
          { id: 'acc-trip-eur', currencyId: EUR, currencyCode: 'EUR', accountingStartDate: '2026-01-01', isArchived: false },
          { id: 'acc-trip-usd', currencyId: USD, currencyCode: 'USD', accountingStartDate: '2026-01-01', isArchived: false },
        ],
      },
    ];
    create(shownInGbp);
    choose('wallet-trip', 'acc-trip-eur', 'wallet-trip');

    expect(component.targetCurrencyOptions().map((option) => option.label)).toEqual(['GBP — новый счёт', 'USD']);
    expect(component.form.controls.targetCurrencyId.value).toBe(GBP);
  });

  it('К10 «Б»: a currency whose account in the target wallet is archived is labelled as returning from the archive', () => {
    const withGbp: TransferWalletOption[] = [
      ...wallets,
      { id: 'wallet-gbp', name: 'Фунты', displayCurrencyId: GBP, displayCurrencyCode: 'GBP', accounts: [{ id: 'acc-gbp', currencyId: GBP, currencyCode: 'GBP', accountingStartDate: '2026-01-01', isArchived: false }] },
    ];
    create(withGbp);
    choose('wallet-gbp', null, 'wallet-cash', undefined, 'move');

    expect(component.selectedTargetCurrency()?.label).toBe('GBP — счёт в архиве, вернётся из архива');
    expect(component.targetAccountText()).toContain('будет возвращён из архива');
  });

  it('emits the target wallet and currency when the target account does not exist yet (К7)', () => {
    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    choose('wallet-card', null, 'wallet-deposit', undefined, 'move');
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
    // К13: a dropped card opens with the default mode — «Конвертация» into the receiver's display currency.
    expect(raw.mode).toBe('convert');
    expect(raw.targetCurrencyId).toBe(USD);
    expect(component.form.dirty).toBe(false);
  });

  it('a preset target account of another wallet in the source currency selects «Перемещение» (К13)', () => {
    fixture.componentRef.setInput('presetSourceAccountId', 'acc-cash-usd');
    fixture.componentRef.setInput('presetTargetAccountId', 'acc-deposit-usd');
    fixture.detectChanges();
    expect(component.form.getRawValue().mode).toBe('convert'); // «Вклад» is shown in USD — the conversion target too

    create();
    fixture.componentRef.setInput('presetSourceAccountId', 'acc-deposit-usd');
    fixture.componentRef.setInput('presetTargetAccountId', 'acc-cash-usd');
    fixture.detectChanges();
    const raw = component.form.getRawValue();
    expect(raw.mode).toBe('move');
    expect(raw.targetCurrencyId).toBe(USD);
    expect(component.selectedTargetCurrency()?.accountId).toBe('acc-cash-usd');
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

  it('clears the target when another source wallet leaves no account chosen', () => {
    choose('wallet-card', null, 'wallet-deposit', EUR);

    component.form.controls.sourceWalletId.setValue('wallet-cash');

    expect(component.form.controls.targetWalletId.value).toBe('');
    expect(component.form.controls.targetCurrencyId.value).toBe('');
  });

  it('a dropped multi-account wallet keeps the target waiting for the source account, then selects it (UC-16, C2)', () => {
    fixture.componentRef.setInput('presetSourceWalletId', 'wallet-cash');
    fixture.componentRef.setInput('presetTargetWalletId', 'wallet-card');
    fixture.detectChanges();

    expect(component.form.getRawValue().sourceAccountId).toBe('');
    expect(component.targetWalletHint()).toBe('Получатель «Карта» будет выбран после счёта списания');

    component.form.controls.sourceAccountId.setValue('acc-cash-usd');
    fixture.detectChanges();

    const raw = component.form.getRawValue();
    expect(raw.targetWalletId).toBe('wallet-card');
    // К13: by default «Конвертация» — into «Карта»'s display currency EUR.
    expect(raw.targetCurrencyId).toBe(EUR);
    expect(component.targetWalletHint()).toBeNull();
  });

  it('a pending preset target is dropped when the user picks another source wallet', () => {
    fixture.componentRef.setInput('presetSourceWalletId', 'wallet-cash');
    fixture.componentRef.setInput('presetTargetWalletId', 'wallet-card');
    fixture.detectChanges();

    component.form.controls.sourceWalletId.setValue('wallet-deposit');
    fixture.detectChanges();

    expect(component.form.getRawValue().targetWalletId).toBe('');
    expect(component.targetWalletHint()).toBeNull();
  });

  it('changing the source account keeps the target wallet and chooses its currency again (C2)', () => {
    choose('wallet-cash', 'acc-cash-eur', 'wallet-deposit', USD);

    component.form.controls.sourceAccountId.setValue('acc-cash-usd');
    fixture.detectChanges();

    expect(component.form.controls.targetWalletId.value).toBe('wallet-deposit');
    expect(component.form.controls.targetCurrencyId.value).toBe(USD);

    // Within one wallet the target stays while another account is left; its only other account is chosen.
    choose('wallet-cash', 'acc-cash-eur', 'wallet-cash', USD);
    component.form.controls.sourceAccountId.setValue('acc-cash-usd');
    expect(component.form.controls.targetWalletId.value).toBe('wallet-cash');
    expect(component.form.controls.targetCurrencyId.value).toBe(EUR);
  });

  it('prefills the target amount to the target currency precision (JPY has no decimals)', () => {
    const JPY = 'currency-jpy';
    create([
      ...wallets,
      { id: 'wallet-yen', name: 'Иены', displayCurrencyId: JPY, displayCurrencyCode: 'JPY', accounts: [{ id: 'acc-yen', currencyId: JPY, currencyCode: 'JPY', accountingStartDate: '2026-01-01', isArchived: false }] },
    ]);
    getRate.mockReturnValueOnce(of(pair(EUR, JPY, '161.2345')));
    choose('wallet-card', null, 'wallet-yen', JPY);
    component.form.controls.amount.setValue('10.55');
    fixture.detectChanges();

    expect(component.form.controls.targetAmount.value).toBe('1701');
  });

  it('shows the date bounds as ДД.ММ.ГГГГ', () => {
    choose('wallet-cash', 'acc-cash-usd', 'wallet-deposit', USD);
    const today = new Date().toISOString().slice(0, 10).split('-').reverse().join('.');
    expect(component.transferDateHint()).toBe(`Дата — от 01.03.2026 до ${today}`);
    component.form.controls.transferDate.setValue('2026-02-15');
    component.form.controls.transferDate.markAsTouched();
    expect(component.transferDateError()).toBe('Дата не может быть раньше 01.03.2026 — начала учёта одного из счетов');
  });

  it('«По курсу» names its action for assistive technology (N7)', () => {
    choose('wallet-cash', 'acc-cash-eur', 'wallet-deposit', USD);
    component.form.controls.amount.setValue('100');
    component.form.controls.targetAmount.setValue('110');
    fixture.detectChanges();

    const button = (fixture.nativeElement as HTMLElement).querySelector('.rate-line__reset')!;
    expect(button.textContent?.trim()).toBe('По курсу');
    expect(button.getAttribute('aria-label')).toContain('По курсу');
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

  it('emits cancel', () => {
    const emitted: unknown[] = [];
    component.cancel.subscribe(() => emitted.push(true));
    component.onCancel();
    expect(emitted.length).toBe(1);
  });

  // ---- Issue #120: the optional fee ----

  const KWD = 'currency-kwd';
  const JPY = 'currency-jpy';

  function enableFee(mode: 'Fixed' | 'Percent', value: string): void {
    const controls = component.form.controls;
    controls.feeEnabled.setValue(true);
    fixture.detectChanges();
    controls.feeMode.setValue(mode);
    controls.feeValue.setValue(value);
    fixture.detectChanges();
  }

  function summary(): Record<string, string> {
    return Object.fromEntries((component.feeSummary() ?? []).map((row) => [row.label, row.value]));
  }

  it('fee: off by default — the former fields, no fee value, no summary, the former request', () => {
    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    choose('wallet-cash', 'acc-cash-eur', 'wallet-card', EUR);
    component.form.controls.amount.setValue('100');
    component.form.controls.transferDate.setValue('2026-09-01');
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('input[formcontrolname="feeValue"]')).toBeNull();
    expect(el.querySelector('.transfer-fee-summary')).toBeNull();
    expect(component.form.controls.feeValue.disabled).toBe(true);
    component.submit();
    expect(emitted).toEqual([
      { sourceAccountId: 'acc-cash-eur', targetWalletId: 'wallet-card', targetAccountId: 'acc-card-eur', amount: '100', targetAmount: null, transferDate: '2026-09-01' },
    ]);
  });

  it('fee: one currency, fixed 2 on top of 100 — «Сумма перевода 100 / Комиссия 2 / Спишется 102 / Зачислится 100», sent as entered', () => {
    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    choose('wallet-cash', 'acc-cash-eur', 'wallet-card', EUR);
    component.form.controls.amount.setValue('100');
    component.form.controls.transferDate.setValue('2026-09-01');
    enableFee('Fixed', '2');

    expect(summary()).toEqual({ 'Сумма перевода': '100 EUR', 'Комиссия': '2 EUR', 'Спишется': '102 EUR', 'Зачислится': '100 EUR' });
    expect(Object.keys(summary())).toEqual(['Сумма перевода', 'Комиссия', 'Спишется', 'Зачислится']);
    expect((fixture.nativeElement as HTMLElement).querySelector('.transfer-fee-summary')?.textContent).toContain('Спишется');
    expect(component.amountLabel()).toBe('Сумма перевода');
    expect(component.feeSuffix()).toBe('EUR');
    component.submit();
    expect(emitted).toEqual([
      {
        sourceAccountId: 'acc-cash-eur', targetWalletId: 'wallet-card', targetAccountId: 'acc-card-eur', amount: '100', targetAmount: null,
        transferDate: '2026-09-01', fee: { mode: 'Fixed', value: '2' },
      },
    ]);
  });

  it('fee: 2.5 % of 99.99 is 2.49975 exactly, the debit 102.48975 — the exact value is shown next to the rounded one', () => {
    choose('wallet-cash', 'acc-cash-eur', 'wallet-card', EUR);
    component.form.controls.amount.setValue('99.99');
    enableFee('Percent', '2.5');

    expect(component.feeSuffix()).toBe('%');
    expect(summary()['Комиссия']).toBe('2.50 EUR (точно 2.49975) · 2.5 %');
    expect(summary()['Спишется']).toBe('102.49 EUR (точно 102.48975)');
    expect(summary()['Зачислится']).toBe('99.99 EUR');
  });

  it('fee: another mode clears the value (2 EUR ≠ 2 %); turning the fee off clears it and drops it from the request', () => {
    const emitted: Record<string, unknown>[] = [];
    component.save.subscribe((value) => emitted.push(value as unknown as Record<string, unknown>));
    choose('wallet-cash', 'acc-cash-eur', 'wallet-card', EUR);
    component.form.controls.amount.setValue('100');
    component.form.controls.transferDate.setValue('2026-09-01');
    enableFee('Fixed', '2');

    component.form.controls.feeMode.setValue('Percent');
    fixture.detectChanges();
    expect(component.form.controls.feeValue.value).toBe('');
    expect(component.feeSummary()).toBeNull();

    component.form.controls.feeValue.setValue('150');
    fixture.detectChanges();
    expect(component.form.invalid).toBe(true);
    component.form.controls.feeEnabled.setValue(false);
    fixture.detectChanges();
    expect(component.form.controls.feeValue.value).toBe('');
    expect(component.form.controls.feeValue.disabled).toBe(true);
    expect(component.form.invalid).toBe(false);
    component.submit();
    expect(emitted).toHaveLength(1);
    expect('fee' in emitted[0]).toBe(false);
  });

  it('fee: zero is no fee — the request has no fee', () => {
    const emitted: Record<string, unknown>[] = [];
    component.save.subscribe((value) => emitted.push(value as unknown as Record<string, unknown>));
    choose('wallet-cash', 'acc-cash-eur', 'wallet-card', EUR);
    component.form.controls.amount.setValue('100');
    component.form.controls.transferDate.setValue('2026-09-01');
    enableFee('Fixed', '0');

    expect(component.feeSummary()).toBeNull();
    component.submit();
    expect('fee' in emitted[0]).toBe(false);
  });

  it('fee: negative, percent of 100 or more and a malformed value are refused and not sent', () => {
    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    choose('wallet-cash', 'acc-cash-eur', 'wallet-card', EUR);
    component.form.controls.amount.setValue('100');
    component.form.controls.transferDate.setValue('2026-09-01');
    const cases: ['Fixed' | 'Percent', string, string][] = [
      ['Fixed', '-1', 'Комиссия не может быть отрицательной'],
      ['Percent', '100', 'Процент должен быть меньше 100'],
      ['Fixed', 'abc', 'Комиссия — число, например 2.50'],
    ];
    for (const [mode, value, message] of cases) {
      enableFee(mode, value);
      component.form.controls.feeValue.markAsTouched();
      expect(component.form.invalid).toBe(true);
      expect(component.feeValueError()).toBe(message);
      component.submit();
    }
    expect(emitted).toEqual([]);

    // The fee is charged on top: a fixed fee larger than the amount is valid (1 + 5 → 6 debited).
    component.form.controls.amount.setValue('1');
    enableFee('Fixed', '5');
    expect(component.feeValueError()).toBeNull();
    expect(component.form.invalid).toBe(false);
    expect(summary()['Спишется']).toBe('6 EUR');
  });

  it('fee: a conversion credits the amount at the rate (R=1.1: 100 → 110.00, 102 debited) and shows both rates; another fee changes only the debit', () => {
    getRate.mockReturnValue(of(pair(EUR, USD, '1.1')));
    choose('wallet-cash', 'acc-cash-eur', 'wallet-deposit', USD);
    component.form.controls.amount.setValue('100');
    enableFee('Fixed', '2');

    expect(component.form.controls.targetAmount.value).toBe('110.00');
    expect(summary()).toEqual({
      'Сумма перевода': '100 EUR',
      'Комиссия': '2 EUR',
      'Спишется': '102 EUR',
      'Зачислится': '110.00 USD',
      'Курс конвертации': '1 EUR = 1.1 USD',
      'С учётом комиссии': '1 EUR = 1.078431 USD',
    });

    component.form.controls.feeValue.setValue('3');
    fixture.detectChanges();
    expect(component.form.controls.targetAmount.value).toBe('110.00');
    expect(summary()['Спишется']).toBe('103 EUR');
  });

  it('fee: a typed target amount is kept when the fee changes; the own rate is T / amount; «По курсу» recomputes from the amount', () => {
    const emitted: { targetAmount?: string | null; fee?: unknown }[] = [];
    component.save.subscribe((value) => emitted.push(value));
    getRate.mockReturnValue(of(pair(EUR, USD, '1.1')));
    choose('wallet-cash', 'acc-cash-eur', 'wallet-deposit', USD);
    component.form.controls.amount.setValue('100');
    component.form.controls.transferDate.setValue('2026-09-01');
    enableFee('Fixed', '2');
    component.form.controls.targetAmount.setValue('105');
    fixture.detectChanges();

    component.form.controls.feeValue.setValue('3');
    fixture.detectChanges();
    expect(component.form.controls.targetAmount.value).toBe('105');
    expect(component.ownRateText()).toBe('Ваш курс: 1 EUR = 1.05 USD');
    expect(summary()['Курс конвертации']).toBe('1 EUR = 1.05 USD');
    expect(summary()['С учётом комиссии']).toBe('1 EUR = 1.019417 USD');

    component.submit();
    expect(emitted[0]).toEqual(expect.objectContaining({ targetAmount: '105', fee: { mode: 'Fixed', value: '3' } }));

    component.useCurrentRate();
    expect(component.form.controls.targetAmount.value).toBe('110.00');
  });

  it('fee: in the auto mode the conversion rate is the current one, not T / N of the rounded prefill (review #120 R-120-1)', () => {
    getRate.mockReturnValue(of(pair(EUR, USD, '1.083199')));
    choose('wallet-cash', 'acc-cash-eur', 'wallet-deposit', USD);
    component.form.controls.amount.setValue('99.99');
    enableFee('Percent', '2.5');

    expect(component.form.controls.targetAmount.value).toBe('108.31');
    expect(component.rateText()).toContain('1 EUR = 1.083199 USD');
    expect(summary()['Курс конвертации']).toBe('1 EUR = 1.083199 USD');
    expect(summary()['С учётом комиссии']).toBe('1 EUR = 1.056789 USD');

    // A typed amount gives its own T / N.
    component.form.controls.targetAmount.setValue('105');
    fixture.detectChanges();
    expect(summary()['Курс конвертации']).toBe('1 EUR = 1.050105 USD');
  });

  it('fee: the mode is a compact switch — the source currency and «%»; a click picks the mode and clears the value (review #120 R-120-2)', () => {
    choose('wallet-cash', 'acc-cash-eur', 'wallet-card', EUR);
    component.form.controls.amount.setValue('100');
    enableFee('Fixed', '2');
    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelector('.transfer-fee app-radio-group')).toBeNull();
    const buttons = Array.from(host.querySelectorAll<HTMLButtonElement>('.transfer-fee__mode button'));
    expect(buttons.map((button) => button.textContent?.trim())).toEqual(['EUR', '%']);
    expect(buttons.map((button) => button.getAttribute('aria-label'))).toEqual(['Сумма в EUR', '% от суммы перевода']);
    expect(buttons.map((button) => button.getAttribute('aria-pressed'))).toEqual(['true', 'false']);

    buttons[1].click();
    fixture.detectChanges();
    expect(component.form.controls.feeMode.value).toBe('Percent');
    expect(component.form.controls.feeValue.value).toBe('');
    expect(buttons.map((button) => button.getAttribute('aria-pressed'))).toEqual(['false', 'true']);
  });

  it('fee: without a rate the target amount is typed by hand and the fee is still sent', () => {
    const emitted: { targetAmount?: string | null; fee?: unknown }[] = [];
    component.save.subscribe((value) => emitted.push(value));
    getRate.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 404 })));
    choose('wallet-cash', 'acc-cash-eur', 'wallet-deposit', USD);
    component.form.controls.amount.setValue('100');
    component.form.controls.transferDate.setValue('2026-09-01');
    enableFee('Fixed', '2');
    expect(component.form.controls.targetAmount.value).toBe('');

    component.form.controls.targetAmount.setValue('105');
    fixture.detectChanges();
    component.submit();
    expect(emitted[0]).toEqual(expect.objectContaining({ targetAmount: '105', fee: { mode: 'Fixed', value: '2' } }));
  });

  it('fee: the prefill is N × R rounded to the target currency — USD 109.99, JPY 16135, KWD 33.017 (N 99.99, 2.5 % on top)', () => {
    const cases: [string, string, string, string, string][] = [
      [USD, 'USD', '1.1', '109.99', '220.00'],
      [JPY, 'JPY', '161.37', '16135', '32274'],
      [KWD, 'KWD', '0.3302', '33.017', '66.040'],
    ];
    for (const [currencyId, code, rate, expected, expectedFor200] of cases) {
      create([
        ...wallets,
        { id: 'wallet-x', name: 'Другая валюта', displayCurrencyId: currencyId, displayCurrencyCode: code, accounts: [{ id: 'acc-x', currencyId, currencyCode: code, accountingStartDate: '2026-01-01', isArchived: false }] },
      ]);
      getRate.mockReturnValue(of(pair(EUR, currencyId, rate)));
      choose('wallet-card', null, 'wallet-x', currencyId);
      component.form.controls.amount.setValue('99.99');
      enableFee('Percent', '2.5');

      expect(component.form.controls.targetAmount.value, code).toBe(expected);
      // The fee does not change T; a new amount does.
      component.form.controls.feeValue.setValue('5');
      fixture.detectChanges();
      expect(component.form.controls.targetAmount.value, code).toBe(expected);
      component.form.controls.amount.setValue('200');
      fixture.detectChanges();
      expect(component.form.controls.targetAmount.value, code).toBe(expectedFor200);
    }
  });

  it('fee: another source currency clears a fixed fee and keeps a percent (recomputed); another target keeps the fee', () => {
    choose('wallet-cash', 'acc-cash-eur', 'wallet-card', EUR);
    component.form.controls.amount.setValue('100');
    enableFee('Fixed', '2');

    choose('wallet-deposit', null, 'wallet-cash', USD);
    expect(component.form.controls.feeValue.value).toBe('');

    component.form.controls.feeMode.setValue('Percent');
    component.form.controls.feeValue.setValue('2');
    fixture.detectChanges();
    choose('wallet-card', null, 'wallet-cash', EUR);
    expect(component.form.controls.feeValue.value).toBe('2');
    expect(summary()['Комиссия']).toBe('2 EUR · 2 %');

    // Another receiver: the fee is unchanged.
    choose('wallet-card', null, 'wallet-deposit', undefined, 'move');
    expect(component.form.controls.feeValue.value).toBe('2');
    expect(summary()['Зачислится']).toBe('100 EUR');
    component.form.controls.mode.setValue('convert');
    fixture.detectChanges();
    expect(component.form.controls.feeValue.value).toBe('2');
    expect(component.form.controls.targetAmount.value).toBe('108.32');
  });

  it('fee: a late rate of the previous pair does not reach the preview', () => {
    const late = new Subject<ExchangeRatePair>();
    getRate.mockReturnValueOnce(late);
    choose('wallet-cash', 'acc-cash-eur', 'wallet-deposit', USD);
    component.form.controls.amount.setValue('100');
    enableFee('Fixed', '2');

    // The pair changes before the first rate comes: one currency now.
    choose('wallet-cash', 'acc-cash-eur', 'wallet-card', EUR);
    late.next(pair(EUR, USD, '5'));
    fixture.detectChanges();

    expect(component.isConversion()).toBe(false);
    expect(summary()['Зачислится']).toBe('100 EUR');
    expect(component.rateState()).toEqual({ status: 'none' });
  });
});
