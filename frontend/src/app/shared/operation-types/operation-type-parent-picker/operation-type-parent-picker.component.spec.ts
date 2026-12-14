import { Component, signal } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { flushOperationTypeTree, typeNode } from '@shared/testing/operation-types.testing';
import { RECENT_OPERATION_TYPES_KEY } from '../../../data-access/reference-data/recent-operation-types';
import { FieldComponent } from '@shared/ui/field/field.component';
import { OperationTypeParentPickerComponent } from './operation-type-parent-picker.component';

const tree = [
  typeNode('food', 'Еда', { sortOrder: 1 }),
  typeNode('sweet', 'Сладкое', { parentId: 'food' }),
  typeNode('tea', 'К чаю', { parentId: 'sweet' }),
  typeNode('car', 'Авто', { sortOrder: 0 }),
  typeNode('salary', 'Зарплата', { behaviorKind: 'Income' }),
];

@Component({
  standalone: true,
  imports: [OperationTypeParentPickerComponent, ReactiveFormsModule, FieldComponent],
  template: `
    <app-field label="Родитель">
      <app-operation-type-parent-picker [formControl]="control" [behavior]="behavior()" [excludeBranchOf]="exclude()" />
    </app-field>
  `,
})
class HostComponent {
  readonly control = new FormControl('');
  readonly behavior = signal<'Expense' | 'Income'>('Expense');
  readonly exclude = signal<string | null>(null);
}

describe('OperationTypeParentPickerComponent (issue #109)', () => {
  let fixture: ComponentFixture<HostComponent>;
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    localStorage.clear();
    // A recent type exists — the parent mode still does not show «Недавние».
    localStorage.setItem(RECENT_OPERATION_TYPES_KEY, JSON.stringify({ Expense: ['car'], Income: [] }));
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
    httpMock.verify();
    fixture.destroy();
  });

  const root = () => fixture.nativeElement as HTMLElement;
  const trigger = () => root().querySelector('.otp__trigger') as HTMLButtonElement;
  const open = () => {
    trigger().click();
    fixture.detectChanges();
  };
  const labels = () => Array.from(root().querySelectorAll('[role="treeitem"]')).map((item) => item.getAttribute('aria-label'));

  it('an empty value is the root: shown as a value, labelled by the field; only the root row and the tree (alphabetical)', () => {
    expect(trigger().textContent?.trim()).toBe('Без родителя (корень)');
    expect(trigger().classList).not.toContain('app-select__trigger--placeholder');
    expect(root().querySelector('label')?.getAttribute('for')).toBe(trigger().id);
    open();
    expect(labels()).toEqual(['Без родителя (корень)', 'Авто', 'Еда']);
    expect(root().querySelector('.otp__panel')?.getAttribute('aria-label')).toBe('Выбор родителя');
    expect(root().querySelector('.otp__section')).toBeNull();
    expect(root().querySelector('.otp__editor-link')).toBeNull();
  });

  it('writes the chosen id and \'\' for the root (the forms and the API keep their values)', () => {
    open();
    (root().querySelectorAll('[role="treeitem"]')[2] as HTMLElement).click();
    fixture.detectChanges();
    expect(fixture.componentInstance.control.value).toBe('food');
    expect(fixture.componentInstance.control.touched).toBe(true);
    open();
    (root().querySelectorAll('[role="treeitem"]')[0] as HTMLElement).click();
    fixture.detectChanges();
    expect(fixture.componentInstance.control.value).toBe('');
  });

  it('a preset parent shows its full path and opens with its ancestors expanded', () => {
    fixture.componentInstance.control.setValue('sweet');
    fixture.detectChanges();
    expect(trigger().textContent?.trim()).toBe('Еда / Сладкое');
    open();
    expect(labels()).toEqual(['Без родителя (корень)', 'Авто', 'Еда', 'Сладкое']);
  });

  it('offers only its behavior and never the excluded branch; the root stays available while searching', () => {
    fixture.componentInstance.exclude.set('sweet');
    fixture.detectChanges();
    open();
    const search = root().querySelector('.otp__search') as HTMLInputElement;
    search.value = 'а';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(labels()).toEqual(['Без родителя (корень)', 'Авто', 'Еда']);
    fixture.componentInstance.behavior.set('Income');
    fixture.detectChanges();
    expect(labels()).toEqual(['Без родителя (корень)', 'Зарплата']);
  });

  it('a disabled control does not open', () => {
    fixture.componentInstance.control.disable();
    fixture.detectChanges();
    expect(trigger().disabled).toBe(true);
  });
});
