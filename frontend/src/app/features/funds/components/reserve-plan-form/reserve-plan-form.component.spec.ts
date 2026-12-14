import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FundReservePlan, FundReservePlanRequest } from '../../../../data-access/funds/funds-api.models';
import { ReservePlanFormComponent } from './reserve-plan-form.component';

const accounts = [
  { id: 'a-rub', label: 'Наличные · RUB', currencyCode: 'RUB' },
  { id: 'a-usd', label: 'Карта · USD', currencyCode: 'USD' },
];

describe('ReservePlanFormComponent', () => {
  let fixture: ComponentFixture<ReservePlanFormComponent>;
  let component: ReservePlanFormComponent;
  let emitted: FundReservePlanRequest | undefined;

  function create(plan: FundReservePlan | null = null, options = accounts): void {
    fixture = TestBed.createComponent(ReservePlanFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('accounts', options);
    fixture.componentRef.setInput('plan', plan);
    emitted = undefined;
    component.save.subscribe((value) => (emitted = value));
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [ReservePlanFormComponent] }).compileComponents();
  });

  it('sends a one-time plan without an end date, the amount in the account currency', () => {
    create();
    component.form.patchValue({ accountId: 'a-usd', amount: ' 100.50 ', startDate: '2027-01-15', endDate: '2027-12-31' });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.input-suffix__code').textContent).toContain('USD');
    expect(fixture.nativeElement.textContent).not.toContain('До даты');
    component.submit();
    expect(emitted).toEqual({ accountId: 'a-usd', amount: '100.50', frequency: 'Once', startDate: '2027-01-15', endDate: null });
  });

  it('sends a monthly plan with an optional end date and rejects an end before the start', () => {
    create();
    component.form.patchValue({ accountId: 'a-rub', amount: '5000', frequency: 'Monthly', startDate: '2027-01-31', endDate: '2027-01-01' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('До даты');
    component.submit();
    fixture.detectChanges();
    expect(emitted).toBeUndefined();
    expect(component.endDateError()).toBe('Не раньше даты начала');

    component.form.patchValue({ endDate: '' });
    component.submit();
    expect(emitted).toEqual({ accountId: 'a-rub', amount: '5000', frequency: 'Monthly', startDate: '2027-01-31', endDate: null });

    component.form.patchValue({ endDate: '2027-06-30' });
    component.submit();
    expect(emitted?.endDate).toBe('2027-06-30');
  });

  it('requires an account, a positive amount and a start date', () => {
    create();
    component.form.patchValue({ amount: '0', startDate: '' });
    component.submit();
    expect(emitted).toBeUndefined();
    expect(component.accountError()).toBe('Выберите счёт');
    expect(component.amountError()).toBe('Сумма должна быть больше нуля');
    expect(component.startDateError()).toBe('Укажите дату');
    component.form.patchValue({ amount: '12,5,1' });
    expect(component.amountError()).toContain('число или выражение');
  });

  it('fills the edited plan and preselects the only account of a new one', () => {
    create({
      id: 'rp-1',
      fundId: 'f-1',
      accountId: 'a-usd',
      walletId: 'w-1',
      amount: { amount: '20.00', currencyId: 'c-usd' },
      frequency: 'Monthly',
      startDate: '2027-02-01',
      endDate: null,
      createdAt: '',
      updatedAt: '',
      revision: 1,
      effectiveFrom: '2027-02-01',
      trackingStart: '2027-02-01',
    });
    expect(component.form.getRawValue()).toEqual({ accountId: 'a-usd', amount: '20.00', frequency: 'Monthly', startDate: '2027-02-01', endDate: '' });
    expect(fixture.nativeElement.textContent).toContain('Сохранить');

    create(null, [accounts[0]]);
    expect(component.form.controls.accountId.value).toBe('a-rub');
    expect(fixture.nativeElement.textContent).toContain('Добавить');
  });

  it('shows the server error text', () => {
    create();
    fixture.componentRef.setInput('errorMessage', 'Фонд закрыт.');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role="alert"]').textContent).toContain('Фонд закрыт.');
  });
});
