import { Component, signal } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { environment } from '../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { flushOperationTypeTree, typeNode } from '@shared/testing/operation-types.testing';
import { RecentOperationTypes } from '../../../data-access/reference-data/recent-operation-types';
import {
  OPERATION_TYPE_SORT_MODE_KEY,
  OperationTypeSortPreference,
} from '../../../data-access/reference-data/operation-type-sort-preference';
import { OperationTypePickerComponent, OperationTypePickerDirection } from './operation-type-picker.component';

// Example names from issue #65 — test data only.
const tree = [
  typeNode('food', 'Еда', { sortOrder: 0 }),
  typeNode('sweet', 'Сладкое', { parentId: 'food', sortOrder: 0 }),
  typeNode('tea', 'К чаю', { parentId: 'sweet', sortOrder: 0 }),
  typeNode('ice', 'Мороженое', { parentId: 'sweet', sortOrder: 1 }),
  typeNode('old', 'Старое', { parentId: 'food', sortOrder: 1, isActive: false }),
  typeNode('car', 'Авто', { sortOrder: 1 }),
  typeNode('salary', 'Зарплата', { behaviorKind: 'Income' }),
];

@Component({
  standalone: true,
  imports: [OperationTypePickerComponent, ReactiveFormsModule],
  template: `<app-operation-type-picker [formControl]="control" [directions]="directions()" [editorLink]="true" (editorRequested)="editor.push($event)" />`,
})
class HostComponent {
  readonly control = new FormControl('');
  readonly directions = signal<readonly OperationTypePickerDirection[]>(['Expense']);
  readonly editor: string[] = [];
}

