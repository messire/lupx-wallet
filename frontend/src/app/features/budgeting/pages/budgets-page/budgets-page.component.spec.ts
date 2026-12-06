import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../../../environments/environment';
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
});
