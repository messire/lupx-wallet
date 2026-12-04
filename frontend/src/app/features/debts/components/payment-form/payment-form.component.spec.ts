import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { ExpenseSplitPreviewComponent } from '@shared/transfers/expense-split-preview/expense-split-preview.component';
import { of } from 'rxjs';
import { OperationsApiService } from '../../../../data-access/operations/operations-api.service';
import { PaymentCreateRequest } from '../../../../data-access/debts/debts-api.models';
import { PaymentWalletOption } from '../../debts.models';
import { PaymentFormComponent } from './payment-form.component';

describe('PaymentFormComponent', () => {
  let fixture: ComponentFixture<PaymentFormComponent>;
  let component: PaymentFormComponent;
  let emitted: PaymentCreateRequest | undefined;

  function create(defaultAmount: string | null = null, wallets: PaymentWalletOption[] = [{ id: 'w-1', name: 'Карта', currencyId: 'c-rub', accountingStartDate: '2026-03-01' }]): void {
    fixture = TestBed.createComponent(PaymentFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('wallets', wallets);
    fixture.componentRef.setInput('currencyId', 'c-rub');
    fixture.componentRef.setInput('operationTypes', [{ id: 'ot-1', name: 'Долги', behaviorKind: 'Expense', isActive: true }]);
    fixture.componentRef.setInput('remainingAmount', '90000.00');
    fixture.componentRef.setInput('currencyCode', 'RUB');
    fixture.componentRef.setInput('defaultAmount', defaultAmount);
    emitted = undefined;
    component.save.subscribe((value) => (emitted = value));
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [PaymentFormComponent],
      providers: [{ provide: OperationsApiService, useValue: { proposeExpenseSplit: vi.fn(() => of(null)) } }],
    }).compileComponents();
  });

  it('preselects the only wallet and type and prefills the default amount', () => {
    create('15000.00');
    expect(component.form.controls.walletId.value).toBe('w-1');
    expect(component.form.controls.operationTypeId.value).toBe('ot-1');
    expect(component.form.controls.amount.value).toBe('15000.00');
  });

  it('rejects an amount above the remaining one', () => {
    create();
    component.form.controls.amount.setValue('90000.01');
    component.submit();

    expect(emitted).toBeUndefined();
    expect(component.amountError()).toContain('не может превышать остаток');
  });

  it('rejects a date before the wallet accounting start', () => {
    create();
    component.form.patchValue({ amount: '100.00', paymentDate: '2026-02-28' });
    fixture.detectChanges();
    component.submit();

    expect(emitted).toBeUndefined();
    expect(component.form.controls.paymentDate.hasError('tooEarly')).toBe(true);
    // No account of the loan currency yet: the bound is the wallet's (the new account gets its date, N3).
    expect(component.dateError()).toBe('Дата не может быть раньше 01.03.2026 — начала учёта кошелька');
  });

  it('does not save while the split preview has an invalid or missing rate (UC-12, R1)', () => {
    create();
    component.form.patchValue({ amount: '100.00', paymentDate: '2026-11-01' });
    component.onSplitValidChange(false);
    component.submit();
    expect(emitted).toBeUndefined();
    expect(component.submitAttempted()).toBe(true);

    component.onSplitValidChange(true);
    component.submit();
    expect(emitted).toBeDefined();
  });

  it('emits the payment with a trimmed amount equal to the remaining one', () => {
    create();
    component.form.patchValue({ amount: ' 90000.00 ', paymentDate: '2026-11-01' });
    component.submit();

    expect(emitted).toEqual({ walletId: 'w-1', operationTypeId: 'ot-1', amount: '90000.00', paymentDate: '2026-11-01' });
  });

  it('takes a wallet of another currency, says the loan currency account is created and bounds the date by it (К9)', () => {
    const usdWallet: PaymentWalletOption = {
      id: 'w-usd',
      name: 'Доллары',
      currencyId: 'c-usd',
      accountingStartDate: '2026-01-01',
      accounts: [{ id: 'acc-usd', currencyId: 'c-usd', accountingStartDate: '2026-01-01', isArchived: false }],
    };
    const mixWallet: PaymentWalletOption = {
      id: 'w-mix',
      name: 'Наличные',
      currencyId: 'c-usd',
      accountingStartDate: '2026-01-01',
      accounts: [
        { id: 'acc-usd2', currencyId: 'c-usd', accountingStartDate: '2026-01-01', isArchived: false },
        { id: 'acc-rub', currencyId: 'c-rub', accountingStartDate: '2026-05-01', isArchived: true },
      ],
    };
    create(null, [usdWallet, mixWallet]);
    component.form.controls.walletId.setValue('w-usd');
    fixture.detectChanges();
    expect(component.walletHint()).toBe('Счёта в RUB в кошельке нет — он будет создан при платеже');
    expect(component.minDate()).toBe('2026-01-01');

    component.form.controls.walletId.setValue('w-mix');
    fixture.detectChanges();
    expect(component.walletHint()).toBe('Счёт RUB этого кошелька в архиве — он будет возвращён из архива, платёж запишется на него');
    expect(component.minDate()).toBe('2026-05-01');
  });

  it('sends explicit parts from the split preview', () => {
    create();
    component.onPartsChange([{ accountId: 'acc-usd', amount: '10', coveredAmount: '900' }]);
    component.form.patchValue({ amount: '100.00', paymentDate: '2026-11-01' });
    component.submit();

    expect(emitted).toEqual({
      walletId: 'w-1',
      operationTypeId: 'ot-1',
      amount: '100.00',
      paymentDate: '2026-11-01',
      parts: [{ accountId: 'acc-usd', amount: '10', coveredAmount: '900' }],
    });
  });

  it('gives the split preview the payment date and follows its changes', () => {
    create();
    const preview = () => fixture.debugElement.query(By.directive(ExpenseSplitPreviewComponent)).componentInstance as ExpenseSplitPreviewComponent;
    expect(preview().operationDate()).toBe(component.form.controls.paymentDate.value);

    component.form.controls.paymentDate.setValue('2026-11-01');
    fixture.detectChanges();
    expect(preview().operationDate()).toBe('2026-11-01');
  });
});
