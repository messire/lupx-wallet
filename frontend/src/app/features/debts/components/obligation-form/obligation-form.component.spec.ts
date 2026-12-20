import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Currency, OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { ObligationFormValue } from '../../debts.models';
import { ObligationFormComponent } from './obligation-form.component';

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
  await TestBed.configureTestingModule({ imports: [ObligationFormComponent], providers: [provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
  const fixture = TestBed.createComponent(ObligationFormComponent);
  fixture.componentRef.setInput('creditorNames', ['Альфа-Банк', 'Банк']);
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
      creditorName: 'Банк', name: 'Ипотека', currencyId: 'usd', startDate: '2026-01-01',
      defaultWalletId: 'w-2', expenseOperationTypeId: 't-3', terms: null,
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

    component.form.patchValue({ creditorName: 'Банк', name: 'Ипотека', currencyId: 'usd', defaultWalletId: 'w-1' });
    component.termsForm.patchValue({ monthlyPaymentAmount: '500', firstPaymentDate: '2027-01-31', numberOfPayments: '12' });
    component.submit();

    expect(saved[0].defaultWalletId).toBe('w-1');
    expect(saved[0].expenseOperationTypeId).toBe('');
  });
});

describe('ObligationFormComponent — creation from the monthly payment (#121, ADR-0026 §2)', () => {
  it('has no total field: creating sends the payment and exactly the chosen term variant', async () => {
    const fixture = await create(null);
    const component = fixture.componentInstance;
    const saved: ObligationFormValue[] = [];
    component.save.subscribe((value) => saved.push(value));
    expect((fixture.nativeElement as HTMLElement).textContent).not.toContain('Сумма к погашению');

    component.form.patchValue({ creditorName: 'Банк', name: 'Ипотека', currencyId: 'usd' });
    component.termsForm.patchValue({ monthlyPaymentAmount: '500', firstPaymentDate: '2027-01-31', termMode: 'last', lastPaymentDate: '2027-04-15' });
    component.termsForm.controls.numberOfPayments.updateValueAndValidity();
    component.termsForm.controls.lastPaymentDate.updateValueAndValidity();
    component.submit();

    expect(saved[0].terms).toEqual({ monthlyPaymentAmount: '500', firstPaymentDate: '2027-01-31', lastPaymentDate: '2027-04-15' });
    expect(saved[0].startDate).toBe('');
  });

  it('does not submit without the term of the chosen variant', async () => {
    const fixture = await create(null);
    const component = fixture.componentInstance;
    const saved: ObligationFormValue[] = [];
    component.save.subscribe((value) => saved.push(value));

    component.form.patchValue({ creditorName: 'Банк', name: 'Ипотека', currencyId: 'usd' });
    component.termsForm.patchValue({ monthlyPaymentAmount: '500', numberOfPayments: '0' });
    component.submit();

    expect(saved).toEqual([]);
  });

  it('editing sends details only: no terms, the start date is kept', async () => {
    const fixture = await create({
      creditorName: 'Банк', name: 'Ипотека', currencyId: 'usd', startDate: '2026-01-01',
      defaultWalletId: '', expenseOperationTypeId: '', terms: null,
    });
    const component = fixture.componentInstance;
    const saved: ObligationFormValue[] = [];
    component.save.subscribe((value) => saved.push(value));

    component.submit();

    expect(saved[0]).toMatchObject({ startDate: '2026-01-01', terms: null });
  });
});

describe('ObligationFormComponent — creditor as text with suggestions (#140)', () => {
  it('accepts a new name without extra steps, trims it and offers saved names', async () => {
    const fixture = await create(null);
    const component = fixture.componentInstance;
    const saved: ObligationFormValue[] = [];
    component.save.subscribe((value) => saved.push(value));
    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelector('app-suggest-input[data-testid="loan-creditor-name"]')).not.toBeNull();
    expect(host.textContent).not.toContain('добавить кредитора');

    component.form.patchValue({ creditorName: '  Новый кредитор ', name: 'Ипотека', currencyId: 'usd' });
    component.termsForm.patchValue({ monthlyPaymentAmount: '500', firstPaymentDate: '2027-01-31', numberOfPayments: '12' });
    component.submit();

    expect(saved[0].creditorName).toBe('Новый кредитор');
  });

  it('picks a suggestion with the keyboard', async () => {
    const fixture = await create(null);
    const input = (fixture.nativeElement as HTMLElement).querySelector<HTMLInputElement>('[data-testid="loan-creditor-name"] input')!;
    input.dispatchEvent(new Event('focus'));
    input.value = 'бан';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    const options = document.querySelectorAll('[role="option"]');
    expect(Array.from(options).map((option) => option.textContent?.trim())).toEqual(['Альфа-Банк', 'Банк']);

    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown' }));
    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown' }));
    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    fixture.detectChanges();

    expect(fixture.componentInstance.form.controls.creditorName.value).toBe('Банк');
  });

  it('rejects an empty name and one longer than 200 characters after trim', async () => {
    const fixture = await create(null);
    const control = fixture.componentInstance.form.controls.creditorName;

    control.setValue('   ');
    control.markAsTouched();
    expect(fixture.componentInstance.creditorError()).toBe('Укажите кредитора');

    control.setValue(' ' + 'Б'.repeat(200) + ' ');
    expect(control.valid).toBe(true);

    control.setValue('Б'.repeat(201));
    expect(fixture.componentInstance.creditorError()).toBe('Не длиннее 200 символов');
  });

  it('shows the stored name of an edited loan', async () => {
    const fixture = await create({
      creditorName: 'Старый банк', name: 'Ипотека', currencyId: 'usd', startDate: '2026-01-01',
      defaultWalletId: '', expenseOperationTypeId: '', terms: null,
    });
    expect(fixture.componentInstance.form.controls.creditorName.value).toBe('Старый банк');
  });
});
