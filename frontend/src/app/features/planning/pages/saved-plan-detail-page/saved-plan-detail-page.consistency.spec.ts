import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, ParamMap, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { SavedPlan, SavedPlanMatrix } from '../../../../data-access/financial-plans/financial-plans-api.models';
import { matrixFixture, savedPlanFixture } from '../../saved/saved-plans.testing';
import { SavedPlanDetailPageComponent } from './saved-plan-detail-page.component';

/**
 * Release blocker #100: the cabinet loads by the route (plan id, baseline revision) with the order of the HTTP answers under
 * the test's control — a stale answer is ignored or cancelled, every command is bound to the plan of the route, the baseline
 * comes from the URL, every page of the sources is read and a failed load is not an empty list.
 */

const api = environment.apiBaseUrl;
const page = <T>(data: T[], nextCursor: string | null = null) => ({ data, pagination: { nextCursor, hasMore: nextCursor !== null } });

const revisions = [
  { number: 1, approvedAt: '2026-12-12T10:00:00Z', asOf: '2026-12-12' },
  { number: 2, approvedAt: '2026-12-13T10:00:00Z', asOf: '2026-12-13' },
];
const planA = (overrides: Partial<SavedPlan> = {}) => savedPlanFixture({ id: 'fp-a', name: 'План А', ...overrides });
const planB = (overrides: Partial<SavedPlan> = {}) => savedPlanFixture({ id: 'fp-b', name: 'План Б', ...overrides });
const matrixOf = (plan: SavedPlan, overrides: Partial<SavedPlanMatrix> = {}) =>
  matrixFixture({ planId: plan.id, name: plan.name, from: plan.from, to: plan.to, baseline: null, ...overrides });
const approval = (financialPlanId: string, number: number, asOf: string) => ({
  financialPlanId,
  number,
  approvedAt: `${asOf}T10:00:00Z`,
  asOf,
  parameters: { ...savedPlanFixture({ id: financialPlanId }), months: [] },
  expansion: { asOf, currencyId: 'c-usd', ratesAsOfDate: asOf, rateSource: 'Frankfurter', coverage: { status: 'Complete', reasons: [] }, months: [] },
});
const baseline = (number: number) => ({ number, approvedAt: '2026-12-12T10:00:00Z', asOf: '2026-12-12', ratesAsOfDate: '2026-12-12' });

