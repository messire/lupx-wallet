import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { FormDraftService } from '@shared/forms/form-draft';
import { todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { flushOperationTypeTree, typeNode } from '@shared/testing/operation-types.testing';
import { Operation } from '../../../../data-access/operations/operations-api.models';
import { OperationCurrencyOption, OperationTypeOption } from '../../operations.models';
import { LAST_OPERATION_DATE_CLOCK, LAST_OPERATION_DATE_KEY, LAST_OPERATION_DATE_TTL_MS, LastExpenseChoice, LastOperationDate } from '../../last-operation-date';
import { OPERATION_FORM_DRAFT_KEY, OperationFormComponent, OperationFormDraft, WalletOption } from './operation-form.component';

const tree = [
  typeNode('food', 'Еда'),
  typeNode('cafe', 'Кафе', { parentId: 'food' }),
  typeNode('taxi', 'Такси'),
  typeNode('salary', 'Зарплата', { behaviorKind: 'Income' }),
];
const operationTypes: OperationTypeOption[] = tree.map((type) => ({ id: type.id, name: type.name, behaviorKindCode: type.behaviorKind }));

const usdWallet: WalletOption = {
  id: 'w-usd',
  name: 'Карта USD',
  currencyCode: 'USD',
  displayCurrencyId: 'c-usd',
  accounts: [{ id: 'acc-usd', currencyId: 'c-usd', currencyCode: 'USD', accountingStartDate: '2026-01-01', isArchived: false }],
};
const eurWallet: WalletOption = {
  id: 'w-eur',
  name: 'Наличные EUR',
  currencyCode: 'EUR',
  displayCurrencyId: 'c-eur',
  accounts: [{ id: 'acc-eur', currencyId: 'c-eur', currencyCode: 'EUR', accountingStartDate: '2026-01-01', isArchived: false }],
};
const wallets = [usdWallet, eurWallet];
const currencies: OperationCurrencyOption[] = [
  { id: 'c-usd', code: 'USD', name: 'US Dollar' },
  { id: 'c-eur', code: 'EUR', name: 'Euro' },
  { id: 'c-rsd', code: 'RSD', name: 'Serbian Dinar' },
];

/** The acceptance example of issue #136: yesterday's expense from a USD wallet in RSD, type «Кафе» (a subcategory). */
const rsdExpense: LastExpenseChoice = { walletId: 'w-usd', operationTypeId: 'cafe', currencyId: 'c-rsd' };

function yesterday(): string {
  const [year, month, day] = todayIsoDate().split('-').map(Number);
  return new Date(Date.UTC(year, month - 1, day - 1)).toISOString().slice(0, 10);
}

describe('OperationFormComponent — the choice of the last created expense (issue #136)', () => {
  let now: number;
  let fixture: ComponentFixture<OperationFormComponent>;
  let component: OperationFormComponent;
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    localStorage.clear();
    sessionStorage.clear();
    now = Date.now();
    await TestBed.configureTestingModule({
      imports: [OperationFormComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: LAST_OPERATION_DATE_CLOCK, useValue: () => now }],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    flushOperationTypeTree(httpMock, tree);
    httpMock.verify();
    vi.restoreAllMocks();
    localStorage.clear();
    sessionStorage.clear();
  });

  interface OpenOptions {
    wallets?: WalletOption[];
    operationTypes?: OperationTypeOption[];
    currencies?: OperationCurrencyOption[];
    presetWalletId?: string | null;
    presetKind?: 'Expense' | 'Income' | 'DeltaAdjustment' | null;
    presetDate?: string | null;
    editingOperation?: Operation | null;
    restoreDraft?: boolean;
  }

  function open(options: OpenOptions = {}): void {
    fixture = TestBed.createComponent(OperationFormComponent);
    component = fixture.componentInstance;
    const inputs: OpenOptions = { wallets, operationTypes, currencies, ...options };
    for (const [key, value] of Object.entries(inputs)) {
      fixture.componentRef.setInput(key, value);
    }
    fixture.detectChanges();
    flushOperationTypeTree(httpMock, tree);
    fixture.detectChanges();
  }

  const remember = (date: string, expense?: LastExpenseChoice) => TestBed.inject(LastOperationDate).remember(date, expense);
  const value = () => component.form.getRawValue();

  it('acceptance: yesterday’s RSD expense from a USD wallet — the next form has the date, wallet, type and currency, an empty amount', () => {
    remember(yesterday(), rsdExpense);
    open();
    expect(value()).toMatchObject({ operationDate: yesterday(), walletId: 'w-usd', operationTypeId: 'cafe', currencyId: 'c-rsd', amount: '', description: '' });
    expect(component.isExpense()).toBe(true);
    expect(component.selectedCurrencyCode()).toBe('RSD');
  });

  it('nothing is filled when no expense was created', () => {
    open();
    expect(value()).toMatchObject({ operationDate: todayIsoDate(), walletId: '', operationTypeId: '', currencyId: '' });
  });

  it('after a reload: read from localStorage alone (no value in memory)', () => {
    localStorage.setItem(
      LAST_OPERATION_DATE_KEY,
      JSON.stringify({ operationDate: '2026-12-01', savedAt: now - 60_000, expense: { ...rsdExpense, savedAt: now - 60_000 } }),
    );
    open();
    expect(value()).toMatchObject({ operationDate: '2026-12-01', walletId: 'w-usd', operationTypeId: 'cafe', currencyId: 'c-rsd' });
  });

  it('is offered for an hour: just before it ends — filled, at the hour — the usual defaults', () => {
    remember('2026-12-01', rsdExpense);
    now += LAST_OPERATION_DATE_TTL_MS - 1;
    open();
    expect(value()).toMatchObject({ walletId: 'w-usd', operationTypeId: 'cafe', currencyId: 'c-rsd' });

    fixture.destroy();
    now += 1;
    open();
    expect(value()).toMatchObject({ operationDate: todayIsoDate(), walletId: '', operationTypeId: '', currencyId: '' });
  });

  it('a record of an older version (the date only) gives the date and nothing else', () => {
    localStorage.setItem(LAST_OPERATION_DATE_KEY, JSON.stringify({ operationDate: '2026-12-01', savedAt: now }));
    open();
    expect(value()).toMatchObject({ operationDate: '2026-12-01', walletId: '', operationTypeId: '', currencyId: '' });
  });

  it('an archived wallet is not filled in (and its currency neither); the type and the date stay', () => {
    remember('2026-12-01', rsdExpense);
    open({ wallets: [{ ...usdWallet, isArchived: true }, eurWallet] });
    expect(value()).toMatchObject({ operationDate: '2026-12-01', walletId: '', currencyId: '', operationTypeId: 'cafe' });
  });

  it('a deleted wallet, an inactive type or currency: that field gets its default, the others are filled', () => {
    remember('2026-12-01', rsdExpense);
    open({ operationTypes: operationTypes.filter((type) => type.id !== 'cafe'), currencies: currencies.filter((currency) => currency.id !== 'c-rsd') });
    // The wallet stays; its currency is the wallet's default instead of the missing RSD; no type.
    expect(value()).toMatchObject({ walletId: 'w-usd', currencyId: 'c-usd', operationTypeId: '' });

    fixture.destroy();
    open({ wallets: [eurWallet] });
    expect(value()).toMatchObject({ walletId: '', currencyId: '', operationTypeId: 'cafe' });
  });

  it('the type of the latest expense wins: another type of the next expense replaces it', () => {
    remember('2026-12-01', rsdExpense);
    now += 10 * 60_000;
    remember('2026-12-01', { walletId: 'w-eur', operationTypeId: 'taxi', currencyId: 'c-eur' });
    open();
    expect(value()).toMatchObject({ walletId: 'w-eur', operationTypeId: 'taxi', currencyId: 'c-eur' });
  });

  it('an income created later neither offers the expense type nor prolongs the expense choice; its date is used', () => {
    remember('2026-12-01', rsdExpense);
    now += 50 * 60_000;
    remember('2026-12-05');
    open();
    // Within the expense hour: still the expense choice, with the income's date.
    expect(value()).toMatchObject({ operationDate: '2026-12-05', walletId: 'w-usd', operationTypeId: 'cafe', currencyId: 'c-rsd' });

    fixture.destroy();
    now += 10 * 60_000;
    open();
    // The expense hour is over (the income did not prolong it); the income's date still is within its own hour.
    expect(value()).toMatchObject({ operationDate: '2026-12-05', walletId: '', operationTypeId: '', currencyId: '' });
  });

  it('a form opened as an income gets the date only — no expense type, wallet or currency', () => {
    remember('2026-12-01', rsdExpense);
    open({ presetKind: 'Income' });
    expect(value()).toMatchObject({ operationDate: '2026-12-01', walletId: '', operationTypeId: '', currencyId: '' });
  });

  it('an explicit wallet of the opening wins: its own default currency, the remembered type and date stay', () => {
    remember('2026-12-01', rsdExpense);
    open({ presetWalletId: 'w-eur', presetKind: 'Expense' });
    expect(value()).toMatchObject({ walletId: 'w-eur', currencyId: 'c-eur', operationTypeId: 'cafe', operationDate: '2026-12-01' });
  });

  it('an explicit calendar date wins over the remembered one; the wallet, type and currency are filled', () => {
    remember('2026-12-01', rsdExpense);
    open({ presetDate: '2026-12-03', presetKind: 'Expense' });
    expect(value()).toMatchObject({ operationDate: '2026-12-03', walletId: 'w-usd', operationTypeId: 'cafe', currencyId: 'c-rsd' });
  });

  it('the draft of «Открыть справочник» wins over the remembered choice', () => {
    remember('2026-12-01', rsdExpense);
    const draft: OperationFormDraft = { kind: 'Expense', walletId: 'w-eur', operationTypeId: 'taxi', currencyId: 'c-eur', amount: '5', operationDate: '2026-11-30' };
    new FormDraftService().save(OPERATION_FORM_DRAFT_KEY, draft, '/operations');
    open({ restoreDraft: true });
    expect(value()).toMatchObject({ walletId: 'w-eur', operationTypeId: 'taxi', currencyId: 'c-eur', amount: '5', operationDate: '2026-11-30' });
  });

  it('an edited operation is not touched', () => {
    remember('2026-12-01', rsdExpense);
    const editing = {
      id: 'op-1',
      walletId: 'w-eur',
      operationTypeId: 'taxi',
      kind: 'Expense',
      amount: { amount: '10.00', currencyId: 'c-eur' },
      operationDate: '2026-11-28',
      isDeleted: false,
    } as unknown as Operation;
    open({ editingOperation: editing });
    expect(value()).toMatchObject({ walletId: 'w-eur', operationTypeId: 'taxi', currencyId: 'c-eur', operationDate: '2026-11-28' });
  });

  it('waits for the reference lists and does not overwrite what the user entered meanwhile', () => {
    remember('2026-12-01', rsdExpense);
    open({ wallets: [], operationTypes: [], currencies: [] });
    expect(value()).toMatchObject({ walletId: '', operationTypeId: '', currencyId: '' });

    // The user picks a type by hand before the lists arrive.
    component.form.controls.operationTypeId.setValue('taxi');
    component.form.controls.operationTypeId.markAsDirty();
    fixture.componentRef.setInput('operationTypes', operationTypes);
    fixture.detectChanges();
    expect(value().operationTypeId).toBe('taxi');

    // The wallets come first, the currencies later: the remembered currency is set once they are there.
    fixture.componentRef.setInput('wallets', wallets);
    fixture.detectChanges();
    expect(value()).toMatchObject({ walletId: 'w-usd', currencyId: 'c-usd' });
    fixture.componentRef.setInput('currencies', currencies);
    fixture.detectChanges();
    expect(value()).toMatchObject({ walletId: 'w-usd', currencyId: 'c-rsd' });

    // A later refresh of the lists does not apply the choice again.
    component.form.controls.walletId.setValue('w-eur');
    fixture.componentRef.setInput('wallets', [...wallets]);
    fixture.componentRef.setInput('currencies', [...currencies]);
    fixture.detectChanges();
    expect(value()).toMatchObject({ walletId: 'w-eur', currencyId: 'c-eur' });
  });

  it('a currency picked by hand before the wallets arrive is kept when the remembered wallet is filled in', () => {
    remember('2026-12-01', rsdExpense);
    open({ wallets: [], operationTypes, currencies });
    component.form.controls.currencyId.setValue('c-eur');
    component.form.controls.currencyId.markAsDirty();

    fixture.componentRef.setInput('wallets', wallets);
    fixture.detectChanges();

    expect(value()).toMatchObject({ walletId: 'w-usd', currencyId: 'c-eur' });
  });

  it('a wallet chosen by hand before the wallets arrive is kept, and the remembered currency is not applied to it', () => {
    remember('2026-12-01', rsdExpense);
    open({ wallets: [] });
    component.form.controls.walletId.setValue('w-eur');
    component.form.controls.walletId.markAsDirty();
    fixture.componentRef.setInput('wallets', wallets);
    fixture.detectChanges();
    expect(value()).toMatchObject({ walletId: 'w-eur', currencyId: 'c-eur', operationTypeId: 'cafe' });
  });

  it('choosing another wallet after the fill resets the currency to that wallet’s default', () => {
    remember('2026-12-01', rsdExpense);
    open();
    expect(value().currencyId).toBe('c-rsd');
    component.form.controls.walletId.setValue('w-eur');
    expect(value().currencyId).toBe('c-eur');
  });

  it('switching to «Доход» clears the expense type; the wallet and the currency stay', () => {
    remember('2026-12-01', rsdExpense);
    open();
    component.selectKind('Income');
    expect(value()).toMatchObject({ operationTypeId: '', walletId: 'w-usd', currencyId: 'c-rsd' });
  });

  it('lists that arrive while «Доход» is shown are applied once the user is back on «Расход»', () => {
    remember('2026-12-01', rsdExpense);
    open({ wallets: [], operationTypes: [], currencies: [] });
    component.selectKind('Income');
    fixture.componentRef.setInput('wallets', wallets);
    fixture.componentRef.setInput('operationTypes', operationTypes);
    fixture.componentRef.setInput('currencies', currencies);
    fixture.detectChanges();
    expect(value()).toMatchObject({ walletId: '', operationTypeId: '', currencyId: '' });

    component.selectKind('Expense');
    fixture.detectChanges();
    expect(value()).toMatchObject({ walletId: 'w-usd', operationTypeId: 'cafe', currencyId: 'c-rsd' });
  });

  it('the form itself never writes the choice: only a created expense does (cancel and a failure keep it)', () => {
    remember('2026-12-01', rsdExpense);
    const service = TestBed.inject(LastOperationDate);
    const spy = vi.spyOn(service, 'remember');
    open();
    component.form.patchValue({ walletId: 'w-eur', operationTypeId: 'taxi', amount: '12' });
    component.onCancel();
    expect(spy).not.toHaveBeenCalled();
    expect(service.recentExpense()).toEqual(rsdExpense);
  });
});
