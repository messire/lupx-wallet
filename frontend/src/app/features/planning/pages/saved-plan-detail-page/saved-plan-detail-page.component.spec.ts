import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject, of } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { SavedPlan } from '../../../../data-access/financial-plans/financial-plans-api.models';
import { matrixFixture, savedPlanFixture } from '../../saved/saved-plans.testing';
import { SavedPlanDetailPageComponent } from './saved-plan-detail-page.component';

const api = environment.apiBaseUrl;
const baselineOf = (number: number) => ({ number, approvedAt: '2026-12-12T10:00:00Z', asOf: '2026-12-12', ratesAsOfDate: '2026-12-12' });
const page = <T>(data: T[]) => ({ data, pagination: { nextCursor: null, hasMore: false } });

describe('SavedPlanDetailPageComponent', () => {
  let fixture: ComponentFixture<SavedPlanDetailPageComponent>;
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;
  let query: BehaviorSubject<ReturnType<typeof convertToParamMap>>;

  function take(path: string, method = 'GET'): TestRequest {
    return httpMock.expectOne((request) => request.url === `${api}${path}` && request.method === method);
  }

  function text(): string {
    return ((fixture.nativeElement as HTMLElement).textContent ?? '').replace(/\s+/g, ' ');
  }

  function button(label: string, root: ParentNode = fixture.nativeElement as HTMLElement): HTMLButtonElement {
    const found = [...root.querySelectorAll<HTMLButtonElement>('button')].find((item) => item.textContent?.trim() === label);
    expect(found, label).toBeDefined();
    return found!;
  }

  function flushPlan(plan: SavedPlan): void {
    take('/financial-plans/fp-1').flush(plan);
    take('/reporting/financial-plans/fp-1/matrix').flush(matrixFixture({ baseline: plan.latestRevision > 0 ? baselineOf(plan.latestRevision) : null }));
    fixture.detectChanges();
  }

  function openEditor(): void {
    query.next(convertToParamMap({ tab: 'editor' }));
    fixture.detectChanges();
  }

  beforeEach(async () => {
    restoreDialog = stubNativeDialog();
    query = new BehaviorSubject(convertToParamMap({}));
    await TestBed.configureTestingModule({
      imports: [SavedPlanDetailPageComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: '**', children: [] }]),
        { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({ id: 'fp-1' })), queryParamMap: query } },
      ],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SavedPlanDetailPageComponent);
    fixture.detectChanges();
    take('/currencies').flush(page([{ id: 'c-usd', code: 'USD', name: 'US Dollar' }]));
    take('/operation-types/tree').flush({ data: [{ id: 't-food', name: 'Продукты', behaviorKind: 'Expense', isActive: true }] });
    take('/planned-transactions').flush(page([
      { id: 'p-1', operationTypeId: 't-rent', direction: 'Expense', amount: { amount: '1500', currencyId: 'c-usd' }, description: 'Аренда', startDate: '2027-01-10', status: 'Active', hasExecutions: false, createdAt: '', updatedAt: '' },
    ]));
    take('/loans').flush(page([{ id: 'l-1', name: 'Ипотека', status: 'Active' }]));
    take('/funds').flush(page([{ id: 'f-1', name: 'Отпуск' }]));
    take('/expense-categories').flush(page([{ id: 'cat-1', name: 'Продукты', isActive: true, operationTypeIds: ['t-food'] }]));
    flushPlan(savedPlanFixture());
  });

  afterEach(() => {
    fixture.destroy();
    restoreDialog();
    httpMock.verify();
  });

  it('shows the parameters and the matrix with the reconciliation with the main page', () => {
    const content = text();
    expect(content).toContain('Год');
    expect(content).toContain('Черновик');
    expect(content).toContain('декабрь 2026 – ноябрь 2027');
    expect(content).toContain('Матрица по месяцам');
    expect(content).toContain('Совпадает');
    expect(content).toContain('Остаток для жизни');
    expect(button('Активировать')).toBeTruthy();
  });

  it('activates directly when no other plan is active', () => {
    button('Активировать').click();
    take('/financial-plans').flush([savedPlanFixture()]);
    const activate = take('/financial-plans/fp-1/activate', 'POST');
    expect(activate.request.body).toEqual({ version: 3, replaceActive: false });
    activate.flush(savedPlanFixture({ status: 'Active', version: 4 }));
    take('/reporting/financial-plans/fp-1/matrix').flush(matrixFixture());
    fixture.detectChanges();
    expect(text()).toContain('Активный');
  });

  it('asks before replacing another active plan and sends the confirmation', () => {
    button('Активировать').click();
    take('/financial-plans').flush([savedPlanFixture(), savedPlanFixture({ id: 'fp-0', name: 'Старый', status: 'Active' })]);
    fixture.detectChanges();
    expect(text()).toContain('План «Старый» уйдёт в архив');
    button('Заменить').click();
    const activate = take('/financial-plans/fp-1/activate', 'POST');
    expect(activate.request.body).toEqual({ version: 3, replaceActive: true });
    activate.flush(savedPlanFixture({ status: 'Active', version: 4 }));
    take('/reporting/financial-plans/fp-1/matrix').flush(matrixFixture());
  });

  it('removes a template entry in the editor by rewriting the template with the plan version', () => {
    openEditor();
    expect(text()).toContain('Шаблон месяца');
    const row = (fixture.nativeElement as HTMLElement).querySelector('[data-template-entry][data-source="p-1"]')!;
    expect(row.textContent).toContain('Аренда');
    button('Убрать', row).click();
    const template = take('/financial-plans/fp-1/template', 'PUT');
    expect(template.request.body).toEqual({
      version: 3,
      entries: [{ kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '600', operationTypeIds: ['t-food'] }],
    });
    template.flush(savedPlanFixture({ version: 4 }));
    take('/reporting/financial-plans/fp-1/matrix').flush(matrixFixture());
  });

  it('excludes a source in one month through the month override', () => {
    openEditor();
    const row = (fixture.nativeElement as HTMLElement).querySelector('[data-month-entry][data-source="p-1"]')!;
    button('Исключить', row).click();
    const month = take('/financial-plans/fp-1/months/2026-12', 'PUT');
    expect(month.request.body).toEqual({ version: 3, entries: [{ kind: 'PlannedTransaction', sourceId: 'p-1', excluded: true }] });
    month.flush(savedPlanFixture({ version: 4 }));
    take('/reporting/financial-plans/fp-1/matrix').flush(matrixFixture());
  });

  it('reloads the matrix against the chosen baseline revision', () => {
    const revisions = [
      { number: 1, approvedAt: '2026-12-12T10:00:00Z', asOf: '2026-12-12' },
      { number: 2, approvedAt: '2026-12-13T10:00:00Z', asOf: '2026-12-13' },
    ];
    button('Активировать').click();
    take('/financial-plans').flush([savedPlanFixture()]);
    take('/financial-plans/fp-1/activate', 'POST').flush(savedPlanFixture({ status: 'Active', version: 4, latestRevision: 2, revisions }));
    take('/reporting/financial-plans/fp-1/matrix').flush(matrixFixture({ baseline: baselineOf(2) }));
    fixture.detectChanges();
    const select = (fixture.nativeElement as HTMLElement).querySelector<HTMLSelectElement>('[data-baseline-select]')!;
    select.value = '1';
    select.dispatchEvent(new Event('change'));
    const request = httpMock.expectOne((r) => r.url === `${api}/reporting/financial-plans/fp-1/matrix`);
    expect(request.request.params.get('revision')).toBe('1');
    request.flush(matrixFixture({ baseline: baselineOf(1) }));
  });

  it('approves and shows the new revision', () => {
    button('Утвердить').click();
    take('/financial-plans/fp-1/approve', 'POST').flush({
      financialPlanId: 'fp-1',
      number: 1,
      approvedAt: '2026-12-12T10:00:00Z',
      asOf: '2026-12-12',
      parameters: { ...savedPlanFixture(), months: [] },
      expansion: { asOf: '2026-12-12', currencyId: 'c-usd', ratesAsOfDate: '2026-12-12', rateSource: 'Frankfurter', coverage: { status: 'Complete', reasons: [] }, months: [] },
    });
    flushPlan(savedPlanFixture({ latestRevision: 1, revisions: [{ number: 1, approvedAt: '2026-12-12T10:00:00Z', asOf: '2026-12-12' }] }));
    query.next(convertToParamMap({ tab: 'revisions' }));
    fixture.detectChanges();
    expect(text()).toContain('Ревизия 1 · на 2026-12-12');
  });
});
