import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { flushOperationTypeTree } from '@shared/testing/operation-types.testing';
import { ORACLE_PACING } from '../../spending/spending-plans.testing';
import { SpendingPlanFormComponent } from '../../components/spending-plan-form/spending-plan-form.component';
import { SpendingPlanDetailPageComponent } from './spending-plan-detail-page.component';

const api = environment.apiBaseUrl;

describe('SpendingPlanDetailPageComponent', () => {
  let fixture: ComponentFixture<SpendingPlanDetailPageComponent>;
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
      imports: [SpendingPlanDetailPageComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: '**', children: [] }]),
        { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({ id: 'sp-1' })) } },
      ],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SpendingPlanDetailPageComponent);
    fixture.detectChanges();
    take('/currencies').flush({ data: [{ id: 'c-usd', code: 'USD', name: 'US Dollar' }], pagination: { nextCursor: null, hasMore: false } });
    take('/reporting/spending-plans/sp-1').flush(ORACLE_PACING);
    fixture.detectChanges();
  });

  afterEach(() => {
    fixture.destroy();
    restoreDialog();
    httpMock.verify();
  });

  function openForm(): SpendingPlanFormComponent {
    button('Изменить').click();
    fixture.detectChanges();
    take('/wallets').flush({ data: [], pagination: { nextCursor: null, hasMore: false } });
    flushOperationTypeTree(httpMock);
    fixture.detectChanges();
    return fixture.debugElement.query((node) => node.componentInstance instanceof SpendingPlanFormComponent).componentInstance as SpendingPlanFormComponent;
  }

  it('shows the plan from the read model with the header actions of an active plan', () => {
    expect(fixture.nativeElement.querySelector('h1')?.textContent).toBe('Декабрь');
    expect(text()).toContain('в среднем на день, включая сегодня');
    expect(text()).toContain('сегодня');
    expect(fixture.nativeElement.querySelectorAll('app-spending-plan-chart svg[role="img"]').length).toBe(4);
    button('Завершить досрочно');
  });

  it('a name change is saved without the recalculation confirmation', () => {
    const form = openForm();
    form.form.controls.name.setValue('Новый год');
    form.submit();
    fixture.detectChanges();
    const patch = take('/spending-plans/sp-1', 'PATCH');
    expect(patch.request.body).toEqual({ name: 'Новый год' });
    patch.flush({ ...ORACLE_PACING.summary.plan, name: 'Новый год' });
    take('/reporting/spending-plans/sp-1').flush(ORACLE_PACING);
  });

  it('a base change asks «Показатели плана будут пересчитаны…» and sends confirmRecalculation only after the confirmation', () => {
    const form = openForm();
    form.form.controls.amount.setValue('900');
    form.submit();
    fixture.detectChanges();
    httpMock.expectNone((request) => request.method === 'PATCH');
    expect(text()).toContain('Показатели плана будут пересчитаны по новым параметрам');

    button('Пересчитать').click();
    const patch = take('/spending-plans/sp-1', 'PATCH');
    expect(patch.request.body).toEqual({ amount: '900', confirmRecalculation: true });
    patch.flush({ ...ORACLE_PACING.summary.plan, amount: '900' });
    take('/reporting/spending-plans/sp-1').flush(ORACLE_PACING);
  });

  it('finishes early and deletes only after a confirmation', () => {
    button('Завершить досрочно').click();
    fixture.detectChanges();
    httpMock.expectNone(`${api}/spending-plans/sp-1/finish`);
    button('Завершить').click();
    take('/spending-plans/sp-1/finish', 'POST').flush({ ...ORACLE_PACING.summary.plan, status: 'Completed', finishedOn: '2026-12-07' });
    take('/reporting/spending-plans/sp-1').flush(ORACLE_PACING);
    fixture.detectChanges();

    button('Удалить').click();
    fixture.detectChanges();
    expect(text()).toContain('План «Декабрь» будет удалён');
    const confirm = [...fixture.nativeElement.querySelectorAll('app-dialog button')].filter((item: HTMLButtonElement) => item.textContent?.trim() === 'Удалить').at(-1) as HTMLButtonElement;
    confirm.click();
    take('/spending-plans/sp-1', 'DELETE').flush(null, { status: 204, statusText: 'No Content' });
  });
});