describe('OperationTypePickerComponent (ADR-0018 §3)', () => {
  let fixture: ComponentFixture<HostComponent>;
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;

  beforeEach(async () => {
    localStorage.clear();
    // The scenarios below were written for the stored manual order; the alphabetical mode has its own (issue #110).
    localStorage.setItem(OPERATION_TYPE_SORT_MODE_KEY, 'manual');
    restoreDialog = stubNativeDialog();
    await TestBed.configureTestingModule({
      imports: [HostComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
    flushOperationTypeTree(httpMock, tree);
    fixture.detectChanges();
  });

  afterEach(() => {
    flushOperationTypeTree(httpMock, tree);
    httpMock.match(`${environment.apiBaseUrl}/operation-behavior-kinds`).forEach((req) => req.flush([]));
    httpMock.verify();
    fixture.destroy();
    restoreDialog();
  });

  const root = () => fixture.nativeElement as HTMLElement;
  const picker = () => fixture.debugElement.children[0].componentInstance as OperationTypePickerComponent;
  const open = () => {
    (root().querySelector('.otp__trigger') as HTMLButtonElement).click();
    fixture.detectChanges();
  };
  const labels = () => Array.from(root().querySelectorAll('[role="treeitem"]')).map((item) => item.getAttribute('aria-label'));
  const search = (text: string) => {
    const input = root().querySelector('.otp__search') as HTMLInputElement;
    input.value = text;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  };
  const key = (name: string) => {
    root().querySelector('.otp__panel')!.dispatchEvent(new KeyboardEvent('keydown', { key: name, bubbles: true }));
    fixture.detectChanges();
  };

  it('«Добавить новую» is the first item with an empty reference', () => {
    fixture.componentInstance.directions.set(['DeltaAdjustment']);
    fixture.detectChanges();
    open();
    expect(labels()).toEqual(['Добавить новую']);
    expect(root().querySelector('.app-listbox__empty')?.textContent).toContain('Типов пока нет');
  });

  it('shows roots collapsed with «Добавить новую» first; the chevron expands without selecting', () => {
    open();
    expect(labels()).toEqual(['Добавить новую', 'Еда', 'Авто']);
    (root().querySelector('.otp__chevron') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(labels()).toEqual(['Добавить новую', 'Еда', 'Сладкое', 'Авто']);
    expect(fixture.componentInstance.control.value).toBe('');
  });

  it('a click on a parent name selects it (any active node is selectable) and shows the path on the trigger', () => {
    open();
    (root().querySelectorAll('[role="treeitem"]')[1] as HTMLElement).click();
    fixture.detectChanges();
    expect(fixture.componentInstance.control.value).toBe('food');
    expect(root().querySelector('.otp__trigger')?.textContent?.trim()).toBe('Еда');
    expect(root().querySelector('.otp__panel')).toBeNull();
  });

  it('searches every level showing full paths, archived excluded, «Добавить новую» still first', () => {
    open();
    search('о');
    expect(labels()).toEqual(['Добавить новую', 'Еда / Сладкое', 'Еда / Сладкое / Мороженое', 'Авто']);
    search('ст');
    expect(labels()).toEqual(['Добавить новую']);
    expect(root().querySelector('.app-listbox__empty')?.textContent).toContain('Ничего не найдено');
  });

  it('keyboard: ↓ to a node, → expands, Enter selects', () => {
    open();
    key('ArrowDown');
    key('ArrowRight');
    expect(labels()).toContain('Сладкое');
    key('ArrowDown');
    key('Enter');
    expect(fixture.componentInstance.control.value).toBe('sweet');
  });

  it('choosing a type does not record it in «Недавние» — the form records it on a successful save', () => {
    open();
    key('ArrowDown');
    key('Enter');
    expect(fixture.componentInstance.control.value).not.toBe('');
    const recent = TestBed.inject(RecentOperationTypes);
    expect(recent.ids('Expense')).toEqual([]);
  });

  it('«Недавние» lists recent active types of the direction once, below «Добавить новую»', () => {
    const recent = TestBed.inject(RecentOperationTypes);
    recent.record('Expense', 'tea');
    recent.record('Expense', 'old');
    recent.record('Expense', 'tea');
    recent.record('Income', 'salary');
    open();
    expect(labels().slice(0, 3)).toEqual(['Добавить новую', 'Еда / Сладкое / К чаю', 'Еда']);
    expect(root().querySelector('.otp__section')?.textContent?.trim()).toBe('Недавние');
    expect(labels().filter((label) => label === 'Еда / Сладкое / К чаю')).toHaveLength(1);
  });

  it('shows an archived current value on the trigger but does not offer it', () => {
    fixture.componentInstance.control.setValue('old');
    fixture.detectChanges();
    expect(root().querySelector('.otp__trigger')?.textContent?.trim()).toBe('Еда / Старое (в архиве)');
    open();
    (root().querySelector('.otp__chevron') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(labels()).not.toContain('Старое');
  });

  it('quick create: the search text becomes the name, the new node is selected; cancel keeps the value', () => {
    fixture.componentInstance.control.setValue('car');
    open();
    search('Фрукты');
    (root().querySelector('.otp__item--create') as HTMLElement).click();
    fixture.detectChanges();
    httpMock.match(`${environment.apiBaseUrl}/operation-behavior-kinds`).forEach((req) => req.flush([]));
    fixture.detectChanges();
    expect(picker().isCreating()).toBe(true);
    const name = root().querySelector('app-operation-type-create-dialog input[formcontrolname="name"]') as HTMLInputElement;
    expect(name.value).toBe('Фрукты');

    picker().onCreateDismissed();
    fixture.detectChanges();
    expect(fixture.componentInstance.control.value).toBe('car');

    open();
    (root().querySelector('.otp__item--create') as HTMLElement).click();
    fixture.detectChanges();
    httpMock.match(`${environment.apiBaseUrl}/operation-behavior-kinds`).forEach((req) => req.flush([]));
    const input = root().querySelector('app-operation-type-create-dialog input[formcontrolname="name"]') as HTMLInputElement;
    input.value = 'Фрукты';
    input.dispatchEvent(new Event('input'));
    (root().querySelector('app-operation-type-create-dialog button[type="submit"]') as HTMLButtonElement).click();
    const request = httpMock.expectOne(`${environment.apiBaseUrl}/operation-types`);
    expect(request.request.body).toEqual({ name: 'Фрукты', behaviorKind: 'Expense' });
    request.flush(typeNode('fruit', 'Фрукты', { sortOrder: 2 }));
    fixture.detectChanges();
    expect(fixture.componentInstance.control.value).toBe('fruit');
    expect(picker().isCreating()).toBe(false);
  });

  it('with two directions shows the switch; «Открыть справочник» emits the shown direction', () => {
    fixture.componentInstance.directions.set(['Expense', 'Income']);
    fixture.detectChanges();
    open();
    const switches = Array.from(root().querySelectorAll('.otp__direction')) as HTMLButtonElement[];
    expect(switches.map((button) => button.textContent?.trim())).toEqual(['Траты', 'Доходы']);
    switches[1].click();
    fixture.detectChanges();
    expect(labels()).toEqual(['Добавить новую', 'Зарплата']);
    (root().querySelector('.otp__editor-link') as HTMLButtonElement).click();
    expect(fixture.componentInstance.editor).toEqual(['Income']);
  });

  it('the alphabetical mode (issue #110) orders the tree and the search the same way; «Добавить новую» and «Недавние» stay on top', () => {
    TestBed.inject(OperationTypeSortPreference).set('alphabetical');
    TestBed.inject(RecentOperationTypes).record('Expense', 'food');
    fixture.detectChanges();
    open();
    expect(labels()).toEqual(['Добавить новую', 'Еда', 'Авто', 'Еда']); // recent «Еда», then the tree
    expect(root().querySelectorAll('.otp__section')[1]?.textContent?.trim()).toBe('Все');
    search('о');
    expect(labels()).toEqual(['Добавить новую', 'Авто', 'Еда / Сладкое', 'Еда / Сладкое / Мороженое']);
    search('');
    (root().querySelectorAll('.otp__chevron')[0] as HTMLButtonElement).click();
    fixture.detectChanges();
    (root().querySelectorAll('.otp__chevron')[1] as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(labels().slice(2)).toEqual(['Авто', 'Еда', 'Сладкое', 'К чаю', 'Мороженое']);
  });

  it('quick create (issue #109): the parent is chosen in the shared tree, the dialog is not nested; a disabled control does not open', () => {
    open();
    (root().querySelector('.otp__item--create') as HTMLElement).click();
    fixture.detectChanges();
    httpMock.match(`${environment.apiBaseUrl}/operation-behavior-kinds`).forEach((req) => req.flush([]));
    fixture.detectChanges();
    expect(root().querySelectorAll('app-operation-type-create-dialog')).toHaveLength(1);
    const parent = root().querySelector('app-operation-type-create-dialog app-operation-type-parent-picker') as HTMLElement;
    expect(parent.querySelector('.otp__trigger')?.textContent?.trim()).toBe('Без родителя (корень)');
    picker().onCreateDismissed();
    fixture.detectChanges();

    fixture.componentInstance.control.disable();
    fixture.detectChanges();
    const trigger = root().querySelector('.otp__trigger') as HTMLButtonElement;
    expect(trigger.disabled).toBe(true);
  });
});
