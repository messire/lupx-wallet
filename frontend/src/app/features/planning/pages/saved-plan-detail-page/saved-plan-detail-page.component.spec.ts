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
const approved = (number: number, asOf = '2026-12-12') =>
  ({ number, kind: 'Approved' as const, action: null, recordedAt: `${asOf}T10:00:00Z`, asOf, planVersion: null });
/** The default baseline of the matrix: the latest revision approved before #114. */
const latestApproved = (plan: SavedPlan) => Math.max(0, ...plan.history.filter((h) => h.kind === 'Approved').map((h) => h.number));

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
    take('/reporting/financial-plans/fp-1/matrix').flush(matrixFixture({ baseline: latestApproved(plan) > 0 ? baselineOf(latestApproved(plan)) : null }));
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

  it('shows the parameters and the matrix with the reconciliation with the main page, without activation or approval', () => {
    const content = text();
    expect(content).toContain('Год');
    expect(content).toContain('Открыт');
    expect(content).toContain('декабрь 2026 – ноябрь 2027');
    expect(content).toContain('Матрица по месяцам');
    expect(content).toContain('Совпадает');
    expect(content).toContain('Остаток для жизни');
    const header = (fixture.nativeElement as HTMLElement).querySelector('.screen-header__actions')!;
    expect([...header.querySelectorAll('button')].map((item) => item.textContent?.trim())).toEqual(['В архив']);
  });

  it('archives an open plan after the confirmation; only an archived plan offers deletion', () => {
    button('В архив').click();
    fixture.detectChanges();
    const dialog = (fixture.nativeElement as HTMLElement).querySelector('app-dialog')!;
    expect(dialog.textContent).toContain('Архивный план не влияет на прогноз и дневной лимит');
    button('В архив', dialog).click();
    const archive = take('/financial-plans/fp-1/archive', 'POST');
    expect(archive.request.body).toEqual({ version: 3 });
    archive.flush(savedPlanFixture({ status: 'Archived', version: 4 }));
    take('/reporting/financial-plans/fp-1/matrix').flush(matrixFixture({ status: 'Archived' }));
    fixture.detectChanges();
    expect(text()).toContain('В архиве');
    expect(button('Удалить')).toBeTruthy();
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

  it('reloads the matrix against the chosen baseline revision approved before #114', () => {
    fixture.componentInstance.load();
    flushPlan(savedPlanFixture({ latestRevision: 3, history: [approved(1), approved(2, '2026-12-13'), { ...approved(3), kind: 'Change', action: 'TemplateChanged', planVersion: 3 }] }));
    const select = (fixture.nativeElement as HTMLElement).querySelector<HTMLSelectElement>('[data-baseline-select]')!;
    expect([...select.options].map((option) => option.textContent?.trim())).toEqual(['Последней ревизией', 'Ревизией 1', 'Ревизией 2']);
    select.value = '1';
    select.dispatchEvent(new Event('change'));
    const request = httpMock.expectOne((r) => r.url === `${api}/reporting/financial-plans/fp-1/matrix`);
    expect(request.request.params.get('revision')).toBe('1');
    request.flush(matrixFixture({ baseline: baselineOf(1) }));
  });

  it('lists the automatic history and opens a change record without an expansion', () => {
    query.next(convertToParamMap({ tab: 'revisions' }));
    fixture.detectChanges();
    expect(text()).toContain('История изменений');
    expect(text()).toContain('1 · Создан');
    expect(text()).toContain('2 · Шаблон');
    button('3 · Месяц').click();
    take('/financial-plans/fp-1/revisions/3').flush({
      financialPlanId: 'fp-1',
      number: 3,
      kind: 'Change',
      action: 'MonthChanged',
      planVersion: 3,
      recordedAt: '2026-12-12T10:00:00Z',
      approvedAt: null,
      asOf: '2026-12-12',
      parameters: { ...savedPlanFixture(), months: [] },
      changes: { month: '2027-01', entries: [] },
      expansion: null,
    });
    fixture.detectChanges();
    const record = (fixture.nativeElement as HTMLElement).querySelector('[data-revision]')!;
    expect(record.textContent).toContain('3 · Месяц · на 2026-12-12');
    expect(record.querySelector('table')).toBeNull();
  });
});
