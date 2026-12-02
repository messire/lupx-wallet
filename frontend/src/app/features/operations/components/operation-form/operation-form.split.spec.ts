import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { ExpenseSplitPreviewComponent } from '@shared/transfers/expense-split-preview/expense-split-preview.component';
import { of } from 'rxjs';
import { CreateOperationRequest, ExpenseSplitProposal, ExpenseSplitRequest, Operation } from '../../../../data-access/operations/operations-api.models';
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
    nextProposal = null;
    await TestBed.configureTestingModule({
      imports: [OperationFormComponent],
      providers: [
        {
          provide: OperationsApiService,
          useValue: {
            proposeExpenseSplit: (request: ExpenseSplitRequest) => {
              requests.push(request);
              return of(nextProposal ?? proposal);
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

  let nextProposal: ExpenseSplitProposal | null = null;

  async function fillExpense(amount = '150.00'): Promise<void> {
    component.form.patchValue({ walletId: 'wallet-1', operationTypeId: 'type-expense', amount, operationDate: '2026-12-01' });
    fixture.detectChanges();
    await afterDebounce();
    fixture.detectChanges();
  }

  const preview = () => fixture.debugElement.query(By.directive(ExpenseSplitPreviewComponent))?.componentInstance as ExpenseSplitPreviewComponent | undefined;
  const text = () => ((fixture.nativeElement as HTMLElement).textContent ?? '').replace(/\s+/g, ' ');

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

  it('asks for the split of an expense once (debounced) through the shared preview and shows the parts', async () => {
    await fillExpense();

    expect(requests).toEqual([{ walletId: 'wallet-1', currencyId: 'c-eur', amount: '150.00', operationDate: '2026-12-01' }]);
    expect(preview()?.isVisible()).toBe(true);
    expect(text()).toContain('−100.00 EUR');
    expect(text()).toContain('−55.20 USD');
    expect(text()).toContain('покрывает 50.00 EUR');
    expect(text()).toContain('Курсы на 30.11.2026');
  });

  it('asks for the split again when the operation date changes', async () => {
    await fillExpense();

    component.form.controls.operationDate.setValue('2026-11-15');
    fixture.detectChanges();
    await afterDebounce();

    expect(requests).toEqual([
      { walletId: 'wallet-1', currencyId: 'c-eur', amount: '150.00', operationDate: '2026-12-01' },
      { walletId: 'wallet-1', currencyId: 'c-eur', amount: '150.00', operationDate: '2026-11-15' },
    ]);
  });

  it('drops corrected parts computed for another date: the server splits by itself then', async () => {
    const emitted: CreateOperationRequest[] = [];
    component.save.subscribe((value) => emitted.push(value as CreateOperationRequest));
    await fillExpense();
    preview()!.setRate('acc-usd', '1,2');
    fixture.detectChanges();

    component.form.controls.operationDate.setValue('2026-11-15');
    component.submit();

    expect(emitted[0].parts).toBeUndefined();
    expect(emitted[0].operationDate).toBe('2026-11-15');
  });

  it('does not ask for a split of an income', async () => {
    component.form.patchValue({ walletId: 'wallet-1', operationTypeId: 'type-income', amount: '150.00' });
    fixture.detectChanges();
    await afterDebounce();
    expect(requests).toEqual([]);
    expect(preview()).toBeUndefined();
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

    preview()!.setRate('acc-usd', '1,2');
    fixture.detectChanges();
    expect(text()).toContain('−60.00 USD');
    component.submit();

    expect(emitted[0].parts).toEqual([{ accountId: 'acc-usd', amount: '60.00', coveredAmount: '50.00' }]);
  });

  it('an invalid rate blocks «Создать» (R1); «reset» returns to the current rate', async () => {
    const emitted: CreateOperationRequest[] = [];
    component.save.subscribe((value) => emitted.push(value as CreateOperationRequest));
    await fillExpense();

    preview()!.setRate('acc-usd', 'abc');
    fixture.detectChanges();
    expect(component.isSplitBlocking()).toBe(true);
    const submitButton = (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>('button[type="submit"]')!;
    expect(submitButton.disabled).toBe(true);
    component.submit();
    expect(emitted).toEqual([]);

    preview()!.resetRate('acc-usd');
    fixture.detectChanges();
    expect(component.isSplitBlocking()).toBe(false);
  });

  it('an account without a rate asks for the rate; with it the account covers the rest (UC-12, C3)', async () => {
    nextProposal = {
      ...proposal,
      amount: money('600.00', 'c-eur'),
      parts: [proposal.parts[0], { ...proposal.parts[1], amount: money('-500.00', 'c-usd'), coveredAmount: money('452.90', 'c-eur') }],
      uncoveredAmount: money('47.10', 'c-eur'),
      accountsWithoutRate: ['acc-gel'],
    };
    const archivedGelActive = [{ ...wallets[0], accounts: wallets[0].accounts!.map((account) => ({ ...account, isArchived: false })) }];
    fixture.componentRef.setInput('wallets', archivedGelActive);
    const emitted: CreateOperationRequest[] = [];
    component.save.subscribe((value) => emitted.push(value as CreateOperationRequest));
    await fillExpense('600.00');

    expect(text()).toContain('Курс, GEL за 1 EUR');
    expect(text()).toContain('Укажите курс — без него денег на счетах не хватит');
    expect(component.isSplitBlocking()).toBe(true);
    component.submit();
    expect(emitted).toEqual([]);

    preview()!.setRate('acc-gel', '3');
    fixture.detectChanges();
    expect(component.isSplitBlocking()).toBe(false);
    component.submit();

    expect(emitted[0].parts).toEqual([
      { accountId: 'acc-usd', amount: '500.00', coveredAmount: '452.90' },
      { accountId: 'acc-gel', amount: '141.30', coveredAmount: '47.10' },
    ]);
  });

  it('a changed amount drops the corrected rates and the stale proposal is not used for the parts', async () => {
    const emitted: CreateOperationRequest[] = [];
    component.save.subscribe((value) => emitted.push(value as CreateOperationRequest));
    await fillExpense();
    preview()!.setRate('acc-usd', '1.2');
    fixture.detectChanges();

    component.form.controls.amount.setValue('160.00');
    component.submit();

    expect(emitted[0].parts).toBeUndefined();
  });

  it('an edited operation is left out of the proposal (UC-13)', async () => {
    fixture.componentRef.setInput('editingOperation', {
      id: 'op-1',
      walletId: 'wallet-1',
      operationTypeId: 'type-expense',
      amount: money('150.00', 'c-eur'),
      operationDate: '2026-12-01',
    } as unknown as Operation);
    fixture.detectChanges();
    await afterDebounce();
    fixture.detectChanges();

    expect(requests.at(-1)).toEqual({ walletId: 'wallet-1', currencyId: 'c-eur', amount: '150.00', operationId: 'op-1', operationDate: '2026-12-01' });
  });
});