describe('SavedPlanDetailPageComponent — consistency with the route (#100)', () => {
  let fixture: ComponentFixture<SavedPlanDetailPageComponent>;
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;
  let params: BehaviorSubject<ParamMap>;
  let query: BehaviorSubject<ParamMap>;

  function take(path: string, method = 'GET'): TestRequest {
    return httpMock.expectOne((request) => request.url === `${api}${path}` && request.method === method);
  }

  function pending(path: string, method = 'GET'): TestRequest[] {
    return httpMock.match((request) => request.url === `${api}${path}` && request.method === method);
  }

  function text(): string {
    return ((fixture.nativeElement as HTMLElement).textContent ?? '').replace(/\s+/g, ' ');
  }

  function heading(): string {
    return (fixture.nativeElement as HTMLElement).querySelector('h1')?.textContent?.trim() ?? '';
  }

  function findButton(label: string, root: ParentNode = fixture.nativeElement as HTMLElement): HTMLButtonElement | undefined {
    return [...root.querySelectorAll<HTMLButtonElement>('button')].find((item) => item.textContent?.trim() === label);
  }

  function button(label: string, root?: ParentNode): HTMLButtonElement {
    const found = findButton(label, root);
    expect(found, label).toBeDefined();
    return found!;
  }

  function navigate(id: string, queryParams: Record<string, string> = {}): void {
    query.next(convertToParamMap(queryParams));
    params.next(convertToParamMap({ id }));
    fixture.detectChanges();
  }

  /** Flushes a request unless the page has already cancelled it (a cancelled one cannot answer). */
  function lateFlush(request: TestRequest, body: object): void {
    if (!request.cancelled) {
      request.flush(body);
    }
    fixture.detectChanges();
  }

  function flushLookups(): void {
    take('/currencies').flush(page([{ id: 'c-usd', code: 'USD', name: 'US Dollar' }]));
    take('/operation-types/tree').flush({ data: [{ id: 't-food', name: 'Продукты', behaviorKind: 'Expense', isActive: true }] });
    take('/planned-transactions').flush(page([]));
    take('/loans').flush(page([]));
    take('/funds').flush(page([]));
    take('/expense-categories').flush(page([]));
  }

  function loadPlan(plan: SavedPlan, matrix: SavedPlanMatrix = matrixOf(plan)): void {
    take(`/financial-plans/${plan.id}`).flush(plan);
    take(`/reporting/financial-plans/${plan.id}/matrix`).flush(matrix);
    fixture.detectChanges();
  }

  function setUp(id: string, queryParams: Record<string, string> = {}, lookups = true): void {
    params = new BehaviorSubject(convertToParamMap({ id }));
    query = new BehaviorSubject(convertToParamMap(queryParams));
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      imports: [SavedPlanDetailPageComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: '**', children: [] }]),
        { provide: ActivatedRoute, useValue: { paramMap: params, queryParamMap: query } },
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SavedPlanDetailPageComponent);
    fixture.detectChanges();
    if (lookups) {
      flushLookups();
    }
  }

  beforeEach(() => {
    restoreDialog = stubNativeDialog();
  });

  afterEach(() => {
    fixture.destroy();
    restoreDialog();
    httpMock.verify();
  });

  describe('switching plans', () => {
    beforeEach(() => setUp('fp-a'));

    it('shows only B when A answers after B (A→B, answers B→A)', () => {
      const staleA = take('/financial-plans/fp-a');
      navigate('fp-b');
      loadPlan(planB());
      lateFlush(staleA, planA());
      expect(staleA.cancelled).toBe(true);
      expect(heading()).toBe('План Б');
      expect(pending('/reporting/financial-plans/fp-a/matrix')).toHaveLength(0);
    });

    it('never shows the matrix of A under B', () => {
      take('/financial-plans/fp-a').flush(planA());
      const staleMatrix = take('/reporting/financial-plans/fp-a/matrix');
      navigate('fp-b');
      take('/financial-plans/fp-b').flush(planB());
      fixture.detectChanges();
      const matrixB = take('/reporting/financial-plans/fp-b/matrix');
      lateFlush(staleMatrix, matrixOf(planA(), { totals: { ...matrixFixture().totals, unallocated: '7777' } }));
      expect(staleMatrix.cancelled).toBe(true);
      expect(text()).not.toContain('7 777');
      expect(text()).toContain('Расчёт матрицы');
      matrixB.flush(matrixOf(planB()));
      fixture.detectChanges();
      expect(text()).toContain('Матрица по месяцам');
    });

    it('offers no command while the plan of the route is loading, then sends it to B only', () => {
      loadPlan(planA());
      navigate('fp-b');
      expect(findButton('Утвердить')).toBeUndefined();
      expect(findButton('Активировать')).toBeUndefined();
      loadPlan(planB());
      button('Утвердить').click();
      expect(pending('/financial-plans/fp-a/approve', 'POST')).toHaveLength(0);
      take('/financial-plans/fp-b/approve', 'POST').flush(approval('fp-b', 1, '2026-12-12'));
      loadPlan(planB({ latestRevision: 1, version: 4, revisions: [revisions[0]] }), matrixOf(planB(), { baseline: baseline(1) }));
      expect(heading()).toBe('План Б');
    });

    it('ignores the answer of a command of A that arrives after the switch to B', () => {
      loadPlan(planA({ status: 'Active' }));
      button('В архив').click();
      fixture.detectChanges();
      button('В архив', (fixture.nativeElement as HTMLElement).querySelector('app-dialog')!).click();
      const archive = take('/financial-plans/fp-a/archive', 'POST');
      expect(archive.request.body).toEqual({ version: 3 });
      navigate('fp-b');
      loadPlan(planB());
      lateFlush(archive, planA({ status: 'Archived', version: 4 }));
      expect(heading()).toBe('План Б');
      expect(text()).not.toContain('В архиве');
      expect(pending('/reporting/financial-plans/fp-a/matrix')).toHaveLength(0);
      expect(findButton('Утвердить')?.disabled).toBe(false);
    });

    it('drops the confirmation of A on the switch to B — it cannot archive the wrong plan', () => {
      loadPlan(planA({ status: 'Active' }));
      button('В архив').click();
      fixture.detectChanges();
      navigate('fp-b');
      loadPlan(planB({ status: 'Active' }));
      const dialog = (fixture.nativeElement as HTMLElement).querySelector('app-dialog')!;
      expect(findButton('В архив', dialog)).toBeUndefined();
      fixture.componentInstance.confirmAction();
      expect(pending('/financial-plans/fp-a/archive', 'POST')).toHaveLength(0);
      expect(pending('/financial-plans/fp-b/archive', 'POST')).toHaveLength(0);
    });

    it('does not activate A when the list of plans answers after the switch to B', () => {
      loadPlan(planA());
      button('Активировать').click();
      const list = take('/financial-plans');
      navigate('fp-b');
      loadPlan(planB());
      lateFlush(list, [planA(), planB()]);
      expect(pending('/financial-plans/fp-a/activate', 'POST')).toHaveLength(0);
      expect(pending('/financial-plans/fp-b/activate', 'POST')).toHaveLength(0);
    });

    it('back to A reloads A (back/forward) and shows it, not the remembered B', () => {
      loadPlan(planA());
      navigate('fp-b');
      loadPlan(planB());
      navigate('fp-a');
      expect(findButton('Утвердить')).toBeUndefined();
      loadPlan(planA({ name: 'План А (новое)' }));
      expect(heading()).toBe('План А (новое)');
    });

    it('a plan answered for another id is not shown', () => {
      take('/financial-plans/fp-a').flush(planB());
      fixture.detectChanges();
      expect(heading()).not.toBe('План Б');
      expect(pending('/reporting/financial-plans/fp-b/matrix')).toHaveLength(0);
      expect(text()).toContain('Повторить');
      button('Повторить').click();
      loadPlan(planA());
      expect(heading()).toBe('План А');
    });

    it('keeps commands unavailable while the plan reloads after approve (no double approve)', () => {
      loadPlan(planA());
      button('Утвердить').click();
      take('/financial-plans/fp-a/approve', 'POST').flush(approval('fp-a', 1, '2026-12-12'));
      fixture.detectChanges();
      const reload = take('/financial-plans/fp-a');
      expect(findButton('Утвердить')?.disabled ?? true).toBe(true);
      reload.flush(planA({ version: 4, latestRevision: 1, revisions: [revisions[0]] }));
      take('/reporting/financial-plans/fp-a/matrix').flush(matrixOf(planA(), { baseline: baseline(1) }));
      fixture.detectChanges();
      expect(button('Утвердить').disabled).toBe(false);
    });
  });

  describe('baseline revision', () => {
    const withRevisions = () => planA({ status: 'Active', latestRevision: 2, revisions });

    it('reads the baseline from the URL (reload keeps it)', () => {
      setUp('fp-a', { revision: '1' });
      take('/financial-plans/fp-a').flush(withRevisions());
      const matrix = take('/reporting/financial-plans/fp-a/matrix');
      expect(matrix.request.params.get('revision')).toBe('1');
      matrix.flush(matrixOf(withRevisions(), { baseline: baseline(1) }));
    });

    it('shows the baseline chosen last when the answers come in the other order', () => {
      setUp('fp-a');
      loadPlan(withRevisions(), matrixOf(withRevisions(), { baseline: baseline(2) }));
      fixture.componentInstance.chooseBaseline(1);
      const first = take('/reporting/financial-plans/fp-a/matrix');
      expect(first.request.params.get('revision')).toBe('1');
      fixture.componentInstance.chooseBaseline(2);
      const second = take('/reporting/financial-plans/fp-a/matrix');
      expect(second.request.params.get('revision')).toBe('2');
      second.flush(matrixOf(withRevisions(), { baseline: baseline(2), totals: { ...matrixFixture().totals, unallocated: '2222' } }));
      lateFlush(first, matrixOf(withRevisions(), { baseline: baseline(1), totals: { ...matrixFixture().totals, unallocated: '1111' } }));
      expect(first.cancelled).toBe(true);
      expect(text()).toContain('2 222');
      expect(text()).not.toContain('1 111');
    });

    it('follows the URL on back/forward between baselines', () => {
      setUp('fp-a', { revision: '2' });
      take('/financial-plans/fp-a').flush(withRevisions());
      take('/reporting/financial-plans/fp-a/matrix').flush(matrixOf(withRevisions(), { baseline: baseline(2) }));
      query.next(convertToParamMap({ revision: '1' }));
      fixture.detectChanges();
      const back = take('/reporting/financial-plans/fp-a/matrix');
      expect(back.request.params.get('revision')).toBe('1');
      back.flush(matrixOf(withRevisions(), { baseline: baseline(1) }));
    });

    it('does not reset the chosen baseline after approve (the client does not move the baseline)', () => {
      setUp('fp-a', { revision: '1' });
      take('/financial-plans/fp-a').flush(withRevisions());
      take('/reporting/financial-plans/fp-a/matrix').flush(matrixOf(withRevisions(), { baseline: baseline(1) }));
      fixture.detectChanges();
      button('Утвердить').click();
      take('/financial-plans/fp-a/approve', 'POST').flush(approval('fp-a', 3, '2026-12-13'));
      const approved = withRevisions();
      take('/financial-plans/fp-a').flush({ ...approved, version: 4, latestRevision: 3, revisions: [...revisions, { number: 3, approvedAt: '', asOf: '2026-12-13' }] });
      const matrix = take('/reporting/financial-plans/fp-a/matrix');
      expect(matrix.request.params.get('revision')).toBe('1');
      matrix.flush(matrixOf(withRevisions(), { baseline: baseline(1) }));
    });

    it('does not show a matrix computed for another baseline or period than the plan', () => {
      setUp('fp-a');
      take('/financial-plans/fp-a').flush(withRevisions());
      take('/reporting/financial-plans/fp-a/matrix').flush(matrixOf(withRevisions(), { baseline: baseline(1) }));
      fixture.detectChanges();
      expect(text()).not.toContain('Матрица по месяцам');
      expect(text()).toContain('Повторить');
      button('Повторить').click();
      take('/financial-plans/fp-a').flush(withRevisions());
      take('/reporting/financial-plans/fp-a/matrix').flush(matrixOf(withRevisions(), { baseline: baseline(2), to: '2027-01-31' }));
      fixture.detectChanges();
      expect(text()).not.toContain('Матрица по месяцам');
    });
  });

  describe('sources and reference data', () => {
    const many = (count: number, prefix: string, from = 0) =>
      Array.from({ length: count }, (_, index) => ({
        id: `${prefix}-${from + index + 1}`,
        operationTypeId: 't-rent',
        direction: 'Expense',
        amount: { amount: '10', currencyId: 'c-usd' },
        description: `Операция ${from + index + 1}`,
        startDate: '2027-01-10',
        status: 'Active',
        hasExecutions: false,
        createdAt: '',
        updatedAt: '',
      }));

    function openEditor(): void {
      query.next(convertToParamMap({ tab: 'editor' }));
      fixture.detectChanges();
    }

    it('reads every page of the sources and currencies: an entry linked to the 101st source keeps its name', () => {
      setUp('fp-a', {}, false);
      take('/currencies').flush(page([{ id: 'c-usd', code: 'USD', name: 'US Dollar' }], 'cur-2'));
      const currencies2 = take('/currencies');
      expect(currencies2.request.params.get('cursor')).toBe('cur-2');
      currencies2.flush(page([{ id: 'c-eur', code: 'EUR', name: 'Euro' }]));
      take('/operation-types/tree').flush({ data: [{ id: 't-food', name: 'Продукты', behaviorKind: 'Expense', isActive: true }] });
      take('/planned-transactions').flush(page(many(100, 'p'), 'pt-2'));
      const second = take('/planned-transactions');
      expect(second.request.params.get('cursor')).toBe('pt-2');
      second.flush(page(many(5, 'p', 100)));
      take('/loans').flush(page([]));
      take('/funds').flush(page([]));
      take('/expense-categories').flush(page([]));
      loadPlan(planA({ currencyId: 'c-eur', template: [{ kind: 'PlannedTransaction', sourceId: 'p-101', name: null, amount: null, operationTypeIds: [], excluded: false }] }));
      openEditor();
      const row = (fixture.nativeElement as HTMLElement).querySelector('[data-template-entry][data-source="p-101"]')!;
      expect(row.textContent).toContain('Операция 101');
      expect(text()).toContain('EUR');
      button('Источник').click();
      fixture.detectChanges();
      const options = (fixture.nativeElement as HTMLElement).querySelectorAll('[data-link-source] option');
      expect(options.length).toBe(1 + 105);
    });

    it('a failed load of the sources is an error with retry, not an empty list; retry keeps the choice', () => {
      const loans = Array.from({ length: 3 }, (_, index) => ({ id: `l-${index + 1}`, name: `Кредит ${index + 1}`, status: 'Active' }));
      setUp('fp-a', {}, false);
      take('/currencies').flush(page([{ id: 'c-usd', code: 'USD', name: 'US Dollar' }]));
      take('/operation-types/tree').flush({ data: [{ id: 't-food', name: 'Продукты', behaviorKind: 'Expense', isActive: true }] });
      take('/planned-transactions').flush(page(many(100, 'p'), 'pt-2'));
      take('/planned-transactions').flush({ title: 'boom' }, { status: 500, statusText: 'Server Error' });
      take('/loans').flush(page(loans));
      take('/funds').flush(page([]));
      take('/expense-categories').flush(page([]));
      loadPlan(planA({ template: [{ kind: 'PlannedTransaction', sourceId: 'p-101', name: null, amount: null, operationTypeIds: [], excluded: false }] }));
      openEditor();
      const element = fixture.nativeElement as HTMLElement;
      const row = () => element.querySelector('[data-template-entry][data-source="p-101"]')!;
      expect(row().textContent).not.toContain('Источник недоступен');
      expect(row().textContent).toContain('Название не загружено');
      expect(element.querySelector('[data-sources-error]')).not.toBeNull();

      button('Источник').click();
      fixture.detectChanges();
      const dialog = element.querySelector('app-dialog')!;
      expect(dialog.querySelector('[data-sources-error]')).not.toBeNull();
      // The planned transactions failed — not shown as an empty choice; the loans that loaded can still be chosen.
      const kind = dialog.querySelector<HTMLSelectElement>('[data-link-kind]')!;
      kind.value = 'Loan';
      kind.dispatchEvent(new Event('change'));
      fixture.detectChanges();
      const select = dialog.querySelector<HTMLSelectElement>('[data-link-source]')!;
      select.value = 'l-2';
      select.dispatchEvent(new Event('change'));
      fixture.detectChanges();

      button('Повторить', dialog).click();
      fixture.detectChanges();
      take('/currencies').flush(page([{ id: 'c-usd', code: 'USD', name: 'US Dollar' }]));
      take('/operation-types/tree').flush({ data: [{ id: 't-food', name: 'Продукты', behaviorKind: 'Expense', isActive: true }] });
      take('/planned-transactions').flush(page(many(100, 'p'), 'pt-2'));
      take('/planned-transactions').flush(page(many(5, 'p', 100)));
      take('/loans').flush(page(loans));
      take('/funds').flush(page([]));
      take('/expense-categories').flush(page([]));
      fixture.detectChanges();
      expect(element.querySelector('[data-sources-error]')).toBeNull();
      expect(element.querySelector<HTMLSelectElement>('[data-link-kind]')!.value).toBe('Loan');
      expect(element.querySelector<HTMLSelectElement>('[data-link-source]')!.value).toBe('l-2');
      expect(row().textContent).toContain('Операция 101');
      button('Добавить', element.querySelector('app-dialog')!).click();
      const write = take('/financial-plans/fp-a/template', 'PUT');
      expect(write.request.body.entries).toContainEqual({ kind: 'Loan', sourceId: 'l-2' });
      write.flush(planA({ version: 4 }));
      take('/reporting/financial-plans/fp-a/matrix').flush(matrixOf(planA()));
    });

    it('a failed load of the currencies is an error too, not an amount without a code', () => {
      setUp('fp-a', {}, false);
      take('/currencies').flush({ title: 'boom' }, { status: 503, statusText: 'Unavailable' });
      take('/operation-types/tree').flush({ data: [] });
      take('/planned-transactions').flush(page([]));
      take('/loans').flush(page([]));
      take('/funds').flush(page([]));
      take('/expense-categories').flush(page([]));
      loadPlan(planA());
      expect((fixture.nativeElement as HTMLElement).querySelector('[data-sources-error]')).not.toBeNull();
    });
  });
});
