import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { CreateOperationRequest, ExpenseSplitProposal, ExpenseSplitRequest } from '../../../../data-access/operations/operations-api.models';
import { OperationsApiService } from '../../../../data-access/operations/operations-api.service';
import { OperationTypeOption } from '../../operations.models';
import { OperationFormComponent, WalletOption } from './operation-form.component';

const money = (amount: string, currencyId: string) => ({ amount, currencyId });

/** 150 EUR from a wallet with 100 EUR free: 50 EUR more are covered by the USD account at 1.104. */
const proposal: ExpenseSplitProposal = {
  walletId: 'wallet-1',
  amount: money('150.00', 'c-eur'),
  parts: [
    { accountId: 'acc-eur', currencyId: 'c-eur', amount: money('-100.00', 'c-eur'), coveredAmount: money('100.00', 'c-eur'), rate: '1', free: money('100.00', 'c-eur') },
    { accountId: 'acc-usd', currencyId: 'c-usd', amount: money('-55.20', 'c-usd'), coveredAmount: money('50.00', 'c-eur'), rate: '1.104', free: money('500.00', 'c-usd') },
  ],
  uncoveredAmount: money('0', 'c-eur'),
  accountsWithoutRate: [],
  ratesAsOfDate: '2026-11-30',
};

const wallets: WalletOption[] = [
  {
    id: 'wallet-1',
    name: 'Поездка',
    currencyCode: 'EUR',
    displayCurrencyId: 'c-eur',
    accounts: [
      { id: 'acc-usd', currencyId: 'c-usd', currencyCode: 'USD', accountingStartDate: '2026-01-01', isArchived: false },
      { id: 'acc-eur', currencyId: 'c-eur', currencyCode: 'EUR', accountingStartDate: '2026-01-01', isArchived: false },
      { id: 'acc-gel', currencyId: 'c-gel', currencyCode: 'GEL', accountingStartDate: '2026-01-01', isArchived: true },
    ],
  },
];

const currencies = [
  { id: 'c-usd', code: 'USD', name: 'US Dollar' },
  { id: 'c-eur', code: 'EUR', name: 'Euro' },
  { id: 'c-gel', code: 'GEL', name: 'Lari' },
  { id: 'c-try', code: 'TRY', name: 'Lira' },
];

const operationTypes: OperationTypeOption[] = [
  { id: 'type-expense', name: 'Продукты', behaviorKindCode: 'Expense' },
  { id: 'type-income', name: 'Зарплата', behaviorKindCode: 'Income' },
];

describe('OperationFormComponent — operation currency and expense split (ADR-0012 §1, §2)', () => {
  let fixture: ComponentFixture<OperationFormComponent>;
  let component: OperationFormComponent;
  let requests: ExpenseSplitRequest[];

  beforeEach(async () => {
    requests = [];
    await TestBed.configureTestingModule({
      imports: [OperationFormComponent],
      providers: [
        {
          provide: OperationsApiService,
          useValue: {
            proposeExpenseSplit: (request: ExpenseSplitRequest) => {
              requests.push(request);
              return of(proposal);
            },
          },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(OperationFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('wallets', wallets);
    fixture.componentRef.setInput('currencies', currencies);
    fixture.componentRef.setInput('operationTypes', operationTypes);
    fixture.detectChanges();
  });

  /** The split request is debounced (300 ms). */
  const afterDebounce = () => new Promise((resolve) => setTimeout(resolve, 350));

  async function fillExpense(amount = '150.00'): Promise<void> {
    component.form.patchValue({ walletId: 'wallet-1', operationTypeId: 'type-expense', amount, operationDate: '2026-12-01' });
    await afterDebounce();
    fixture.detectChanges();
  }

  it('a chosen wallet gets the currency of its display account; its active accounts come first', () => {
    component.form.controls.walletId.setValue('wallet-1');
    expect(component.form.controls.currencyId.value).toBe('c-eur');
    expect(component.currencyOptions().map((currency) => currency.code)).toEqual(['USD', 'EUR', 'GEL', 'TRY']);
    expect(component.selectedCurrencyCode()).toBe('EUR');
    expect(component.currencyNote()).toBeNull();
  });

  it('says that a missing account is created (К1) and that an archived one is used and returned from the archive (К10 «Б»)', () => {
    component.form.controls.walletId.setValue('wallet-1');
    component.form.controls.currencyId.setValue('c-try');
    expect(component.currencyNote()).toContain('Счёта в TRY в кошельке нет');
    component.form.controls.currencyId.setValue('c-gel');
    expect(component.currencyNote()).toContain('будет возвращён из архива');
  });

  it('asks for the split of an expense once (debounced) and shows the parts', async () => {
    await fillExpense();

    expect(requests).toEqual([{ walletId: 'wallet-1', currencyId: 'c-eur', amount: '150.00', operationId: null }]);
    expect(component.showSplit()).toBe(true);
    expect(component.splitRows().map((row) => [row.currencyId, row.amount])).toEqual([
      ['c-eur', '100.00'],
      ['c-usd', '55.20'],
    ]);
  });

  it('does not ask for a split of an income', async () => {
    component.form.patchValue({ walletId: 'wallet-1', operationTypeId: 'type-income', amount: '150.00' });
    await afterDebounce();
    expect(requests).toEqual([]);
    expect(component.showSplit()).toBe(false);
  });

  it('without a corrected rate the expense is sent with its currency and without parts', async () => {
    const emitted: CreateOperationRequest[] = [];
    component.save.subscribe((value) => emitted.push(value as CreateOperationRequest));
    await fillExpense();

    component.submit();

    expect(emitted).toEqual([
      { walletId: 'wallet-1', operationTypeId: 'type-expense', amount: '150.00', operationDate: '2026-12-01', currencyId: 'c-eur' },
    ]);
  });

  it('a corrected rate recomputes the part and sends the parts explicitly (М7)', async () => {
    const emitted: CreateOperationRequest[] = [];
    component.save.subscribe((value) => emitted.push(value as CreateOperationRequest));
    await fillExpense();

    component.setRate('acc-usd', '1,2');
    expect(component.splitRows()[1]).toEqual(expect.objectContaining({ amount: '60.00', isManualRate: true }));
    component.submit();

    expect(emitted[0].parts).toEqual([{ accountId: 'acc-usd', amount: '60.00', coveredAmount: '50.00' }]);
  });

  it('an invalid rate is flagged and not applied; «reset» returns to the current rate', async () => {
    await fillExpense();
    const row = () => component.splitRows()[1];

    component.setRate('acc-usd', 'abc');
    expect(component.isRateInvalid(row())).toBe(true);
    expect(row().rate).toBe('1.104');

    component.setRate('acc-usd', '1.3');
    component.resetRate('acc-usd');
    expect(row().rate).toBe('1.104');
    expect(component.isRateInvalid(row())).toBe(false);
  });

  it('a changed amount drops the corrected rates and the stale proposal is not used for the parts', async () => {
    const emitted: CreateOperationRequest[] = [];
    component.save.subscribe((value) => emitted.push(value as CreateOperationRequest));
    await fillExpense();
    component.setRate('acc-usd', '1.2');

    component.form.controls.amount.setValue('160.00');
    component.submit();

    expect(emitted[0].parts).toBeUndefined();
  });
});
