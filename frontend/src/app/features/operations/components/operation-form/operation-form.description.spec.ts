import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { flushOperationTypeTree, typeNode } from '@shared/testing/operation-types.testing';
import { Operation } from '../../../../data-access/operations/operations-api.models';
import { environment } from '../../../../../environments/environment';
import { OperationFormComponent } from './operation-form.component';

// Example names from issue #130 — test data only.
const tree = [
  typeNode('beer', 'Пиво'),
  typeNode('kitchen', 'Кухонная утварь'),
  typeNode('salary', 'Зарплата', { behaviorKind: 'Income' }),
  typeNode('fix', 'Поправка', { behaviorKind: 'DeltaAdjustment' }),
];

const SUGGESTIONS_URL = `${environment.apiBaseUrl}/operations/description-suggestions`;

describe('OperationFormComponent — description (issue #130)', () => {
  let fixture: ComponentFixture<OperationFormComponent>;
  let component: OperationFormComponent;
  let httpMock: HttpTestingController;

  async function setup(editing: Operation | null = null): Promise<void> {
    await TestBed.configureTestingModule({
      imports: [OperationFormComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(OperationFormComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('wallets', [{ id: 'wallet-1', name: 'Наличные', currencyCode: 'EUR' }]);
    fixture.componentRef.setInput('operationTypes', tree.map((type) => ({ id: type.id, name: type.name, behaviorKindCode: type.behaviorKind })));
    fixture.componentRef.setInput('editingOperation', editing);
    fixture.detectChanges();
    flushOperationTypeTree(httpMock, tree);
    fixture.detectChanges();
  }

  afterEach(() => {
    vi.useRealTimers();
    flushOperationTypeTree(httpMock, tree);
    httpMock.verify();
  });

  const root = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const labels = (): string[] => Array.from(root().querySelectorAll('.app-field__label, label')).map((node) => node.textContent?.trim() ?? '');
  const descriptionInput = (): HTMLInputElement | null => root().querySelector('app-suggest-input input');
  const suggestionRequests = (): TestRequest[] => httpMock.match((request) => request.url === SUGGESTIONS_URL);

  function fill(typeId: string): void {
    component.form.patchValue({ walletId: 'wallet-1', operationTypeId: typeId, currencyId: 'eur', amount: '5', operationDate: '2026-12-16' });
    fixture.detectChanges();
  }

  it('places «Описание» right after «Тип операции» for an expense and an income', async () => {
    await setup();
    const order = labels().filter((label) => ['Тип операции', 'Описание', 'Валюта'].some((name) => label.startsWith(name)));
    expect(order.map((label) => label.replace(/\s*\*$/, ''))).toEqual(['Тип операции', 'Описание', 'Валюта']);
    component.selectKind('Income');
    fixture.detectChanges();
    expect(descriptionInput()).not.toBeNull();
  });

  it('has no description for a delta adjustment, and drops a typed one when switching to it', async () => {
    await setup();
    component.form.controls.description.setValue('Guinness');
    component.selectKind('DeltaAdjustment');
    fixture.detectChanges();
    expect(descriptionInput()).toBeNull();
    expect(component.form.controls.description.value).toBe('');
  });

  it('sends the trimmed description on create and nothing for a blank one', async () => {
    await setup();
    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    fill('beer');
    component.form.controls.description.setValue('  Guinness Draught  ');
    component.submit();
    component.form.controls.description.setValue('   ');
    component.submit();
    expect(emitted[0]).toMatchObject({ operationTypeId: 'beer', description: 'Guinness Draught' });
    expect(emitted[1]).not.toHaveProperty('description');
  });

  it('shows a length error at once and blocks saving: 255 characters pass, 256 do not (an emoji is one character)', async () => {
    await setup();
    fill('beer');
    component.form.controls.description.setValue('🍺'.repeat(255));
    fixture.detectChanges();
    expect(component.descriptionError()).toBeNull();
    expect(component.form.valid).toBe(true);

    component.form.controls.description.setValue('a'.repeat(256));
    fixture.detectChanges();
    expect(component.descriptionError()).toBe('Не длиннее 255 символов — сейчас 256');
    expect(root().textContent).toContain('Не длиннее 255 символов — сейчас 256');
    expect(component.form.invalid).toBe(true);
    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    component.submit();
    expect(emitted).toEqual([]);
    expect(component.form.controls.description.value).toHaveLength(256);
    expect(descriptionInput()?.hasAttribute('maxlength')).toBe(false);
  });

  it('prefills the description when editing and sends null when it is cleared', async () => {
    await setup({
      id: 'op-1',
      kind: 'Expense',
      walletId: 'wallet-1',
      operationTypeId: 'beer',
      amount: { amount: '5', currencyId: 'eur' },
      operationDate: '2026-12-16',
      description: 'Guinness Draught',
      isDeleted: false,
    } as unknown as Operation);
    expect(component.form.controls.description.value).toBe('Guinness Draught');
    expect(descriptionInput()?.value).toBe('Guinness Draught');

    const emitted: unknown[] = [];
    component.save.subscribe((value) => emitted.push(value));
    component.submit();
    component.form.controls.description.setValue('');
    component.submit();
    expect(emitted[0]).toMatchObject({ description: 'Guinness Draught' });
    expect(emitted[1]).toMatchObject({ description: null });
  });

  it('asks the suggestions of the chosen category on focus and while typing, and refreshes them on a category change', async () => {
    vi.useFakeTimers();
    await setup();
    fill('beer');
    expect(suggestionRequests()).toEqual([]);

    descriptionInput()!.dispatchEvent(new Event('focus'));
    fixture.detectChanges();
    const first = suggestionRequests();
    expect(first).toHaveLength(1);
    expect(first[0].request.params.get('operationTypeId')).toBe('beer');
    first[0].flush({ data: ['Guinness Draught', 'Budweiser'] });
    fixture.detectChanges();
    expect(Array.from(root().ownerDocument.querySelectorAll('[role="option"]')).map((node) => node.textContent?.trim())).toEqual([
      'Guinness Draught',
      'Budweiser',
    ]);

    const input = descriptionInput()!;
    input.value = 'Gu';
    input.dispatchEvent(new Event('input'));
    vi.advanceTimersByTime(250);
    const typed = suggestionRequests();
    expect(typed).toHaveLength(1);
    expect(typed[0].request.params.get('query')).toBe('Gu');
    expect(typed[0].request.params.get('operationTypeId')).toBe('beer');
    typed[0].flush({ data: ['Guinness Draught'] });
    fixture.detectChanges();

    // Another category: the beer suggestions go at once, the kitchen ones are asked for the same text.
    component.form.controls.operationTypeId.setValue('kitchen');
    fixture.detectChanges();
    expect(component.descriptionSuggestions()).toEqual([]);
    const refreshed = suggestionRequests();
    expect(refreshed).toHaveLength(1);
    expect(refreshed[0].request.params.get('operationTypeId')).toBe('kitchen');
    expect(refreshed[0].request.params.get('query')).toBe('Gu');
    refreshed[0].flush({ data: [] });
    fixture.detectChanges();
    expect(root().ownerDocument.querySelectorAll('[role="option"]')).toHaveLength(0);
  });

  it('fills the field from a suggestion and still accepts free text', async () => {
    await setup();
    fill('beer');
    descriptionInput()!.dispatchEvent(new Event('focus'));
    suggestionRequests()[0].flush({ data: ['Guinness Draught'] });
    fixture.detectChanges();
    (root().ownerDocument.querySelector('[role="option"]') as HTMLElement).click();
    fixture.detectChanges();
    expect(component.form.controls.description.value).toBe('Guinness Draught');

    const input = descriptionInput()!;
    input.value = 'Paulaner Weissbier';
    input.dispatchEvent(new Event('input'));
    expect(component.form.controls.description.value).toBe('Paulaner Weissbier');
  });
});
