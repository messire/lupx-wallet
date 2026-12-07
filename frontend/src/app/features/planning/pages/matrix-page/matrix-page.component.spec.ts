import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { environment } from '../../../../../environments/environment';
import { FIXTURE_TYPE_RENT, FIXTURE_TYPE_SALARY, FIXTURE_USD, decemberFinancialPlan } from '../../../../data-access/reporting/financial-plan.testing';
import { PlanningMatrixComponent } from './matrix-page.component';

const api = environment.apiBaseUrl;
const page = (data: unknown[]) => ({ data, pagination: { nextCursor: null, hasMore: false } });

describe('PlanningMatrixComponent (Финансовый план)', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [PlanningMatrixComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
    await TestBed.inject(Router).navigateByUrl('/?month=2026-12&horizon=1');
  });

  afterEach(() => TestBed.resetTestingModule());

  function flushLookups(): void {
    httpMock.match((req) => req.url === `${api}/currencies`).forEach((req) => req.flush(page([{ id: FIXTURE_USD, code: 'USD', name: 'Доллар' }])));
    httpMock.match((req) => req.url === `${api}/operation-types/tree`).forEach((req) =>
      req.flush(
        page([
          { id: FIXTURE_TYPE_SALARY, name: 'Зарплата', behaviorKind: 'Income' },
          { id: FIXTURE_TYPE_RENT, name: 'Аренда', behaviorKind: 'Expense' },
        ]),
      ),
    );
    httpMock.match((req) => req.url === `${api}/planned-transactions` || req.url === `${api}/loans`).forEach((req) => req.flush(page([])));
  }

  const planRequests = () => httpMock.match((req) => req.url === `${api}/reporting/financial-plan`);

  async function render() {
    const fixture = TestBed.createComponent(PlanningMatrixComponent);
    fixture.detectChanges();
    flushLookups();
    return fixture;
  }

  it('asks for horizon months and renders the read model numbers', async () => {
    const fixture = await render();
    const requests = planRequests();
    expect(requests).toHaveLength(1); // the first request already asks for the horizon (UX-03, N5)
    const last = requests[requests.length - 1];
    expect(last.request.params.get('from')).toBe('2026-12-01');
    expect(last.request.params.get('to')).toBe('2026-12-31');
    last.flush(decemberFinancialPlan());
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    const element: HTMLElement = fixture.nativeElement;
    expect(element.querySelector('.matrix-scroll')).not.toBeNull();
    expect(element.querySelector('thead')?.textContent).toContain('Дек 2026');
    const rows = [...element.querySelectorAll('tbody tr')].map((tr) => tr.textContent?.replace(/\s+/g, ' ').trim());
    expect(rows).toContain('Зарплата 4 000');
    expect(rows).toContain('Итого расходы 1 815');
    expect(rows).toContain('Деньги на конец 3 385');
    expect(element.textContent).toContain('Кошельки «в общей сумме»');
    expect(element.querySelector('a.matrix__link[href*="loanId"]')).not.toBeNull();
  });

  it('switches the mode and expands a type row to its plans', async () => {
    const fixture = await render();
    const requests = planRequests();
    requests[requests.length - 1].flush(decemberFinancialPlan());
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;

    const planButton = [...element.querySelectorAll<HTMLButtonElement>('.segmented__item')].find((b) => b.textContent?.trim() === 'План')!;
    planButton.click();
    fixture.detectChanges();
    expect(planButton.getAttribute('aria-pressed')).toBe('true');

    const toggle = element.querySelector<HTMLButtonElement>('button[aria-label="Раскрыть: Аренда"]')!;
    toggle.click();
    fixture.detectChanges();
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    const details = element.querySelectorAll('tr.matrix__row--detail');
    expect(details.length).toBe(2);
    expect(details[0].querySelector('a')?.getAttribute('href')).toContain('/planning/plans?planId=');
  });

  it('shows the error with retry, which reloads', async () => {
    const fixture = await render();
    const requests = planRequests();
    requests[requests.length - 1].flush({ title: 'Ошибка' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;
    const retry = [...element.querySelectorAll('button')].find((b) => b.textContent?.trim() === 'Повторить')!;
    expect(retry).toBeTruthy();
    retry.click();
    expect(planRequests().length).toBe(1);
  });
});
