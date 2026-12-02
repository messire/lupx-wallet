import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of, throwError } from 'rxjs';
import { HttpErrorResponse } from '@angular/common/http';
import { OperationsApiService } from '../../../data-access/operations/operations-api.service';
import { ExpenseSplitProposal, ExpenseSplitRequest, OperationPartRequest } from '../../../data-access/operations/operations-api.models';
import { ExpenseSplitPreviewComponent } from './expense-split-preview.component';

const EUR = 'c-eur';
const USD = 'c-usd';
const GBP = 'c-gbp';

/** The owner's example (docs/PROGRESS.md, «Этап 2»): 100 EUR + 100 USD in the wallet, an expense of 150 EUR. */
function ownerExample(): ExpenseSplitProposal {
  return {
    walletId: 'w-1',
    amount: { amount: '150', currencyId: EUR },
    parts: [
      { accountId: 'acc-eur', currencyId: EUR, amount: { amount: '-100', currencyId: EUR }, coveredAmount: { amount: '100', currencyId: EUR }, rate: '1', free: { amount: '100', currencyId: EUR } },
      { accountId: 'acc-usd', currencyId: USD, amount: { amount: '-54.16', currencyId: USD }, coveredAmount: { amount: '50', currencyId: EUR }, rate: '1.0832', free: { amount: '100', currencyId: USD } },
    ],
    uncoveredAmount: { amount: '0', currencyId: EUR },
    accountsWithoutRate: [],
    ratesAsOfDate: '2026-12-01',
  };
}

