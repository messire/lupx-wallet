import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { environment } from '../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { chooseSelectValue, selectOptionTexts } from '@shared/testing/form-controls.testing';
import { flushOperationTypeTree, typeNode } from '@shared/testing/operation-types.testing';
import { CreatedOperationType, OperationTypeCreateDialogComponent } from './operation-type-create-dialog.component';

const kinds = [
  { code: 'Income', name: 'Доход' },
  { code: 'Expense', name: 'Расход' },
  { code: 'DeltaAdjustment', name: 'Корректировка' },
];

const tree = [
  typeNode('food', 'Еда'),
  typeNode('sweet', 'Сладкое', { parentId: 'food' }),
  typeNode('old', 'Старое', { isActive: false }),
  typeNode('salary', 'Зарплата', { behaviorKind: 'Income' }),
];

describe('OperationTypeCreateDialogComponent', () => {
  let fixture: ComponentFixture<OperationTypeCreateDialogComponent>;
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;
  let created: CreatedOperationType[];

  beforeEach(async () => {
    restoreDialog = stubNativeDialog();
    await TestBed.configureTestingModule({
      imports: [OperationTypeCreateDialogComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(OperationTypeCreateDialogComponent);
    created = [];
    fixture.componentInstance.created.subscribe((item) => created.push(item));
    fixture.componentRef.setInput('open', true);
    fixture.detectChanges();
    httpMock.expectOne(`${environment.apiBaseUrl}/operation-behavior-kinds`).flush(kinds);
    flushOperationTypeTree(httpMock, tree);
    fixture.detectChanges();
  });

  afterEach(() => {
    flushOperationTypeTree(httpMock, tree);
    httpMock.verify();
    fixture.destroy(); // closes the dialog while the stubbed close() is still in place
    restoreDialog();
  });

  const root = () => fixture.nativeElement as HTMLElement;

  it('offers the computed list of behaviors (ADR-0014 §2)', () => {
    expect(selectOptionTexts(root(), 'behaviorKind', () => fixture.detectChanges())).toEqual(['Доход', 'Расход', 'Корректировка']);
  });

  it('creates the type with the name and kind and emits it with the kind code', () => {
    const name = root().querySelector('input[formcontrolname="name"]') as HTMLInputElement;
    name.value = 'Зарплата';
    name.dispatchEvent(new Event('input'));
    chooseSelectValue(root(), 'behaviorKind', 'Income', () => fixture.detectChanges());
    (root().querySelector('button[type="submit"]') as HTMLButtonElement).click();

    const req = httpMock.expectOne(`${environment.apiBaseUrl}/operation-types`);
    expect(req.request.body).toEqual({ name: 'Зарплата', behaviorKind: 'Income' });
    req.flush({ id: 'ot-new', name: 'Зарплата', behaviorKind: 'Income', isActive: true });
    flushOperationTypeTree(httpMock, tree);

    expect(created).toEqual([
      { operationType: { id: 'ot-new', name: 'Зарплата', behaviorKind: 'Income', isActive: true }, behaviorKindCode: 'Income' },
    ]);
  });

  it('requires both fields', () => {
    (root().querySelector('button[type="submit"]') as HTMLButtonElement).click();
    fixture.detectChanges();

    expect(Array.from(root().querySelectorAll('.app-field__error')).map((e) => e.textContent?.trim())).toEqual([
      'Укажите название',
      'Выберите вид поведения',
    ]);
    httpMock.expectNone(`${environment.apiBaseUrl}/operation-types`);
  });

  it('offers active parents of the chosen behavior with full paths and sends parentId (ADR-0018)', () => {
    const name = root().querySelector('input[formcontrolname="name"]') as HTMLInputElement;
    name.value = 'К чаю';
    name.dispatchEvent(new Event('input'));
    chooseSelectValue(root(), 'behaviorKind', 'Expense', () => fixture.detectChanges());
    expect(selectOptionTexts(root(), 'parentId', () => fixture.detectChanges())).toEqual([
      '— без родителя (корень) —',
      'Еда',
      'Еда / Сладкое',
    ]);
    chooseSelectValue(root(), 'parentId', 'sweet', () => fixture.detectChanges());
    (root().querySelector('button[type="submit"]') as HTMLButtonElement).click();
    const req = httpMock.expectOne(`${environment.apiBaseUrl}/operation-types`);
    expect(req.request.body).toEqual({ name: 'К чаю', behaviorKind: 'Expense', parentId: 'sweet' });
    req.flush(typeNode('tea', 'К чаю', { parentId: 'sweet' }));
    expect(created.map((item) => item.operationType.id)).toEqual(['tea']);
  });

  it('keeps the dialog open with the server message on an error (the caller draft is not touched)', () => {
    const name = root().querySelector('input[formcontrolname="name"]') as HTMLInputElement;
    name.value = 'Еда';
    name.dispatchEvent(new Event('input'));
    chooseSelectValue(root(), 'behaviorKind', 'Expense', () => fixture.detectChanges());
    (root().querySelector('button[type="submit"]') as HTMLButtonElement).click();
    httpMock
      .expectOne(`${environment.apiBaseUrl}/operation-types`)
      .flush({ detail: 'Имя занято среди соседей' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(root().querySelector('[role="alert"]')?.textContent).toContain('Имя занято среди соседей');
    expect(created).toEqual([]);
  });
});

describe('OperationTypeCreateDialogComponent with a preset direction', () => {
  it('hides the behavior field and prefills name and parent', async () => {
    const restore = stubNativeDialog();
    await TestBed.configureTestingModule({
      imports: [OperationTypeCreateDialogComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    const httpMock = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(OperationTypeCreateDialogComponent);
    fixture.componentRef.setInput('presetKind', 'Expense');
    fixture.componentRef.setInput('presetParentId', 'food');
    fixture.componentRef.setInput('presetName', ' Фрукты ');
    fixture.componentRef.setInput('open', true);
    fixture.detectChanges();
    httpMock.match(`${environment.apiBaseUrl}/operation-behavior-kinds`).forEach((req) => req.flush(kinds));
    flushOperationTypeTree(httpMock, tree);
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('app-select[formcontrolname="behaviorKind"]')).toBeNull();
    expect(fixture.componentInstance.form.getRawValue()).toEqual({ name: 'Фрукты', behaviorKind: 'Expense', parentId: 'food' });
    httpMock.verify();
    fixture.destroy();
    restore();
  });
});

