import { TestBed } from '@angular/core/testing';
import { ExpenseCategory } from '../../../../data-access/budgeting/budgeting-api.models';
import { OperationType } from '../../../../data-access/reference-data/reference-data-api.models';
import { CategoryFormComponent, CategoryFormValue } from './category-form.component';

const food: OperationType = { id: 't-food', name: 'Еда', behaviorKind: 'Expense', isActive: true } as OperationType;

async function create(category: ExpenseCategory | null) {
  await TestBed.configureTestingModule({ imports: [CategoryFormComponent] }).compileComponents();
  const fixture = TestBed.createComponent(CategoryFormComponent);
  fixture.componentRef.setInput('expenseTypes', [food]);
  fixture.componentRef.setInput('categories', category ? [category] : []);
  fixture.componentRef.setInput('category', category);
  fixture.detectChanges();
  return fixture;
}

describe('CategoryFormComponent — necessary flag (R1b)', () => {
  it('is off for a new category and sent with the value', async () => {
    const fixture = await create(null);
    const component = fixture.componentInstance;
    const saved: CategoryFormValue[] = [];
    component.save.subscribe((value) => saved.push(value));

    expect(component.form.controls.isNecessary.value).toBe(false);
    component.form.controls.name.setValue('Продукты');
    component.form.controls.isNecessary.setValue(true);
    component.submit();

    expect(saved).toEqual([{ name: 'Продукты', operationTypeIds: [], isNecessary: true }]);
  });

  it('shows the stored flag of an edited category', async () => {
    const fixture = await create({ id: 'c-1', name: 'Продукты', isActive: true, operationTypeIds: ['t-food'], isNecessary: true });

    expect(fixture.componentInstance.form.controls.isNecessary.value).toBe(true);
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Обязательная категория');
  });
});