describe('ExpenseSplitPreviewComponent', () => {
  let fixture: ComponentFixture<ExpenseSplitPreviewComponent>;
  let component: ExpenseSplitPreviewComponent;
  let propose: ReturnType<typeof vi.fn<(request: ExpenseSplitRequest) => Observable<ExpenseSplitProposal>>>;
  let emitted: (OperationPartRequest[] | null)[];
  let validity: boolean[];

  beforeEach(async () => {
    propose = vi.fn(() => of(ownerExample()));
    await TestBed.configureTestingModule({
      imports: [ExpenseSplitPreviewComponent],
      providers: [{ provide: OperationsApiService, useValue: { proposeExpenseSplit: propose } }],
    }).compileComponents();
    fixture = TestBed.createComponent(ExpenseSplitPreviewComponent);
    component = fixture.componentInstance;
    emitted = [];
    component.partsChange.subscribe((parts) => emitted.push(parts));
    validity = [];
    component.validChange.subscribe((valid) => validity.push(valid));
    fixture.componentRef.setInput('debounceMs', 0);
    fixture.componentRef.setInput('currencies', [
      { id: EUR, code: 'EUR' },
      { id: USD, code: 'USD' },
      { id: GBP, code: 'GBP' },
    ]);
    fixture.componentRef.setInput('accounts', [
      { id: 'acc-eur', currencyId: EUR },
      { id: 'acc-usd', currencyId: USD },
      { id: 'acc-gbp', currencyId: GBP },
    ]);
  });

  async function load(amount = '150'): Promise<void> {
    fixture.componentRef.setInput('walletId', 'w-1');
    fixture.componentRef.setInput('currencyId', EUR);
    fixture.componentRef.setInput('amount', amount);
    fixture.detectChanges();
    await new Promise((resolve) => setTimeout(resolve, 0));
    fixture.detectChanges();
  }

  it('asks nothing until the wallet, currency and a positive amount are known', async () => {
    fixture.componentRef.setInput('walletId', 'w-1');
    fixture.componentRef.setInput('currencyId', EUR);
    fixture.componentRef.setInput('amount', '0');
    fixture.detectChanges();
    await new Promise((resolve) => setTimeout(resolve, 0));

    expect(propose).not.toHaveBeenCalled();
    expect(component.isVisible()).toBe(false);
  });

  const text = () => ((fixture.nativeElement as HTMLElement).textContent ?? '').replace(/\s+/g, ' ');

  it('shows how 150 EUR is taken from 100 EUR + 100 USD, and leaves the parts to the server', async () => {
    await load();

    expect(propose).toHaveBeenCalledWith({ walletId: 'w-1', currencyId: EUR, amount: '150' });
    expect(text()).toContain('−100 EUR');
    expect(text()).toContain('−54.16 USD');
    expect(text()).toContain('свободно 100 USD');
    expect(text()).toContain('покрывает 50 EUR');
    expect(text()).toContain('Курсы на 01.12.2026');
    expect(component.parts()).toBeNull();
    expect(emitted.at(-1)).toBeNull();
    expect(validity.at(-1)).toBe(true);
  });

  it('asks once the typing stops (debounce), not on every keystroke', async () => {
    fixture.componentRef.setInput('debounceMs', 30);
    fixture.componentRef.setInput('walletId', 'w-1');
    fixture.componentRef.setInput('currencyId', EUR);
    for (const amount of ['1', '15', '150']) {
      fixture.componentRef.setInput('amount', amount);
      fixture.detectChanges();
    }
    expect(propose).not.toHaveBeenCalled();

    await new Promise((resolve) => setTimeout(resolve, 60));
    expect(propose).toHaveBeenCalledTimes(1);
    expect(propose).toHaveBeenCalledWith({ walletId: 'w-1', currencyId: EUR, amount: '150' });
  });

  it('passes the edited operation to the proposal (UC-13)', async () => {
    fixture.componentRef.setInput('operationId', 'op-1');
    await load();

    expect(propose).toHaveBeenCalledWith({ walletId: 'w-1', currencyId: EUR, amount: '150', operationId: 'op-1' });
  });

  it('passes the operation date and asks again when it changes', async () => {
    fixture.componentRef.setInput('operationDate', '2026-11-20');
    await load();

    expect(propose).toHaveBeenCalledTimes(1);
    expect(propose).toHaveBeenLastCalledWith({ walletId: 'w-1', currencyId: EUR, amount: '150', operationDate: '2026-11-20' });

    fixture.componentRef.setInput('operationDate', '2026-11-25');
    fixture.detectChanges();
    await new Promise((resolve) => setTimeout(resolve, 0));

    expect(propose).toHaveBeenCalledTimes(2);
    expect(propose).toHaveBeenLastCalledWith({ walletId: 'w-1', currencyId: EUR, amount: '150', operationDate: '2026-11-25' });
  });

  it('asks without the date while it is empty or not a full date', async () => {
    fixture.componentRef.setInput('operationDate', '2026-11');
    await load();

    expect(propose).toHaveBeenLastCalledWith({ walletId: 'w-1', currencyId: EUR, amount: '150' });
  });

  it('a corrected rate makes the parts explicit with the amount at that rate (М7)', async () => {
    await load();

    component.setRate('acc-usd', '1.1');
    fixture.detectChanges();

    expect(component.parts()).toEqual([{ accountId: 'acc-usd', amount: '55.00', coveredAmount: '50' }]);
    expect(emitted.at(-1)).toEqual([{ accountId: 'acc-usd', amount: '55.00', coveredAmount: '50' }]);
    expect(text()).toContain('Вернуть текущий курс 1.0832');

    component.resetRate('acc-usd');
    fixture.detectChanges();
    expect(component.parts()).toBeNull();
  });

  it('a part above the free funds of its account is allowed, with a warning on its row (М20, К12)', async () => {
    await load();
    expect(text()).not.toContain('Больше свободного');

    component.setRate('acc-usd', '2.5');
    fixture.detectChanges();

    const warning = (fixture.nativeElement as HTMLElement).querySelector('.split__over-free');
    expect(warning?.textContent).toContain('Больше свободного на 25.00 USD — счёт уйдёт в минус или заденет резервы фондов');
    expect(component.valid()).toBe(true);
    expect(component.parts()).toEqual([{ accountId: 'acc-usd', amount: '125.00', coveredAmount: '50' }]);
  });

  it('shows converted amounts rounded to the currency, sends them unrounded (М19, К11)', async () => {
    const example = ownerExample();
    propose.mockReturnValueOnce(
      of({
        ...example,
        parts: [
          example.parts[0],
          { ...example.parts[1], amount: { amount: '-54.1648123', currencyId: USD }, coveredAmount: { amount: '50.0000000', currencyId: EUR }, rate: '1.083296246', free: { amount: '100.123456', currencyId: USD } },
        ],
        accountsWithoutRate: ['acc-gbp'],
      }),
    );
    await load();

    expect(text()).toContain('−54.16 USD');
    expect(text()).toContain('покрывает 50.00 EUR');
    expect(text()).toContain('свободно 100.12 USD');
    expect(text()).not.toContain('54.1648');
    const input = (fixture.nativeElement as HTMLElement).querySelector<HTMLInputElement>('.split__rate-input')!;
    expect(input.value).toBe('1.083296');
    expect(component.parts()).toEqual([{ accountId: 'acc-usd', amount: '54.1648123', coveredAmount: '50.0000000' }]);
  });

  it('an invalid rate is pointed out next to the field and blocks saving (R1)', async () => {
    await load();

    component.setRate('acc-usd', 'abc');
    fixture.detectChanges();

    const input = (fixture.nativeElement as HTMLElement).querySelector<HTMLInputElement>('.split__rate-input')!;
    const error = (fixture.nativeElement as HTMLElement).querySelector('.split__error')!;
    expect(error.textContent).toContain('Курс — положительное число');
    expect(input.getAttribute('aria-describedby')).toBe(error.id);
    expect(component.valid()).toBe(false);
    expect(validity.at(-1)).toBe(false);
  });

  it('labels the rate field «Курс, USD за 1 EUR»', async () => {
    await load();
    const label = (fixture.nativeElement as HTMLElement).querySelector('.split__rate-label')!;
    expect(label.textContent).toContain('Курс, USD за 1 EUR');
  });

  it('sends the proposal parts explicitly when an account without a rate is not needed (the server needs them, rate-required)', async () => {
    propose.mockReturnValueOnce(of({ ...ownerExample(), accountsWithoutRate: ['acc-gbp'] }));
    await load();

    expect(component.parts()).toEqual([{ accountId: 'acc-usd', amount: '54.16', coveredAmount: '50' }]);
    expect(text()).toContain('Нет курса к EUR для счетов GBP — они не нужны');
    expect(component.valid()).toBe(true);
  });

  it('an account without a rate gets an empty rate field; the rate is required while money is short (UC-12, C3)', async () => {
    propose.mockReturnValueOnce(
      of({
        ...ownerExample(),
        amount: { amount: '250', currencyId: EUR },
        parts: ownerExample().parts.map((part, index) => (index === 1 ? { ...part, amount: { amount: '-100', currencyId: USD }, coveredAmount: { amount: '92.32', currencyId: EUR } } : part)),
        uncoveredAmount: { amount: '57.68', currencyId: EUR },
        accountsWithoutRate: ['acc-gbp'],
      }),
    );
    await load('250');

    expect(text()).toContain('GBP');
    expect(text()).toContain('нет курса к EUR');
    expect(text()).toContain('Курс, GBP за 1 EUR');
    expect(text()).toContain('счёт EUR уйдёт в минус на 57.68 EUR');
    expect(component.valid()).toBe(false);
    // The error is said once the form tries to save.
    expect(text()).not.toContain('Укажите курс — без него');
    fixture.componentRef.setInput('showErrors', true);
    fixture.detectChanges();
    expect(text()).toContain('Укажите курс — без него денег на счетах не хватит');

    component.setRate('acc-gbp', '0.85');
    fixture.detectChanges();

    expect(component.valid()).toBe(true);
    expect(validity.at(-1)).toBe(true);
    expect(component.parts()).toEqual([
      { accountId: 'acc-usd', amount: '100', coveredAmount: '92.32' },
      { accountId: 'acc-gbp', amount: '49.03', coveredAmount: '57.68' },
    ]);
    expect(text()).toContain('−49.03 GBP');
    expect(text()).not.toContain('уйдёт в минус');
  });

  it('names a shortfall and an account that is created (К1, М6)', async () => {
    propose.mockReturnValueOnce(
      of({
        walletId: 'w-1',
        amount: { amount: '30', currencyId: EUR },
        parts: [{ accountId: null, currencyId: EUR, amount: { amount: '-30', currencyId: EUR }, coveredAmount: { amount: '30', currencyId: EUR }, rate: '1', free: { amount: '0', currencyId: EUR } }],
        uncoveredAmount: { amount: '30', currencyId: EUR },
        accountsWithoutRate: [],
        ratesAsOfDate: null,
      }),
    );
    await load('30');

    expect(text()).toContain('счёт операции (будет создан)');
    expect(text()).toContain('Денег на счетах не хватает: счёт EUR уйдёт в минус на 30 EUR');
    expect(component.parts()).toBeNull();
  });

  it('stays hidden when only the expense account is touched', async () => {
    propose.mockReturnValueOnce(
      of({
        ...ownerExample(),
        amount: { amount: '20', currencyId: EUR },
        parts: [ownerExample().parts[0]],
      }),
    );
    await load('20');

    expect(component.isVisible()).toBe(false);
    expect(component.parts()).toBeNull();
  });

  it('says the split could not be calculated and lets the server decide', async () => {
    propose.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 500 })));
    await load();

    expect(text()).toContain('сервер распределит расход сам');
    expect(component.parts()).toBeNull();
    expect(component.valid()).toBe(true);
  });
});
