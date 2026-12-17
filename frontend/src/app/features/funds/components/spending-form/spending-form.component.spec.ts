import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { ExpenseSplitPreviewComponent } from '@shared/transfers/expense-split-preview/expense-split-preview.component';
import { of, throwError } from 'rxjs';
import { ExchangeRatesApiService } from '../../../../data-access/exchange-rates/exchange-rates-api.service';
import { FundSpendingRequest } from '../../../../data-access/funds/funds-api.models';
import { OperationsApiService } from '../../../../data-access/operations/operations-api.service';
import { todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { SpendingWalletOption } from '../../funds.models';
import { SpendingFormComponent } from './spending-form.component';

const RUB = 'c-rub';
const USD = 'c-usd';

function wallet(id: string, name: string, reserved?: string, currencyId = RUB): SpendingWalletOption {
  return { id, name, accountingStartDate: '2026-03-01', accounts: [{ id: `acc-${id}`, currencyId, accountingStartDate: '2026-03-01', isArchived: false }], reserved };
}

describe('SpendingFormComponent', () => {
  let fixture: ComponentFixture<SpendingFormComponent>;
  let component: SpendingFormComponent;
  let emitted: FundSpendingRequest | undefined;
  let getRate: ReturnType<typeof vi.fn>;
  let proposeExpenseSplit: ReturnType<typeof vi.fn>;
  let descriptionSuggestions: ReturnType<typeof vi.fn>;

  function create(wallets: SpendingWalletOption[] = [wallet('w-1', 'Карта')]): void {
    fixture = TestBed.createComponent(SpendingFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('wallets', wallets);
    fixture.componentRef.setInput('operationTypes', [{ id: 'ot-1', name: 'Отпуск', behaviorKind: 'Expense', isActive: true }]);
    fixture.componentRef.setInput('remainingAmount', '750.00');
    fixture.componentRef.setInput('fundCurrencyId', RUB);
    fixture.componentRef.setInput('currencyCode', 'RUB');
    fixture.componentRef.setInput('currencies', [
      { id: RUB, code: 'RUB', name: 'Рубль' },
      { id: USD, code: 'USD', name: 'Доллар' },
    ]);
    emitted = undefined;
    component.save.subscribe((value) => (emitted = value));
    fixture.detectChanges();
  }

  beforeEach(async () => {
    getRate = vi.fn(() => of({ fromCurrencyId: USD, toCurrencyId: RUB, rate: '90', ratesAsOfDate: '2026-12-01', source: 'Frankfurter', isCross: false }));
    proposeExpenseSplit = vi.fn(() => of(null));
    descriptionSuggestions = vi.fn(() => of(['Билеты']));
    await TestBed.configureTestingModule({
      imports: [SpendingFormComponent],
      providers: [
        { provide: ExchangeRatesApiService, useValue: { getRate } },
        { provide: OperationsApiService, useValue: { proposeExpenseSplit, descriptionSuggestions } },
      ],
    }).compileComponents();
  });

  it('preselects the only wallet, the type and the fund currency, leaves the amount empty and dates the expense today', () => {
    create();
    expect(component.form.controls.walletId.value).toBe('w-1');
    expect(component.form.controls.operationTypeId.value).toBe('ot-1');
    expect(component.form.controls.currencyId.value).toBe(RUB);
    expect(component.isOtherCurrency()).toBe(false);
    expect(component.form.controls.amount.value).toBe('');
    expect(component.form.controls.spendingDate.value).toBe(todayIsoDate());
    expect(fixture.nativeElement.textContent).toContain('Осталось до цели: 750.00 RUB');
  });

  it('preselects the wallet holding the fund reserve (the largest one) and shows the reserve in its label', () => {
    create([wallet('w-1', 'Карта', '0'), wallet('w-2', 'Наличные', '50.00'), wallet('w-3', 'Вклад', '200.00', USD)]);
    expect(component.form.controls.walletId.value).toBe('w-3');
    expect(component.walletLabel(wallet('w-3', 'Вклад', '200.00'))).toBe('Вклад — резерв 200.00 RUB');
    expect(component.walletLabel(wallet('w-1', 'Карта', '0'))).toBe('Карта');
  });

  it('leaves the wallet empty when there are several and none holds a reserve', () => {
    create([wallet('w-1', 'Карта'), wallet('w-2', 'Наличные')]);
    expect(component.form.controls.walletId.value).toBe('');
  });

  it('rejects an amount above what is left of the goal', () => {
    create();
    component.form.controls.amount.setValue('750.01');
    component.submit();

    expect(emitted).toBeUndefined();
    expect(component.amountError()).toContain('не может превышать остаток');
  });

  it('rejects a date before the accounting start of the account', () => {
    create();
    component.form.patchValue({ amount: '100.00', spendingDate: '2026-02-28' });
    fixture.detectChanges();
    component.submit();

    expect(emitted).toBeUndefined();
    expect(component.form.controls.spendingDate.hasError('tooEarly')).toBe(true);
    expect(component.dateError()).toBe('Дата не может быть раньше 01.03.2026 — начала учёта счёта');
  });

  it('emits the expense in the fund currency with a trimmed amount, without currency, rate or parts', () => {
    create();
    component.form.patchValue({ amount: ' 750.00 ', spendingDate: '2026-11-01' });
    component.submit();

    expect(emitted).toEqual({ walletId: 'w-1', operationTypeId: 'ot-1', amount: '750.00', spendingDate: '2026-11-01' });
  });

  it('critic N8: sends the trimmed description of the expense and suggests the ones of its type after focus', () => {
    create();
    expect(descriptionSuggestions).not.toHaveBeenCalled();
    component.onDescriptionFocused();
    expect(descriptionSuggestions).toHaveBeenCalledWith('ot-1', '');
    expect(component.descriptionSuggestions()).toEqual(['Билеты']);
    component.form.patchValue({ amount: '10', spendingDate: '2026-11-01', description: '  Билеты в Рим ' });
    component.submit();

    expect(emitted).toEqual({ walletId: 'w-1', operationTypeId: 'ot-1', amount: '10', spendingDate: '2026-11-01', description: 'Билеты в Рим' });
  });

  it('critic N8: blocks a description longer than 255 characters', () => {
    create();
    component.form.patchValue({ amount: '10', description: 'я'.repeat(256) });
    component.submit();

    expect(emitted).toBeUndefined();
    expect(component.descriptionError()).toBe('Не длиннее 255 символов — сейчас 256');
  });

  it('converts an expense in another currency by the current rate and checks the remaining in the fund currency (М8)', () => {
    create();
    component.form.controls.currencyId.setValue(USD);
    component.form.controls.amount.setValue('8');
    fixture.detectChanges();

    expect(getRate).toHaveBeenCalledWith(USD, RUB);
    expect(component.isOtherCurrency()).toBe(true);
    expect(component.convertedAmount()).toBe('720.00');
    expect(component.convertedText()).toContain('В валюте фонда: 720.00 RUB (по текущему курсу');
    expect(component.manualRateHint()).toBe('Пусто — по текущему курсу: 1 USD = 90 RUB на 01.12.2026');
    expect(component.currencyHint()).toBe('Счёта в USD в кошельке нет — он будет создан');

    component.form.controls.amount.setValue('9');
    fixture.detectChanges();
    expect(component.form.controls.amount.hasError('moreThanRemaining')).toBe(true);
    component.form.controls.amount.markAsTouched();
    expect(component.amountError()).toContain('В пересчёте сумма больше остатка до цели');
  });

  it('sends the currency and the manual rate; the manual rate drives the conversion', () => {
    create();
    component.form.patchValue({ currencyId: USD });
    component.form.patchValue({ amount: '9', manualRate: '80', spendingDate: '2026-11-01' });
    fixture.detectChanges();

    expect(component.convertedAmount()).toBe('720.00');
    expect(component.convertedText()).toContain('по вашему курсу');
    component.submit();

    expect(emitted).toEqual({ walletId: 'w-1', operationTypeId: 'ot-1', amount: '9', spendingDate: '2026-11-01', currencyId: USD, manualRate: '80' });
  });

  it('requires a manual rate when there is no current rate (the server answers rate-required otherwise)', () => {
    getRate.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 404 })));
    create();
    component.form.controls.currencyId.setValue(USD);
    component.form.patchValue({ amount: '5', spendingDate: '2026-11-01' });
    fixture.detectChanges();

    expect(component.form.controls.manualRate.hasError('rateRequired')).toBe(true);
    component.submit();
    expect(emitted).toBeUndefined();
    expect(component.manualRateError()).toBe('Курса USD → RUB нет — укажите его');
  });

  it('sends explicit parts from the split preview', () => {
    create();
    component.onPartsChange([{ accountId: 'acc-usd', amount: '10', coveredAmount: '900' }]);
    component.form.patchValue({ amount: '100', spendingDate: '2026-11-01' });
    component.submit();

    expect(emitted?.parts).toEqual([{ accountId: 'acc-usd', amount: '10', coveredAmount: '900' }]);
  });

  it('gives the split preview the expense date and follows its changes', () => {
    create();
    const preview = () => fixture.debugElement.query(By.directive(ExpenseSplitPreviewComponent)).componentInstance as ExpenseSplitPreviewComponent;
    expect(preview().operationDate()).toBe(todayIsoDate());

    component.form.controls.spendingDate.setValue('2026-11-01');
    fixture.detectChanges();
    expect(preview().operationDate()).toBe('2026-11-01');
  });
});
