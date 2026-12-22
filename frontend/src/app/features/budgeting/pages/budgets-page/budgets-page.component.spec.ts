import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../../../environments/environment';
import { decemberFinancialPlan } from '../../../../data-access/reporting/financial-plan.testing';
import { BudgetsComponent } from './budgets-page.component';

const api = environment.apiBaseUrl;
const emptyPage = { data: [], pagination: { nextCursor: null, hasMore: false } };
const budget = (id: string, month: string) => ({ id, month, currencyId: 'c-rub', limits: [] });
const page = (data: unknown[]) => ({ data, pagination: { nextCursor: null, hasMore: false } });

describe('BudgetsComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [BudgetsComponent, HttpClientTestingModule],
      providers: [provideRouter([])],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  it('ignores a budget list that arrives after the user switched to another month', () => {
    const fixture = TestBed.createComponent(BudgetsComponent);
    fixture.detectChanges();
    httpMock
      .match((req) => !req.url.startsWith(`${api}/budgets`))
      .forEach((req) => req.flush(req.request.url.endsWith('/operation-behavior-kinds') ? [] : emptyPage));
    const component = fixture.componentInstance;
    const firstMonth = component.month();
    const first = httpMock.expectOne((req) => req.url === `${api}/budgets` && req.params.get('month') === firstMonth);

    component.nextMonth();
    const secondMonth = component.month();
    const second = httpMock.expectOne((req) => req.url === `${api}/budgets` && req.params.get('month') === secondMonth);

    second.flush(page([budget('b-new', secondMonth)]));
    httpMock.expectOne(`${api}/budgets/b-new/execution`);
    first.flush(page([budget('b-old', firstMonth)]));

    expect(component.selectedBudgetId()).toBe('b-new');
    expect(component.budgets().map((b) => b.id)).toEqual(['b-new']);
  });

  it('renders the execution through slot budgets.list and handles its limit intents', () => {
    const fixture = TestBed.createComponent(BudgetsComponent);
    fixture.detectChanges();
    httpMock
      .match((req) => !req.url.startsWith(`${api}/budgets`))
      .forEach((req) =>
        req.flush(req.request.url.endsWith('/currencies') ? page([{ id: 'c-rub', code: 'RUB', name: 'Рубль' }]) : emptyPage),
      );
    const component = fixture.componentInstance;
    httpMock.expectOne((req) => req.url === `${api}/budgets`).flush(page([budget('b-1', component.month())]));
    httpMock.expectOne(`${api}/budgets/b-1/execution`).flush({
      budgetId: 'b-1',
      month: component.month(),
      currencyId: 'c-rub',
      categories: [
        { expenseCategoryId: 'cat-food', name: 'Еда', isActive: true, limit: '100', actual: '130', remaining: '-30', isOverspent: true },
      ],
      unbudgeted: { actual: '15' },
      totals: { limit: '100', budgetedActual: '130', remaining: '-30', actual: '145' },
      rateSource: 'ЦБ',
      appliedRates: [],
      excludedOperations: [],
    });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const row = el.querySelector('app-budgets-list tr.is-overspent') as HTMLElement;
    expect(row.textContent).toContain('Еда');
    expect(row.textContent).toContain('Перерасход');
    expect(el.querySelector('app-budgets-list .unbudgeted-row')?.textContent).toContain('Без бюджета');
    expect(component.budgetsListVm().execution?.remainingTitle).toBe('Перерасход');

    (el.querySelector('button[aria-label="Изменить лимит: Еда"]') as HTMLButtonElement).click();
    expect(component.limitState()).toEqual({ categoryId: 'cat-food', limit: '100' });
  });

  it('shows «осталось N · в день M» of a category from the server amounts of GET /reporting/financial-plan (ADR-0017 §13), only formatted', () => {
    const fixture = TestBed.createComponent(BudgetsComponent);
    fixture.detectChanges();
    httpMock
      .match((req) => !req.url.startsWith(`${api}/budgets`) && !req.url.endsWith('/reporting/financial-plan'))
      .forEach((req) =>
        req.flush(req.request.url.endsWith('/currencies') ? page([{ id: 'c-rub', code: 'RUB', name: 'Рубль' }]) : emptyPage),
      );
    const component = fixture.componentInstance;
    const month = component.month();
    httpMock.expectOne((req) => req.url === `${api}/budgets`).flush(page([budget('b-1', month)]));
    const planRequest = httpMock.expectOne((req) => req.url === `${api}/reporting/financial-plan`);
    expect(planRequest.request.params.get('from')).toBe(`${month}-01`);
    const plan = decemberFinancialPlan();
    const money = (amount: string) => ({ amount, currencyId: 'c-rub' });
    plan.budgets = {
      months: [
        {
          month,
          budgets: [
            {
              budgetId: 'b-1',
              currencyId: 'c-rub',
              unbudgetedActual: money('0'),
              excludedOperationCount: 0,
              categories: [
                {
                  expenseCategoryId: 'cat-food',
                  name: 'Еда',
                  limit: money('500'),
                  actual: money('100'),
                  remaining: money('400'),
                  remainingPlannedExpense: money('0'),
                  isOverspent: false,
                  isPlanAboveRemaining: false,
                  estimate: money('400'),
                  estimateFrom: `${month}-06`,
                  estimateTo: `${month}-28`,
                  estimateInForecast: true,
                  remainingToSpend: money('400'),
                  remainingPerDay: money('15.384615384615384615384615385'),
                  remainingDays: 26,
                },
              ],
            },
          ],
        },
      ],
    };
    planRequest.flush(plan);
    httpMock.expectOne(`${api}/budgets/b-1/execution`).flush({
      budgetId: 'b-1',
      month,
      currencyId: 'c-rub',
      categories: [{ expenseCategoryId: 'cat-food', name: 'Еда', isActive: true, limit: '500', actual: '100', remaining: '400', isOverspent: false }],
      unbudgeted: { actual: '0' },
      totals: { limit: '500', budgetedActual: '100', remaining: '400', actual: '100' },
      rateSource: 'ЦБ',
      appliedRates: [],
      excludedOperations: [],
    });
    fixture.detectChanges();

    const pace = (fixture.nativeElement as HTMLElement).querySelector('app-budgets-list [data-remaining-per-day]');
    expect(pace?.textContent?.replace(/\s+/g, ' ').trim()).toBe('осталось 400 RUB · в день 15.38 RUB');
  });

  it('lists only the minimal selected branches of a category and has no «вне категорий» block (issue #141)', () => {
    const fixture = TestBed.createComponent(BudgetsComponent);
    fixture.detectChanges();
    const types = [
      { id: 't-drinks', name: 'Еда и напитки', behaviorKind: 'Expense', isActive: true, parentId: null },
      { id: 't-meat', name: 'Мясо', behaviorKind: 'Expense', isActive: true, parentId: 't-drinks' },
      { id: 't-chicken', name: 'Курица', behaviorKind: 'Expense', isActive: true, parentId: 't-meat' },
      { id: 't-home', name: 'Дом', behaviorKind: 'Expense', isActive: true, parentId: null },
    ];
    httpMock
      .match((req) => !req.url.startsWith(`${api}/budgets`))
      .forEach((req) =>
        req.flush(
          req.request.url.endsWith('/operation-types/tree')
            ? { data: types }
            : req.request.url.endsWith('/expense-categories')
              ? page([{ id: 'c-food', name: 'Еда', isActive: true, operationTypeIds: ['t-chicken', 't-drinks', 't-meat'] }])
              : emptyPage,
        ),
      );
    httpMock.expectOne((req) => req.url === `${api}/budgets`).flush(page([]));
    fixture.componentInstance.selectTab('categories');
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('td.types-col')?.textContent?.trim()).toBe('Еда и напитки');
    expect(el.textContent).not.toContain('вне категорий');
    expect(el.querySelector('.notice')).toBeNull();
  });
});
