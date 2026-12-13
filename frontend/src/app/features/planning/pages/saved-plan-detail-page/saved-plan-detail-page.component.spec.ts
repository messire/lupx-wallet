import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { SavedPlan, SavedPlanExpansion } from '../../../../data-access/financial-plans/financial-plans-api.models';
import { SavedPlanDetailPageComponent } from './saved-plan-detail-page.component';

const api = environment.apiBaseUrl;

function plan(overrides: Partial<SavedPlan> = {}): SavedPlan {
  return {
    id: 'fp-1',
    name: 'Год',
    from: '2026-12-01',
    to: '2027-11-30',
    currencyId: 'c-usd',
    scope: 'SpendableIncluded',
    status: 'Draft',
    version: 3,
    latestRevision: 0,
    activatedAt: null,
    archivedAt: null,
    createdAt: '2026-12-12T10:00:00Z',
    updatedAt: '2026-12-12T10:00:00Z',
    editFrom: '2026-12',
    template: [{ kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '600', operationTypeIds: ['t-food'], excluded: false }],
    overrides: [],
    months: [],
    revisions: [],
    ...overrides,
  };
}

const rolling: SavedPlanExpansion = {
  asOf: '2026-12-12',
  currencyId: 'c-usd',
  ratesAsOfDate: '2026-12-12',
  rateSource: 'Frankfurter',
  coverage: { status: 'Partial', reasons: ['Недоступные источники: 1'] },
  months: [
    {
      month: '2026-12',
      closed: false,
      income: '2000',
      assigned: '2600',
      unallocated: '-600',
      items: [{ kind: 'PlannedTransaction', sourceId: 'p-1', name: 'Аренда', direction: 'Expense', amount: null, status: 'Unavailable', reason: 'Плановая операция удалена' }],
    },
  ],
};

describe('SavedPlanDetailPageComponent', () => {
  let fixture: ComponentFixture<SavedPlanDetailPageComponent>;
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;

  function take(path: string, method = 'GET'): TestRequest {
    return httpMock.expectOne((request) => request.url === `${api}${path}` && request.method === method);
  }

  function text(): string {
    return ((fixture.nativeElement as HTMLElement).textContent ?? '').replace(/\s+/g, ' ');
  }

  function button(label: string): HTMLButtonElement {
    const found = [...(fixture.nativeElement as HTMLElement).querySelectorAll<HTMLButtonElement>('button')].find(
      (item) => item.textContent?.trim() === label,
    );
    expect(found, label).toBeDefined();
    return found!;
  }

  beforeEach(async () => {
    restoreDialog = stubNativeDialog();
    await TestBed.configureTestingModule({
      imports: [SavedPlanDetailPageComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: '**', children: [] }]),
        { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({ id: 'fp-1' })) } },
      ],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SavedPlanDetailPageComponent);
    fixture.detectChanges();
    take('/currencies').flush({ data: [{ id: 'c-usd', code: 'USD', name: 'US Dollar' }], pagination: { nextCursor: null, hasMore: false } });
    take('/operation-types').flush({
      data: [{ id: 't-food', name: 'Продукты', behaviorKind: 'Expense', isActive: true }],
      pagination: { nextCursor: null, hasMore: false },
    });
    take('/financial-plans/fp-1').flush(plan());
    take('/reporting/financial-plans/fp-1/rolling-forecast').flush(rolling);
    fixture.detectChanges();
  });

  afterEach(() => {
    fixture.destroy();
    restoreDialog();
    httpMock.verify();
  });

  it('shows the parameters, the everyday assignments and the rolling forecast with unavailable sources', () => {
    const page = text();
    expect(page).toContain('Год');
    expect(page).toContain('Черновик');
    expect(page).toContain('декабрь 2026 – ноябрь 2027');
    expect(page).toContain('Еда');
    expect(page).toContain('Продукты');
    expect(page).toContain('Аренда: Недоступен');
    expect(page).toContain('Недоступные источники: 1');
    expect(button('Активировать')).toBeTruthy();
  });

  it('activates directly when no other plan is active', () => {
    button('Активировать').click();
    take('/financial-plans').flush([plan()]);
    const activate = take('/financial-plans/fp-1/activate', 'POST');
    expect(activate.request.body).toEqual({ version: 3, replaceActive: false });
    activate.flush(plan({ status: 'Active', version: 4 }));
    take('/reporting/financial-plans/fp-1/rolling-forecast').flush(rolling);
    fixture.detectChanges();
    expect(text()).toContain('Активный');
  });

  it('asks before replacing another active plan and sends the confirmation', () => {
    button('Активировать').click();
    take('/financial-plans').flush([plan(), plan({ id: 'fp-0', name: 'Старый', status: 'Active' })]);
    fixture.detectChanges();
    expect(text()).toContain('План «Старый» уйдёт в архив');
    button('Заменить').click();
    const activate = take('/financial-plans/fp-1/activate', 'POST');
    expect(activate.request.body).toEqual({ version: 3, replaceActive: true });
    activate.flush(plan({ status: 'Active', version: 4 }));
    take('/reporting/financial-plans/fp-1/rolling-forecast').flush(rolling);
  });

  it('removes an assignment by rewriting the template with the plan version', () => {
    button('Убрать').click();
    const template = take('/financial-plans/fp-1/template', 'PUT');
    expect(template.request.body).toEqual({ version: 3, entries: [] });
    template.flush(plan({ version: 4, template: [] }));
    take('/reporting/financial-plans/fp-1/rolling-forecast').flush(rolling);
    fixture.detectChanges();
    expect(text()).toContain('Назначений нет');
  });

  it('approves and shows the new revision', () => {
    button('Утвердить').click();
    take('/financial-plans/fp-1/approve', 'POST').flush({
      financialPlanId: 'fp-1',
      number: 1,
      approvedAt: '2026-12-12T10:00:00Z',
      asOf: '2026-12-12',
      parameters: { ...plan(), months: [] },
      expansion: rolling,
    });
    take('/financial-plans/fp-1').flush(plan({ latestRevision: 1, revisions: [{ number: 1, approvedAt: '2026-12-12T10:00:00Z', asOf: '2026-12-12' }] }));
    take('/reporting/financial-plans/fp-1/rolling-forecast').flush(rolling);
    fixture.detectChanges();
    expect(text()).toContain('Ревизия 1 · на 2026-12-12');
  });
});
