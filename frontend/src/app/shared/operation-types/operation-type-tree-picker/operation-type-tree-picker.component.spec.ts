import { Component, signal } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { flushOperationTypeTree, typeNode } from '@shared/testing/operation-types.testing';
import { OPERATION_TYPE_SORT_MODE_KEY } from '../../../data-access/reference-data/operation-type-sort-preference';
import { RecentOperationTypes } from '../../../data-access/reference-data/recent-operation-types';
import { OperationTypeCreateRequest, OperationTypeTreePickerComponent } from './operation-type-tree-picker.component';

// A 5-level branch, equal names in different branches, an archived node and another direction — test data only.
const tree = [
  typeNode('food', 'Еда', { sortOrder: 0 }),
  typeNode('sweet', 'Сладкое', { parentId: 'food', sortOrder: 0 }),
  typeNode('tea', 'К чаю', { parentId: 'sweet', sortOrder: 0 }),
  typeNode('cake', 'Торт', { parentId: 'tea', sortOrder: 0 }),
  typeNode('cream', 'Крем', { parentId: 'cake', sortOrder: 0 }),
  typeNode('other', 'Прочее', { parentId: 'food', sortOrder: 1 }),
  typeNode('old', 'Старое', { parentId: 'food', sortOrder: 2, isActive: false }),
  typeNode('car', 'Авто', { sortOrder: 1 }),
  typeNode('car-other', 'Прочее', { parentId: 'car', sortOrder: 0 }),
  typeNode('salary', 'Зарплата', { behaviorKind: 'Income' }),
];

@Component({
  standalone: true,
  imports: [OperationTypeTreePickerComponent],
  template: `
    <app-operation-type-tree-picker
      [directions]="['Expense']"
      [clearLabel]="clearLabel()"
      [allowCreate]="allowCreate()"
      [showRecent]="showRecent()"
      [excludeBranchOf]="exclude()"
      [(value)]="value"
      (createRequested)="created.push($event)"
    />
  `,
})
class HostComponent {
  readonly value = signal<string | null>(null);
  readonly clearLabel = signal<string | null>('Без родителя (корень)');
  readonly allowCreate = signal(false);
  readonly showRecent = signal(false);
  readonly exclude = signal<string | null>(null);
  readonly created: OperationTypeCreateRequest[] = [];
}

