import { ComponentFixture, TestBed } from '@angular/core/testing';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { SavedPlanEntryWrite } from '../../../../data-access/financial-plans/financial-plans-api.models';
import { savedPlanFixture } from '../../saved/saved-plans.testing';
import { SavedPlanEditorComponent, SavedPlanMonthWrite } from './saved-plan-editor.component';

describe('SavedPlanEditorComponent', () => {
  let fixture: ComponentFixture<SavedPlanEditorComponent>;
  let restoreDialog: () => void;
  let templates: SavedPlanEntryWrite[][];
  let months: SavedPlanMonthWrite[];

  function element(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function button(label: string, root: ParentNode = element()): HTMLButtonElement {
    const found = [...root.querySelectorAll<HTMLButtonElement>('button')].find((item) => item.textContent?.trim() === label);
    expect(found, label).toBeDefined();
    return found!;
  }

  beforeEach(async () => {
    restoreDialog = stubNativeDialog();
    await TestBed.configureTestingModule({ imports: [SavedPlanEditorComponent] }).compileComponents();
    fixture = TestBed.createComponent(SavedPlanEditorComponent);
    fixture.componentRef.setInput('plan', savedPlanFixture({
      overrides: [{ month: '2027-01', closed: false, hasOverride: true, entries: [{ kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '900', operationTypeIds: ['t-food'], excluded: false }] }],
    }));
    fixture.componentRef.setInput('sources', {
      PlannedTransaction: [{ id: 'p-1', name: 'Аренда' }, { id: 'p-2', name: 'Пальто' }],
      Loan: [{ id: 'l-1', name: 'Ипотека' }],
      Fund: [],
      BudgetCategory: [],
    });
    fixture.componentRef.setInput('expenseTypes', [{ id: 't-food', name: 'Продукты', behaviorKind: 'Expense', isActive: true }]);
    fixture.componentRef.setInput('currencyCode', 'USD');
    templates = [];
    months = [];
    fixture.componentInstance.templateChange.subscribe((entries) => templates.push(entries));
    fixture.componentInstance.monthChange.subscribe((write) => months.push(write));
    fixture.detectChanges();
  });

  afterEach(() => {
    fixture.destroy();
    restoreDialog();
  });

  it('lists the template with the names of the linked sources', () => {
    const rows = element().querySelectorAll('[data-template-entry]');
    expect(rows.length).toBe(2);
    expect(element().querySelector('[data-template-entry][data-source="p-1"]')!.textContent).toContain('Аренда');
    expect(element().querySelector('[data-template-entry][data-source="e-1"]')!.textContent).toContain('Продукты');
  });

  it('links an existing source to the template', () => {
    button('Источник').click();
    fixture.detectChanges();
    const source = element().querySelector<HTMLSelectElement>('[data-link-source]')!;
    source.value = 'p-2';
    source.dispatchEvent(new Event('change'));
    button('Добавить').click();
    expect(templates.at(-1)).toEqual([
      { kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '600', operationTypeIds: ['t-food'] },
      { kind: 'PlannedTransaction', sourceId: 'p-1' },
      { kind: 'PlannedTransaction', sourceId: 'p-2' },
    ]);
  });

  it('switches the source list by kind', () => {
    button('Источник').click();
    fixture.detectChanges();
    const kind = element().querySelector<HTMLSelectElement>('[data-link-kind]')!;
    kind.value = 'Loan';
    kind.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    const options = [...element().querySelectorAll<HTMLOptionElement>('[data-link-source] option')].map((o) => o.textContent?.trim());
    expect(options).toEqual(['— выберите —', 'Ипотека']);
  });

  it('changes an everyday amount only in the chosen month', () => {
    const select = element().querySelector<HTMLSelectElement>('[data-month-select]')!;
    select.value = '2027-01';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    const row = element().querySelector('[data-month-entry][data-source="e-1"]')!;
    expect(row.textContent).toContain('Изменено в месяце');
    button('Сумма', row).click();
    fixture.detectChanges();
    const input = element().querySelector<HTMLInputElement>('[data-amount-input]')!;
    input.value = '750';
    input.dispatchEvent(new Event('input'));
    button('Сохранить').click();
    expect(months.at(-1)).toEqual({
      month: '2027-01',
      entries: [{ kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '750', operationTypeIds: ['t-food'] }],
    });
    button('Как в шаблоне', element().querySelector('[data-month-entry][data-source="e-1"]')!).click();
    expect(months.at(-1)).toEqual({ month: '2027-01', entries: [] });
  });

  it('is read-only for an archived plan', () => {
    fixture.componentRef.setInput('editable', false);
    fixture.detectChanges();
    expect([...element().querySelectorAll('button')].map((b) => b.textContent?.trim())).not.toContain('Убрать');
  });

  it('a source missing while the sources load or after a failure is unknown, not «недоступен» (#100)', () => {
    fixture.componentRef.setInput('sources', { PlannedTransaction: [], Loan: [], Fund: [], BudgetCategory: [] });
    fixture.componentRef.setInput('sourcesState', 'loading');
    fixture.detectChanges();
    const row = () => element().querySelector('[data-template-entry][data-source="p-1"]')!.textContent ?? '';
    expect(row()).toContain('Загрузка…');
    fixture.componentRef.setInput('sourcesState', 'error');
    fixture.detectChanges();
    expect(row()).toContain('Название не загружено');
    fixture.componentRef.setInput('sourcesState', 'ready');
    fixture.detectChanges();
    expect(row()).toContain('Источник недоступен');
  });

  it('shows a failed load in the link and everyday dialogs with a retry that keeps the choice (#100)', () => {
    let retries = 0;
    fixture.componentInstance.retrySources.subscribe(() => retries++);
    fixture.componentRef.setInput('sourcesState', 'error');
    fixture.componentRef.setInput('expenseTypes', []);
    fixture.detectChanges();
    button('Назначение').click();
    fixture.detectChanges();
    expect(element().querySelector('app-dialog [data-sources-error]')).not.toBeNull();
    expect(element().textContent).not.toContain('Нет активных типов расходов');
    button('Отмена').click();
    fixture.detectChanges();

    button('Источник').click();
    fixture.detectChanges();
    const source = element().querySelector<HTMLSelectElement>('[data-link-source]')!;
    source.value = 'p-2';
    source.dispatchEvent(new Event('change'));
    button('Повторить', element().querySelector('app-dialog')!).click();
    expect(retries).toBe(1);
    expect(templates).toEqual([]);
    fixture.componentRef.setInput('sourcesState', 'ready');
    fixture.detectChanges();
    expect(element().querySelector('[data-sources-error]')).toBeNull();
    expect(element().querySelector<HTMLSelectElement>('[data-link-source]')!.value).toBe('p-2');
  });
});
