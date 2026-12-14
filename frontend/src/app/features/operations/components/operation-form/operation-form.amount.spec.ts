import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CreateOperationRequest, UpdateOperationRequest } from '../../../../data-access/operations/operations-api.models';
import { OperationTypeOption } from '../../operations.models';
import { OperationFormComponent } from './operation-form.component';

const operationTypes: OperationTypeOption[] = [
  { id: 'type-food', name: 'Еда', behaviorKindCode: 'Expense' },
  { id: 'type-salary', name: 'Зарплата', behaviorKindCode: 'Income' },
];

describe('OperationFormComponent — an amount typed as an expression (ADR-0005, «Ввод суммы»)', () => {
  let fixture: ComponentFixture<OperationFormComponent>;
  let component: OperationFormComponent;
  let input: HTMLInputElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [OperationFormComponent] }).compileComponents();
    fixture = TestBed.createComponent(OperationFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('wallets', [{ id: 'wallet-1', name: 'Наличные', currencyCode: 'RUB' }]);
    fixture.componentRef.setInput('operationTypes', operationTypes);
    fixture.detectChanges();
    component.form.patchValue({ walletId: 'wallet-1', operationTypeId: 'type-salary', currencyId: 'rub' });
    input = (fixture.nativeElement as HTMLElement).querySelector('input[appAmountInput]') as HTMLInputElement;
  });

  function submitTyped(text: string): (CreateOperationRequest | UpdateOperationRequest)[] {
    const emitted: (CreateOperationRequest | UpdateOperationRequest)[] = [];
    component.save.subscribe((request) => emitted.push(request));
    input.value = text;
    input.dispatchEvent(new Event('input'));
    component.submit();
    return emitted;
  }

  for (const [text, amount] of [
    ['110 + 34', '144'],
    ['219 - 73', '146'],
    ['20*5', '100'],
    ['(100-55)/9', '5'],
    ['1,5', '1.5'],
    ['12,50 + 0.5', '13'],
  ]) {
    it(`saves "${text}" as ${amount}`, () => {
      expect(submitTyped(text).map((request) => request.amount)).toEqual([amount]);
    });
  }

  it('replaces the expression with its result once the field is left', () => {
    input.value = '110 + 34';
    input.dispatchEvent(new Event('input'));
    input.dispatchEvent(new Event('blur'));
    expect(input.value).toBe('144');
  });

  it('does not save a malformed expression and shows the amount error', () => {
    expect(submitTyped('110 +')).toEqual([]);
    component.form.controls.amount.markAsTouched();
    expect(component.amountError()).toBe('Сумма — число или выражение, например 1234.56 или 100+50');
  });
});
