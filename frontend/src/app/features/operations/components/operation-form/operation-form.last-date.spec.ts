import { ComponentFixture, TestBed } from '@angular/core/testing';
import { todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { Operation } from '../../../../data-access/operations/operations-api.models';
import { OperationTypeOption } from '../../operations.models';
import { LAST_OPERATION_DATE_CLOCK, LAST_OPERATION_DATE_KEY, LAST_OPERATION_DATE_TTL_MS, LastOperationDate } from '../../last-operation-date';
import { OperationFormComponent } from './operation-form.component';

const operationTypes: OperationTypeOption[] = [
  { id: 'type-food', name: 'Еда', behaviorKindCode: 'Expense' },
  { id: 'type-salary', name: 'Зарплата', behaviorKindCode: 'Income' },
];

const editedOperation = {
  id: 'op-1',
  walletId: 'wallet-1',
  operationTypeId: 'type-food',
  kind: 'Expense',
  amount: { amount: '10.00', currencyId: 'rub' },
  operationDate: '2026-11-28',
  isDeleted: false,
} as unknown as Operation;

describe('OperationFormComponent — the date of the last created operation (UC-11, UC-12)', () => {
  let now: number;
  let fixture: ComponentFixture<OperationFormComponent>;
  let component: OperationFormComponent;

  beforeEach(async () => {
    localStorage.clear();
    now = Date.now();
    await TestBed.configureTestingModule({
      imports: [OperationFormComponent],
      providers: [{ provide: LAST_OPERATION_DATE_CLOCK, useValue: () => now }],
    }).compileComponents();
  });

  afterEach(() => {
    vi.restoreAllMocks();
    localStorage.clear();
  });

  function open(inputs: { presetDate?: string | null; editingOperation?: Operation | null } = {}): void {
    fixture = TestBed.createComponent(OperationFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('wallets', [{ id: 'wallet-1', name: 'Наличные', currencyCode: 'RUB' }]);
    fixture.componentRef.setInput('operationTypes', operationTypes);
    for (const [key, value] of Object.entries(inputs)) {
      fixture.componentRef.setInput(key, value);
    }
    fixture.detectChanges();
  }

  const remember = (date: string) => TestBed.inject(LastOperationDate).remember(date);

  it('opens with today when no operation was created', () => {
    open();
    expect(component.form.controls.operationDate.value).toBe(todayIsoDate());
  });

  it('opens with the date of the operation created within the last hour', () => {
    remember('2026-11-20');
    now += 59 * 60_000;
    open();
    expect(component.form.controls.operationDate.value).toBe('2026-11-20');
    expect(component.operationDateValue()).toBe('2026-11-20');
  });

  it('opens with today an hour after the last created operation', () => {
    remember('2026-11-20');
    now += LAST_OPERATION_DATE_TTL_MS;
    open();
    expect(component.form.controls.operationDate.value).toBe(todayIsoDate());
  });

  it('keeps the same date for an income: one form serves both kinds', () => {
    remember('2026-11-20');
    open();
    component.selectKind('Income');
    expect(component.form.controls.operationDate.value).toBe('2026-11-20');
  });

  it('gives way to an explicit preset date (the calendar day the form was opened from)', () => {
    remember('2026-11-20');
    open({ presetDate: '2026-11-25' });
    expect(component.form.controls.operationDate.value).toBe('2026-11-25');
  });

  it('does not change the date of an edited operation', () => {
    remember('2026-11-20');
    open({ editingOperation: editedOperation });
    expect(component.form.controls.operationDate.value).toBe('2026-11-28');
  });

  it('opens with today when the storage is unavailable and nothing was created in this session', () => {
    localStorage.setItem(LAST_OPERATION_DATE_KEY, JSON.stringify({ operationDate: '2026-11-20', savedAt: now }));
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('SecurityError');
    });
    open();
    expect(component.form.controls.operationDate.value).toBe(todayIsoDate());
  });
});
