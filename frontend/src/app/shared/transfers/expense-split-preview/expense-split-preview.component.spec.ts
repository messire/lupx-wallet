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

  it('shows how 150 EUR is taken from 100 EUR + 100 USD, and leaves the parts to the server', async () => {
    await load();

    expect(propose).toHaveBeenCalledWith({ walletId: 'w-1', currencyId: EUR, amount: '150' });
    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Со счёта EUR: 100 EUR');
    expect(text).toContain('Со счёта USD: 54.16 USD');
    expect(text).toContain('за 50 EUR, свободно 100 USD');
    expect(text).toContain('Курсы на 01.12.2026');
    expect(component.parts()).toBeNull();
    expect(emitted.at(-1)).toBeNull();
  });

  it('a corrected rate makes the parts explicit with the amount at that rate (М7)', async () => {
    await load();

    component.setManualRate('acc-usd', '1.1');
    fixture.detectChanges();

    expect(component.parts()).toEqual([{ accountId: 'acc-usd', amount: '55.00', coveredAmount: '50' }]);
    expect(emitted.at(-1)).toEqual([{ accountId: 'acc-usd', amount: '55.00', coveredAmount: '50' }]);
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('вручную');

    // An invalid rate is pointed out and does not change the parts.
    component.setManualRate('acc-usd', 'abc');
    fixture.detectChanges();
    expect(component.rateError(ownerExample().parts[1])).toContain('Курс');
    expect(component.parts()).toBeNull();
  });

  it('sends the proposal parts explicitly when an account has no rate (the server needs them, rate-required)', async () => {
    propose.mockReturnValueOnce(of({ ...ownerExample(), accountsWithoutRate: ['acc-gbp'] }));
    await load();

    expect(component.parts()).toEqual([{ accountId: 'acc-usd', amount: '54.16', coveredAmount: '50' }]);
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Нет курса к EUR — не участвуют счета: GBP');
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

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Счёт EUR будет создан: 30 EUR');
    expect(text).toContain('Денег на счетах не хватает на 30 EUR — счёт EUR уйдёт в минус');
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

    expect(component.isVisible()).toBe(true);
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('сервер распределит его сам');
    expect(component.parts()).toBeNull();
  });
});
