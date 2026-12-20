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

const t = (id: string, name: string, parentId: string | null = null, isActive = true): OperationType =>
  ({ id, name, behaviorKind: 'Expense', isActive, parentId }) as OperationType;

const tree = [
  t('drinks', 'Еда и напитки'),
  t('meat', 'Мясо', 'drinks'),
  t('chicken', 'Курица', 'meat'),
  t('alcohol', 'Алкоголь', 'drinks'),
  t('home', 'Дом'),
];

async function createTree(category: ExpenseCategory | null, others: ExpenseCategory[] = []) {
  await TestBed.configureTestingModule({ imports: [CategoryFormComponent] }).compileComponents();
  const fixture = TestBed.createComponent(CategoryFormComponent);
  fixture.componentRef.setInput('expenseTypes', tree);
  fixture.componentRef.setInput('categories', category ? [category, ...others] : others);
  fixture.componentRef.setInput('category', category);
  fixture.detectChanges();
  await fixture.whenStable();
  return fixture;
}

function rowOf(fixture: { nativeElement: unknown }, id: string): HTMLElement | null {
  return (fixture.nativeElement as HTMLElement).querySelector(`[data-type-id="${id}"]`);
}

describe('CategoryFormComponent — branches of the tree (issue #141)', () => {
  it('selecting children then the parent keeps only the parent; covered descendants are shown checked and disabled', async () => {
    const fixture = await createTree(null);
    const component = fixture.componentInstance;
    component.toggleExpanded('drinks');
    component.toggleExpanded('meat');
    component.toggle('chicken');
    component.toggle('meat');
    expect(component.selection()).toEqual(['meat']);
    component.toggle('drinks');
    expect(component.selection()).toEqual(['drinks']);
    component.toggle('chicken');
    expect(component.selection()).toEqual(['drinks']);

    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const chicken = rowOf(fixture, 'chicken')!;
    expect(chicken.getAttribute('data-state')).toBe('inherited');
    expect((chicken.querySelector('input[type="checkbox"]') as HTMLInputElement).checked).toBe(true);
    expect((chicken.querySelector('input[type="checkbox"]') as HTMLInputElement).disabled).toBe(true);
    expect((fixture.nativeElement as HTMLElement).querySelectorAll('[data-testid="category-summary"] li').length).toBe(1);

    component.toggle('drinks');
    expect(component.selection()).toEqual([]);

    const saved: CategoryFormValue[] = [];
    component.save.subscribe((value) => saved.push(value));
    component.form.controls.name.setValue('Еда');
    component.toggle('meat');
    component.toggle('home');
    component.submit();
    expect(saved[0].operationTypeIds).toEqual(['meat', 'home']);
  });

  it('reopens old data with listed descendants as the parent only, branches open', async () => {
    const fixture = await createTree({ id: 'c-food', name: 'Еда', isActive: true, operationTypeIds: ['chicken', 'drinks', 'meat'] });
    const component = fixture.componentInstance;
    expect(component.selection()).toEqual(['drinks']);
    expect(rowOf(fixture, 'drinks')).not.toBeNull();
    expect(rowOf(fixture, 'meat')).toBeNull();
    expect((fixture.nativeElement as HTMLElement).querySelector('[data-testid="category-summary"]')?.textContent).toContain('Еда и напитки');
  });

  it('shows an exception of another category in the branch and keeps it out of the selection', async () => {
    const booze: ExpenseCategory = { id: 'c-booze', name: 'Алкоголь', isActive: true, operationTypeIds: ['alcohol'] };
    const fixture = await createTree({ id: 'c-food', name: 'Еда', isActive: true, operationTypeIds: ['drinks'] }, [booze]);
    const component = fixture.componentInstance;
    component.toggleExpanded('drinks');
    fixture.detectChanges();
    await fixture.whenStable();

    const alcohol = rowOf(fixture, 'alcohol')!;
    expect(alcohol.getAttribute('data-state')).toBe('taken');
    expect(alcohol.textContent).toContain('в «Алкоголь»');
    component.toggle('alcohol');
    expect(component.selection()).toEqual(['drinks']);
    expect((fixture.nativeElement as HTMLElement).querySelector('[data-testid="category-summary"]')?.textContent).toContain(
      'кроме Еда и напитки / Алкоголь — в «Алкоголь»',
    );
  });

  it('lets another category select a sub-branch of a parent category as its exception', async () => {
    const food: ExpenseCategory = { id: 'c-food', name: 'Еда', isActive: true, operationTypeIds: ['drinks'] };
    const fixture = await createTree(null, [food]);
    const component = fixture.componentInstance;
    component.toggle('alcohol');
    component.toggleExpanded('drinks');
    fixture.detectChanges();
    await fixture.whenStable();

    expect(component.selection()).toEqual(['alcohol']);
    expect(rowOf(fixture, 'drinks')!.getAttribute('data-state')).toBe('taken');
    expect(rowOf(fixture, 'alcohol')!.textContent).toContain('исключение из «Еда»');
  });
});
