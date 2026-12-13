import { TestBed } from '@angular/core/testing';
import { BudgetMonthSelection } from '../../../../data-access/budgeting/budgeting-api.models';
import { BudgetSelectionComponent } from './budget-selection.component';

const selection = (overrides: Partial<BudgetMonthSelection> = {}): BudgetMonthSelection => ({
  id: 's-1',
  month: '2026-12',
  mode: 'Automatic',
  status: 'Consistent',
  selectedBudgetIds: [],
  effectiveBudgetIds: ['b-usd', 'b-eur'],
  conflictCategoryIds: [],
  missingBudgetIds: [],
  budgets: [
    { budgetId: 'b-usd', currencyId: 'usd', expenseCategoryIds: ['food'], isEffective: true },
    { budgetId: 'b-eur', currencyId: 'eur', expenseCategoryIds: ['food'], isEffective: true },
  ],
  updatedAt: null,
  ...overrides,
});

async function create(value: BudgetMonthSelection) {
  await TestBed.configureTestingModule({ imports: [BudgetSelectionComponent] }).compileComponents();
  const fixture = TestBed.createComponent(BudgetSelectionComponent);
  fixture.componentRef.setInput('selection', value);
  fixture.componentRef.setInput('budgetLabel', (_: string, currencyId: string) => currencyId.toUpperCase());
  fixture.componentRef.setInput('categoryName', (id: string) => (id === 'food' ? 'Продукты' : id));
  fixture.detectChanges();
  return fixture;
}

describe('BudgetSelectionComponent', () => {
  it('names the overlapping categories from the server — nothing is summed or computed here', async () => {
    const fixture = await create(selection({ status: 'Conflict', conflictCategoryIds: ['food'] }));
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('[role="status"]')?.textContent).toContain('Бюджеты пересекаются: Продукты');
    expect(element.querySelectorAll('input[type="checkbox"]')).toHaveLength(2);
    expect(element.textContent).toContain('USD');
  });

  it('saves the ticked budgets as an explicit choice', async () => {
    const fixture = await create(selection({ status: 'Conflict', conflictCategoryIds: ['food'] }));
    const component = fixture.componentInstance;
    const saved: string[][] = [];
    component.save.subscribe((ids) => saved.push(ids));

    component.toggle('b-eur', false);
    component.submit();

    expect(saved).toEqual([['b-usd']]);
  });

  it('an explicit choice shows its set and can go back to all budgets', async () => {
    const fixture = await create(selection({ mode: 'Explicit', selectedBudgetIds: ['b-usd'], effectiveBudgetIds: ['b-usd'] }));
    const component = fixture.componentInstance;
    const saved: string[][] = [];
    component.save.subscribe((ids) => saved.push(ids));

    expect([...component.checked()]).toEqual(['b-usd']);
    expect(component.isDirty()).toBe(false);
    expect(component.statusText()).toBe('В прогнозе — выбранные бюджеты');
    component.reset();

    expect(saved).toEqual([[]]);
  });

  it('does not save an empty choice', async () => {
    const fixture = await create(selection());
    const component = fixture.componentInstance;
    const saved: string[][] = [];
    component.save.subscribe((ids) => saved.push(ids));

    component.toggle('b-usd', false);
    component.toggle('b-eur', false);
    component.submit();

    expect(saved).toEqual([]);
  });
});
