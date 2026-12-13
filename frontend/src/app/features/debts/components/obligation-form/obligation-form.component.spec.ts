import { TestBed } from '@angular/core/testing';
import { Creditor } from '../../../../data-access/debts/debts-api.models';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { ObligationFormValue } from '../../debts.models';
import { ObligationFormComponent } from './obligation-form.component';

const creditor = { id: 'cr-1', name: 'Банк', isActive: true } as Creditor;
const usd = { id: 'usd', code: 'USD', name: 'Доллар' } as Currency;
const wallets = [
  { id: 'w-1', name: 'Карта', isArchived: false },
  { id: 'w-2', name: 'Старый', isArchived: true },
] as Wallet[];
const types = [
  { id: 't-1', name: 'Ипотека', behaviorKind: 'Expense', isActive: true },
  { id: 't-2', name: 'Зарплата', behaviorKind: 'Income', isActive: true },
  { id: 't-3', name: 'Архив', behaviorKind: 'Expense', isActive: false },
] as OperationType[];

async function create(initial: ObligationFormValue | null) {
  await TestBed.configureTestingModule({ imports: [ObligationFormComponent] }).compileComponents();
  const fixture = TestBed.createComponent(ObligationFormComponent);
  fixture.componentRef.setInput('creditors', [creditor]);
  fixture.componentRef.setInput('currencies', [usd]);
  fixture.componentRef.setInput('wallets', wallets);
  fixture.componentRef.setInput('expenseTypes', types);
  fixture.componentRef.setInput('initial', initial);
  fixture.detectChanges();
  return fixture;
}

describe('ObligationFormComponent — payment wallet and expense type (R1b)', () => {
  it('offers active wallets and active expense types only', async () => {
    const fixture = await create(null);
    const component = fixture.componentInstance;

    expect(component.walletOptions().map((wallet) => wallet.id)).toEqual(['w-1']);
    expect(component.expenseTypeOptions().map((type) => type.id)).toEqual(['t-1']);
  });

  it('keeps the current archived wallet and inactive type of an edited loan', async () => {
    const fixture = await create({
      creditorId: 'cr-1', name: 'Ипотека', currencyId: 'usd', amount: '1000', startDate: '2026-01-01',
      defaultWalletId: 'w-2', expenseOperationTypeId: 't-3',
    });
    const component = fixture.componentInstance;

    expect(component.walletOptions().map((wallet) => wallet.id)).toEqual(['w-1', 'w-2']);
    expect(component.expenseTypeOptions().map((type) => type.id)).toEqual(['t-1', 't-3']);
  });

  it('sends both fields; empty means not set', async () => {
    const fixture = await create(null);
    const component = fixture.componentInstance;
    const saved: ObligationFormValue[] = [];
    component.save.subscribe((value) => saved.push(value));

    component.form.patchValue({ creditorId: 'cr-1', name: 'Ипотека', currencyId: 'usd', amount: '1000', defaultWalletId: 'w-1' });
    component.submit();

    expect(saved[0].defaultWalletId).toBe('w-1');
    expect(saved[0].expenseOperationTypeId).toBe('');
  });
});
