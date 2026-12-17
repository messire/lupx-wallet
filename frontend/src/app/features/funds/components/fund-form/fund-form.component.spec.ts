import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Fund, FundWriteRequest } from '../../../../data-access/funds/funds-api.models';
import { FundFormComponent } from './fund-form.component';

const money = (amount: string) => ({ amount, currencyId: 'c-rub' });

describe('FundFormComponent', () => {
  let fixture: ComponentFixture<FundFormComponent>;
  let component: FundFormComponent;
  let emitted: FundWriteRequest | undefined;

  function create(fund: Partial<Fund> | null = null): void {
    fixture = TestBed.createComponent(FundFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('currencies', [{ id: 'c-rub', code: 'RUB', name: 'Рубль' }]);
    fixture.componentRef.setInput('fund', fund);
    emitted = undefined;
    component.save.subscribe((value) => (emitted = value));
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [FundFormComponent] }).compileComponents();
  });

  it('requires the type on create and sends a goal without a creditor, start date or loan link', () => {
    create();
    component.form.patchValue({ name: ' Отпуск ', targetAmount: '1000.00', currencyId: 'c-rub', creditorName: 'Иван' });
    component.submit();
    expect(emitted).toBeUndefined();
    expect(component.kindError()).toBe('Выберите тип');

    component.form.patchValue({ kind: 'Goal' });
    component.submit();
    expect(emitted).toEqual({
      kind: 'Goal',
      name: 'Отпуск',
      targetAmount: '1000.00',
      currencyId: 'c-rub',
      creditorName: null,
      targetDate: null,
      priority: 0,
      strategy: 'Manual',
      contribution: null,
    });
    const text = fixture.nativeElement.textContent as string;
    expect(text).not.toContain('Дата начала');
    expect(text).not.toContain('На погашение кредита');
  });

  it('shows the creditor and the debt labels only for a debt', () => {
    create();
    component.form.patchValue({ kind: 'Debt' });
    fixture.detectChanges();
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Кредитор');
    expect(text).toContain('Сумма долга');
    expect(text).toContain('Срок возврата');

    component.form.patchValue({ name: 'Долг Ивану', targetAmount: '500.00', currencyId: 'c-rub', creditorName: ' Иван ' });
    component.submit();
    expect(emitted).toMatchObject({ kind: 'Debt', creditorName: 'Иван' });
    expect(emitted).not.toHaveProperty('startDate');
    expect(emitted).not.toHaveProperty('linkedLoanId');

    component.form.patchValue({ kind: 'Goal' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).not.toContain('Кредитор');
  });

  it('fills the edited debt and locks the currency once it has expenses against the goal', () => {
    create({
      id: 'f-1',
      kind: 'Debt',
      name: 'Долг Ивану',
      currencyId: 'c-rub',
      targetAmount: money('500.00'),
      creditorName: 'Иван',
      startDate: '2026-05-01',
      linkedLoanId: null,
      hasAllocationHistory: false,
      hasSpendings: true,
    });
    expect(component.form.getRawValue()).toMatchObject({ kind: 'Debt', creditorName: 'Иван' });
    expect(component.currencyLocked()).toBe(true);
    expect(component.form.controls.currencyId.disabled).toBe(true);
  });

  it('lets an unclassified fund be saved without a type (kind omitted) and keeps its creditor visible', () => {
    create({ id: 'f-1', kind: 'Unclassified', name: 'Старый', currencyId: 'c-rub', targetAmount: money('100'), creditorName: 'Иван', hasAllocationHistory: false, hasSpendings: false });
    expect(component.kindError()).toBeNull();
    component.submit();
    expect(emitted).not.toHaveProperty('kind');
    expect(emitted).toMatchObject({ creditorName: 'Иван' });
  });

  it('offers only «Накопление» for a legacy loan-linked fund and never sends the link', () => {
    create({ id: 'f-1', kind: 'Unclassified', name: 'На кредит', currencyId: 'c-rub', targetAmount: money('100'), linkedLoanId: 'l-1', hasAllocationHistory: false, hasSpendings: false });
    expect(component.kinds().map((k) => k.value)).toEqual(['Goal']);
    component.form.patchValue({ kind: 'Goal' });
    component.submit();
    expect(emitted).toMatchObject({ kind: 'Goal' });
    expect(emitted).not.toHaveProperty('linkedLoanId');
  });

  it('sends the deadline strategy with its account, day and start; no amount outside Fixed', () => {
    create();
    fixture.componentRef.setInput('accountOptions', [{ walletId: 'w-1', currencyId: 'c-rub', label: 'Карта · RUB' }]);
    component.form.patchValue({
      kind: 'Goal',
      name: 'Отпуск',
      targetAmount: '1200',
      currencyId: 'c-rub',
      targetDate: '2027-02-28',
      priority: '10',
      strategy: 'Deadline',
      account: 'w-1|c-rub',
      day: '15',
      amount: '999',
      contributionStartDate: '2027-01-01',
    });
    component.submit();
    expect(emitted).toMatchObject({
      targetDate: '2027-02-28',
      priority: 10,
      strategy: 'Deadline',
      contribution: { walletId: 'w-1', currencyId: 'c-rub', day: 15, amount: null, startDate: '2027-01-01' },
    });
  });

  it('does not submit a deadline strategy without a date, nor Fixed without an amount', () => {
    create();
    component.form.patchValue({ name: 'Отпуск', targetAmount: '1200', currencyId: 'c-rub', strategy: 'Deadline', account: 'w-1|c-rub', day: '15' });
    component.submit();
    expect(emitted).toBeUndefined();
    expect(component.targetDateError()).toBe('Для стратегии «К сроку» укажите срок');

    component.form.patchValue({ strategy: 'Fixed', day: '32' });
    component.submit();
    expect(emitted).toBeUndefined();
    expect(component.amountError()).toBe('Укажите сумму взноса');
    expect(component.dayError()).toBe('Число от 1 до 31');
  });

  it('fills the strategy of the edited fund', () => {
    create({
      id: 'f-1',
      name: 'Отпуск',
      currencyId: 'c-rub',
      targetAmount: money('400'),
      hasAllocationHistory: false,
      hasSpendings: false,
      targetDate: null,
      priority: 5,
      strategy: 'Fixed',
      contribution: {
        walletId: 'w-1',
        currencyId: 'c-rub',
        accountId: 'a-1',
        day: 31,
        amount: money('150'),
        startDate: null,
        revision: 2,
        effectiveFrom: '2027-01-15',
      },
    });
    expect(component.form.getRawValue()).toMatchObject({ strategy: 'Fixed', account: 'w-1|c-rub', day: '31', amount: '150', priority: '5' });
  });

  it('#127: the plan editor\'s «Создать цель» preselects «Накопление» on create; the user may still change it', () => {
    fixture = TestBed.createComponent(FundFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('currencies', [{ id: 'c-rub', code: 'RUB', name: 'Рубль' }]);
    fixture.componentRef.setInput('initialKind', 'Goal');
    fixture.detectChanges();
    expect(component.kind()).toBe('Goal');
    component.form.controls.kind.setValue('Debt');
    expect(component.kind()).toBe('Debt');
  });
});
