import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { FormDraftService } from '@shared/forms/form-draft';
import { flushOperationTypeTree, typeNode } from '@shared/testing/operation-types.testing';
import { Operation } from '../../../../data-access/operations/operations-api.models';
import { OPERATION_FORM_DRAFT_KEY, OperationFormComponent, OperationFormDraft } from './operation-form.component';

// Example names from issue #65 — test data only.
const editedOperation = {
  id: 'op-1',
  walletId: 'wallet-1',
  operationTypeId: 'food',
  kind: 'Expense',
  amount: { amount: '10', currencyId: 'rub' },
  operationDate: '2026-11-28',
  isDeleted: false,
} as unknown as Operation;

const tree = [typeNode('food', 'Еда'), typeNode('sweet', 'Сладкое', { parentId: 'food' }), typeNode('salary', 'Зарплата', { behaviorKind: 'Income' })];

describe('OperationFormComponent — tree selector and the draft kept across the reference editor (issue #65 §1, §6)', () => {
  let fixture: ComponentFixture<OperationFormComponent>;
  let component: OperationFormComponent;
  let httpMock: HttpTestingController;

  async function setup(restoreDraft = false): Promise<void> {
    await TestBed.configureTestingModule({
      imports: [OperationFormComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(OperationFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('wallets', [{ id: 'wallet-1', name: 'Наличные', currencyCode: 'RUB' }]);
    fixture.componentRef.setInput('operationTypes', tree.map((type) => ({ id: type.id, name: type.name, behaviorKindCode: type.behaviorKind })));
    fixture.componentRef.setInput('restoreDraft', restoreDraft);
    fixture.detectChanges();
    flushOperationTypeTree(httpMock, tree);
    fixture.detectChanges();
  }

  afterEach(() => {
    flushOperationTypeTree(httpMock, tree);
    httpMock.verify();
    sessionStorage.clear();
  });

  it('uses the tree selector for expense and income, the flat list for an adjustment', async () => {
    await setup();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('app-operation-type-picker[formcontrolname="operationTypeId"]')).not.toBeNull();
    expect(component.pickerDirections()).toEqual(['Expense']);
    component.selectKind('Income');
    expect(component.pickerDirections()).toEqual(['Income']);
    component.selectKind('DeltaAdjustment');
    fixture.detectChanges();
    expect(root.querySelector('app-operation-type-picker')).toBeNull();
    expect(root.querySelector('app-select[formcontrolname="operationTypeId"]')).not.toBeNull();
  });

  it('a parent node (Еда) is a valid choice and resolves its behavior from the store', async () => {
    await setup();
    component.form.controls.operationTypeId.setValue('food');
    expect(component.isExpense()).toBe(true);
  });

  it('«Открыть справочник» saves the draft and opens the editor with a return URL', async () => {
    await setup();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    component.form.patchValue({ walletId: 'wallet-1', operationTypeId: 'sweet', amount: '12.50', operationDate: '2026-12-01' });
    component.openTypesEditor('Expense');

    const draft = TestBed.inject(FormDraftService).peek<OperationFormDraft>(OPERATION_FORM_DRAFT_KEY);
    expect(draft?.value).toMatchObject({ kind: 'Expense', walletId: 'wallet-1', operationTypeId: 'sweet', amount: '12.50', operationDate: '2026-12-01' });
    // The current page (here the test root) with the create intent and `draft=<key>`.
    expect(draft?.returnUrl).toBe('/?create=operation&kind=Expense&draft=operation-form');
    expect(navigate).toHaveBeenCalledWith(['/settings/reference-data'], {
      queryParams: { tab: 'operation-types', kind: 'Expense', type: 'sweet', returnTo: '/?create=operation&kind=Expense&draft=operation-form' },
    });
  });

  it('edit mode: «Открыть справочник» is offered and the draft keeps the edited operation', async () => {
    await setup();
    vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture.componentRef.setInput('editingOperation', editedOperation);
    fixture.detectChanges();
    component.form.patchValue({ amount: '77' });
    component.openTypesEditor('Expense');

    const draft = TestBed.inject(FormDraftService).peek<OperationFormDraft>(OPERATION_FORM_DRAFT_KEY);
    expect(draft?.value.editing?.id).toBe('op-1');
    expect(draft?.value.amount).toBe('77');
    expect(draft?.returnUrl).toBe('/?draft=operation-form');
  });

  it('edit mode: reopened with the draft, the entered values replace the operation’s own', async () => {
    sessionStorage.clear();
    const value: OperationFormDraft = { kind: 'Expense', editing: editedOperation, walletId: 'wallet-1', operationTypeId: 'sweet', currencyId: 'rub', amount: '77', operationDate: '2026-11-29' };
    new FormDraftService().save(OPERATION_FORM_DRAFT_KEY, value, '/operations');
    await TestBed.configureTestingModule({
      imports: [OperationFormComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(OperationFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('wallets', [{ id: 'wallet-1', name: 'Наличные', currencyCode: 'RUB' }]);
    fixture.componentRef.setInput('operationTypes', tree.map((type) => ({ id: type.id, name: type.name, behaviorKindCode: type.behaviorKind })));
    fixture.componentRef.setInput('editingOperation', editedOperation);
    fixture.componentRef.setInput('restoreDraft', true);
    fixture.detectChanges();
    flushOperationTypeTree(httpMock, tree);
    fixture.detectChanges();
    expect(component.isEditMode()).toBe(true);
    expect(component.form.getRawValue()).toMatchObject({ operationTypeId: 'sweet', amount: '77', operationDate: '2026-11-29' });
    expect(new FormDraftService().peek(OPERATION_FORM_DRAFT_KEY)).toBeNull();
  });

  it('restores the saved draft once when reopened with ?draft=operation-form', async () => {
    sessionStorage.clear();
    const value: OperationFormDraft = { kind: 'Income', walletId: 'wallet-1', operationTypeId: 'salary', currencyId: '', amount: '99', operationDate: '2026-11-30' };
    new FormDraftService().save(OPERATION_FORM_DRAFT_KEY, value, '/operations');
    await setup(true);
    expect(component.kind()).toBe('Income');
    expect(component.form.getRawValue()).toMatchObject({ walletId: 'wallet-1', operationTypeId: 'salary', amount: '99', operationDate: '2026-11-30' });
    expect(new FormDraftService().peek(OPERATION_FORM_DRAFT_KEY)).toBeNull();
  });
});
