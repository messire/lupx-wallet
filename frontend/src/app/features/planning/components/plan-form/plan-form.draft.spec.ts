import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { FormDraftService } from '@shared/forms/form-draft';
import { PlannedTransaction } from '../../../../data-access/planning/planning-api.models';
import { PLAN_FORM_DRAFT_KEY, PlanFormComponent } from './plan-form.component';

/** «Открыть справочник» from the plan form keeps the entered values and reopens the same form (issue #65 §6). */
describe('PlanFormComponent — draft across the reference editor', () => {
  const plan = {
    id: 'plan-1',
    operationTypeId: 'ot-rent',
    amount: { amount: '100', currencyId: 'c-rub' },
    walletId: null,
    description: null,
    startDate: '2026-12-01',
    recurrence: null,
  } as unknown as PlannedTransaction;

  async function create(options: { plan?: PlannedTransaction | null; restoreDraft?: boolean } = {}) {
    await TestBed.configureTestingModule({
      imports: [PlanFormComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    const fixture = TestBed.createComponent(PlanFormComponent);
    fixture.componentRef.setInput('types', [{ type: { id: 'ot-rent', name: 'Аренда', behaviorKind: 'Expense', isActive: true }, direction: 'Expense' }]);
    fixture.componentRef.setInput('currencies', [{ id: 'c-rub', code: 'RUB', name: 'Рубль' }]);
    fixture.componentRef.setInput('wallets', []);
    fixture.componentRef.setInput('plan', options.plan ?? null);
    fixture.componentRef.setInput('restoreDraft', options.restoreDraft ?? false);
    fixture.detectChanges();
    return fixture;
  }

  afterEach(() => sessionStorage.clear());

  it('create: saves the values and returns to `planForm=new`', async () => {
    const fixture = await create();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture.componentInstance.form.patchValue({ operationTypeId: 'ot-rent', amount: '250', description: 'Квартира' });
    fixture.componentInstance.openTypesEditor('Expense');

    const draft = TestBed.inject(FormDraftService).peek<Record<string, unknown>>(PLAN_FORM_DRAFT_KEY);
    expect(draft?.value).toMatchObject({ operationTypeId: 'ot-rent', amount: '250', description: 'Квартира' });
    expect(draft?.returnUrl).toBe('/?planForm=new&draft=plan-form');
    expect(navigate).toHaveBeenCalledWith(['/settings/reference-data'], {
      queryParams: { tab: 'operation-types', kind: 'Expense', type: 'ot-rent', returnTo: '/?planForm=new&draft=plan-form' },
    });
  });

  it('edit: returns to the same plan', async () => {
    const fixture = await create({ plan });
    vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture.componentInstance.openTypesEditor('Income');
    expect(TestBed.inject(FormDraftService).peek(PLAN_FORM_DRAFT_KEY)?.returnUrl).toBe('/?planForm=plan-1&draft=plan-form');
  });

  it('reopened with the draft: the saved values replace the plan’s own, once', async () => {
    new FormDraftService().save(PLAN_FORM_DRAFT_KEY, { operationTypeId: 'ot-rent', amount: '300', description: 'Новая цена', repeats: true, frequency: 'Monthly' }, '/planning');
    const fixture = await create({ plan, restoreDraft: true });
    expect(fixture.componentInstance.form.getRawValue()).toMatchObject({ amount: '300', description: 'Новая цена', repeats: true });
    expect(fixture.componentInstance.repeats()).toBe(true);
    expect(new FormDraftService().peek(PLAN_FORM_DRAFT_KEY)).toBeNull();
  });
});