describe('OperationTypeTreePickerComponent — the shared core (issue #109)', () => {
  let fixture: ComponentFixture<HostComponent>;
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    localStorage.clear();
    localStorage.setItem(OPERATION_TYPE_SORT_MODE_KEY, 'manual');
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
  const host = () => fixture.componentInstance;
  const core = () => fixture.debugElement.children[0].componentInstance as OperationTypeTreePickerComponent;
  const trigger = () => root().querySelector('.otp__trigger') as HTMLButtonElement;
  const open = () => {
    trigger().click();
    fixture.detectChanges();
  };
  const labels = () => Array.from(root().querySelectorAll('[role="treeitem"]')).map((item) => item.getAttribute('aria-label'));
  const item = (label: string) =>
    Array.from(root().querySelectorAll('[role="treeitem"]')).find((el) => el.getAttribute('aria-label') === label) as HTMLElement;
  const chevron = (label: string) => {
    (item(label).querySelector('.otp__chevron') as HTMLButtonElement).click();
    fixture.detectChanges();
  };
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

  it('opens with the clear row and the roots collapsed; a chevron expands one branch at a time, any level is selectable', () => {
    open();
    expect(labels()).toEqual(['Без родителя (корень)', 'Еда', 'Авто']);
    expect(item('Без родителя (корень)').getAttribute('aria-selected')).toBe('true');
    chevron('Еда');
    chevron('Сладкое');
    chevron('К чаю');
    chevron('Торт');
    expect(labels()).toEqual(['Без родителя (корень)', 'Еда', 'Сладкое', 'К чаю', 'Торт', 'Крем', 'Прочее', 'Авто']);
    expect(item('Крем').getAttribute('aria-level')).toBe('5');
    chevron('Сладкое');
    expect(labels()).toEqual(['Без родителя (корень)', 'Еда', 'Сладкое', 'Прочее', 'Авто']);
    item('Сладкое').click();
    fixture.detectChanges();
    expect(host().value()).toBe('sweet');
    expect(trigger().textContent?.trim()).toBe('Еда / Сладкое');
  });

  it('search finds a node inside a collapsed branch with its full path; equal names differ by path; clearing restores the expansion', () => {
    open();
    chevron('Авто');
    search('крем');
    expect(labels()).toEqual(['Без родителя (корень)', 'Еда / Сладкое / К чаю / Торт / Крем']);
    search('прочее');
    expect(labels()).toEqual(['Без родителя (корень)', 'Еда / Прочее', 'Авто / Прочее']);
    // The first hit, not the clear row, is highlighted: Enter takes it.
    key('Enter');
    expect(host().value()).toBe('other');
    open();
    // Reopening: the search is empty, the expansion is as it was (Авто) plus the ancestors of the value (Еда).
    expect(labels()).toEqual(['Без родителя (корень)', 'Еда', 'Сладкое', 'Прочее', 'Авто', 'Прочее']);
    search('xyz');
    expect(labels()).toEqual(['Без родителя (корень)']);
    expect(root().querySelector('.app-listbox__empty')?.textContent).toContain('Ничего не найдено');
    search('');
    expect(labels()).toEqual(['Без родителя (корень)', 'Еда', 'Сладкое', 'Прочее', 'Авто', 'Прочее']);
  });

  it('reopening expands the ancestors of the chosen node and highlights it', () => {
    host().value.set('cake');
    fixture.detectChanges();
    expect(trigger().textContent?.trim()).toBe('Еда / Сладкое / К чаю / Торт');
    open();
    chevron('Еда'); // collapse by hand…
    key('Escape');
    open(); // …the reopened panel shows the chosen node again
    expect(labels()).toContain('Торт');
    expect(item('Торт').classList).toContain('is-highlighted');
  });

  it('excludes archived nodes, another direction, the node itself and its whole branch — in the tree and in search', () => {
    host().exclude.set('sweet');
    fixture.detectChanges();
    open();
    chevron('Еда');
    expect(labels()).toEqual(['Без родителя (корень)', 'Еда', 'Прочее', 'Авто']);
    search('а');
    expect(labels()).not.toContain('Еда / Сладкое / К чаю');
    expect(labels()).not.toContain('Зарплата');
    search('ст');
    expect(labels()).toEqual(['Без родителя (корень)']);
  });

  it('the clear row chooses null; keyboard ↓ → ← moves and expands', () => {
    host().value.set('car');
    fixture.detectChanges();
    open();
    expect(labels()).toEqual(['Без родителя (корень)', 'Еда', 'Авто']);
    key('ArrowUp');
    key('ArrowUp');
    expect(item('Без родителя (корень)').classList).toContain('is-highlighted');
    key('ArrowDown');
    key('ArrowRight');
    expect(labels()).toContain('Сладкое');
    key('ArrowRight');
    expect(item('Сладкое').classList).toContain('is-highlighted');
    key('ArrowLeft');
    expect(item('Еда').classList).toContain('is-highlighted');
    key('ArrowUp');
    key('Enter');
    expect(host().value()).toBeNull();
  });

  it('without allowCreate/showRecent: no «Добавить новую», no «Недавние», no «Открыть справочник»', () => {
    TestBed.inject(RecentOperationTypes).record('Expense', 'car');
    open();
    expect(labels()).not.toContain('Добавить новую');
    expect(root().querySelector('.otp__section')).toBeNull();
    expect(root().querySelector('.otp__editor-link')).toBeNull();
  });

  it('with allowCreate «Добавить новую» emits the search text and the shown direction (the wrapper opens the dialog)', () => {
    host().allowCreate.set(true);
    host().clearLabel.set(null);
    fixture.detectChanges();
    open();
    search(' Фрукты ');
    item('Добавить новую').click();
    fixture.detectChanges();
    expect(host().created).toEqual([{ name: 'Фрукты', direction: 'Expense' }]);
    expect(core().isOpen()).toBe(false);
  });
});
