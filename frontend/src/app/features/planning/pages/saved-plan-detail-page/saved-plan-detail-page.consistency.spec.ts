import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, ParamMap, Router, convertToParamMap, provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { BehaviorSubject } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { SavedPlan, SavedPlanMatrix } from '../../../../data-access/financial-plans/financial-plans-api.models';
import { matrixFixture, savedPlanFixture } from '../../saved/saved-plans.testing';
import { SavedPlanDetailPageComponent } from './saved-plan-detail-page.component';

/**
 * Release blocker #100: the cabinet loads by the route (plan id) with the order of the HTTP answers under the test's control —
 * a stale answer is ignored or cancelled, every command is bound to the plan of the route, the matrix is always against the
 * current version (#115: no baseline, a legacy `?revision` does not choose one), every page of the sources is read and a
 * failed load is not an empty list.
 */

const api = environment.apiBaseUrl;
const page = <T>(data: T[], nextCursor: string | null = null) => ({ data, pagination: { nextCursor, hasMore: nextCursor !== null } });

/** Revisions approved before #114 — read-only history since #115 (no baseline of the matrix). */
const revisions = [
  { number: 1, kind: 'Approved' as const, action: null, recordedAt: '2026-12-12T10:00:00Z', asOf: '2026-12-12', planVersion: null },
  { number: 2, kind: 'Approved' as const, action: null, recordedAt: '2026-12-13T10:00:00Z', asOf: '2026-12-13', planVersion: null },
];
const planA = (overrides: Partial<SavedPlan> = {}) => savedPlanFixture({ id: 'fp-a', name: 'План А', ...overrides });
const planB = (overrides: Partial<SavedPlan> = {}) => savedPlanFixture({ id: 'fp-b', name: 'План Б', ...overrides });
const matrixOf = (plan: SavedPlan, overrides: Partial<SavedPlanMatrix> = {}) =>
  matrixFixture({ planId: plan.id, name: plan.name, from: plan.from, to: plan.to, ...overrides });

describe('SavedPlanDetailPageComponent — consistency with the route (#100)', () => {
  let fixture: ComponentFixture<SavedPlanDetailPageComponent>;
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;
  let params: BehaviorSubject<ParamMap>;
  let query: BehaviorSubject<ParamMap>;
  let navigations: Record<string, unknown>[];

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
    take('/wallets').flush(page([]));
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
    navigations = [];
    vi.spyOn(TestBed.inject(Router), 'navigate').mockImplementation((commands, extras) => {
      navigations.push(extras?.queryParams ?? {});
      return Promise.resolve(true);
    });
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
      expect(text()).toContain('Расчёт плана');
      matrixB.flush(matrixOf(planB()));
      fixture.detectChanges();
      expect(text()).toContain('План/факт по месяцам');
    });

    it('offers no command while the plan of the route is loading, then sends it to B only', () => {
      loadPlan(planA());
      navigate('fp-b');
      expect(findButton('В архив')).toBeUndefined();
      loadPlan(planB());
      button('В архив').click();
      fixture.detectChanges();
      button('В архив', (fixture.nativeElement as HTMLElement).querySelector('app-dialog[data-confirm]')!).click();
      expect(pending('/financial-plans/fp-a/archive', 'POST')).toHaveLength(0);
      take('/financial-plans/fp-b/archive', 'POST').flush(planB({ status: 'Archived', version: 4 }));
      take('/reporting/financial-plans/fp-b/matrix').flush(matrixOf(planB(), { status: 'Archived' }));
      fixture.detectChanges();
      expect(heading()).toBe('План Б');
    });

    it('ignores the answer of a command of A that arrives after the switch to B', () => {
      loadPlan(planA({ status: 'Open' }));
      button('В архив').click();
      fixture.detectChanges();
      button('В архив', (fixture.nativeElement as HTMLElement).querySelector('app-dialog[data-confirm]')!).click();
      const archive = take('/financial-plans/fp-a/archive', 'POST');
      expect(archive.request.body).toEqual({ version: 3 });
      navigate('fp-b');
      loadPlan(planB());
      lateFlush(archive, planA({ status: 'Archived', version: 4 }));
      expect(heading()).toBe('План Б');
      expect(text()).not.toContain('В архиве');
      expect(pending('/reporting/financial-plans/fp-a/matrix')).toHaveLength(0);
      expect(findButton('В архив')?.disabled).toBe(false);
    });

    it('drops the confirmation of A on the switch to B — it cannot archive the wrong plan', () => {
      loadPlan(planA({ status: 'Open' }));
      button('В архив').click();
      fixture.detectChanges();
      navigate('fp-b');
      loadPlan(planB({ status: 'Open' }));
      const dialog = (fixture.nativeElement as HTMLElement).querySelector('app-dialog[data-confirm]')!;
      expect(findButton('В архив', dialog)).toBeUndefined();
      fixture.componentInstance.confirmAction();
      expect(pending('/financial-plans/fp-a/archive', 'POST')).toHaveLength(0);
      expect(pending('/financial-plans/fp-b/archive', 'POST')).toHaveLength(0);
    });

    it('back to A reloads A (back/forward) and shows it, not the remembered B', () => {
      loadPlan(planA());
      navigate('fp-b');
      loadPlan(planB());
      navigate('fp-a');
      expect(findButton('В архив')).toBeUndefined();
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

    it('keeps commands unavailable while a command runs (no double archive)', () => {
      loadPlan(planA());
      button('В архив').click();
      fixture.detectChanges();
      button('В архив', (fixture.nativeElement as HTMLElement).querySelector('app-dialog[data-confirm]')!).click();
      const archive = take('/financial-plans/fp-a/archive', 'POST');
      fixture.detectChanges();
      expect(findButton('В архив')?.disabled ?? true).toBe(true);
      archive.flush(planA({ status: 'Archived', version: 4 }));
      take('/reporting/financial-plans/fp-a/matrix').flush(matrixOf(planA(), { status: 'Archived' }));
      fixture.detectChanges();
      expect(button('Удалить').disabled).toBe(false);
    });
  });

  describe('no baseline (#115), old links (#116)', () => {
    const withRevisions = () => planA({ latestRevision: 2, history: revisions });
    const record = (number: number) => ({
      financialPlanId: 'fp-a',
      number,
      kind: 'Approved',
      action: null,
      planVersion: null,
      recordedAt: '2026-12-12T10:00:00Z',
      approvedAt: '2026-12-12T10:00:00Z',
      asOf: '2026-12-12',
      parameters: { ...withRevisions(), status: 'Active', months: [] },
      changes: null,
      expansion: null,
    });

    it('a legacy ?revision opens the read-only history with that record; the matrix is against the current version', () => {
      setUp('fp-a', { revision: '1' });
      expect(navigations).toContainEqual({ tab: 'history', entry: 1, revision: null });
      take('/financial-plans/fp-a/revisions/1').flush(record(1));
      take('/financial-plans/fp-a').flush(withRevisions());
      const matrix = take('/reporting/financial-plans/fp-a/matrix');
      expect(matrix.request.params.has('revision')).toBe(false);
      matrix.flush(matrixOf(withRevisions()));
      fixture.detectChanges();
      expect((fixture.nativeElement as HTMLElement).querySelector('[data-revision]')?.getAttribute('data-number')).toBe('1');
      expect((fixture.nativeElement as HTMLElement).querySelector('[data-plan-fact]')).toBeNull();
    });

    it('?tab=matrix is plan/fact (rewritten with replaceUrl); another history record does not reload the matrix', () => {
      setUp('fp-a', { tab: 'matrix' });
      expect(navigations).toContainEqual({ tab: 'plan-fact', entry: null, revision: null });
      take('/financial-plans/fp-a').flush(withRevisions());
      take('/reporting/financial-plans/fp-a/matrix').flush(matrixOf(withRevisions()));
      fixture.detectChanges();
      expect(text()).toContain('План/факт по месяцам');
      query.next(convertToParamMap({ tab: 'history', entry: '2' }));
      fixture.detectChanges();
      take('/financial-plans/fp-a/revisions/2').flush(record(2));
      expect(pending('/reporting/financial-plans/fp-a/matrix')).toEqual([]);
    });

    it('reloads the matrix of the new version after a saved change and shows the latest answer only', () => {
      setUp('fp-a', { tab: 'editor' });
      take('/financial-plans/fp-a').flush(withRevisions());
      take('/reporting/financial-plans/fp-a/matrix').flush(matrixOf(withRevisions(), { months: [matrixFixture().months[0]] }));
      fixture.detectChanges();
      fixture.componentInstance.createEveryday({ name: 'Еда', amount: '100', operationTypeIds: ['t-food'], where: { scope: 'template' } });
      take('/financial-plans/fp-a/template', 'PUT').flush({ ...withRevisions(), version: 4, latestRevision: 3 });
      const months = [{ ...matrixFixture().months[0], unallocated: '2222' }];
      take('/reporting/financial-plans/fp-a/matrix').flush(matrixOf(withRevisions(), { months }));
      fixture.detectChanges();
      expect((fixture.nativeElement as HTMLElement).querySelector('[data-kpi="unallocated"]')?.textContent?.replace(/\s/g, ' ')).toContain('2 222');
    });

    it('does not show a matrix computed for another period than the plan', () => {
      setUp('fp-a');
      take('/financial-plans/fp-a').flush(withRevisions());
      take('/reporting/financial-plans/fp-a/matrix').flush(matrixOf(withRevisions(), { to: '2027-01-31' }));
      fixture.detectChanges();
      expect(text()).not.toContain('План/факт по месяцам');
      expect(text()).toContain('Повторить');
      button('Повторить').click();
      take('/financial-plans/fp-a').flush(withRevisions());
      take('/reporting/financial-plans/fp-a/matrix').flush(matrixOf(withRevisions(), { to: '2027-01-31' }));
      fixture.detectChanges();
      expect(text()).not.toContain('План/факт по месяцам');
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

    function openLink(group = 'Payments'): HTMLElement {
      query.next(convertToParamMap({ tab: 'editor' }));
      fixture.detectChanges();
      (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>(`[data-group-add="${group}"]`)!.click();
      fixture.detectChanges();
      const dialog = (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>('[data-entry-dialog]')!;
      dialog.querySelector<HTMLButtonElement>('[data-mode="link"]')!.click();
      fixture.detectChanges();
      return dialog;
    }

    function flushRest(loans: object[] = []): void {
      take('/loans').flush(page(loans));
      take('/funds').flush(page([]));
      take('/expense-categories').flush(page([]));
      take('/wallets').flush(page([]));
    }

    it('reads every page of the sources and currencies: all 105 records can be found and linked, not the first 100', () => {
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
      flushRest();
      loadPlan(planA({ currencyId: 'c-eur' }));
      expect(text()).toContain('EUR');
      const dialog = openLink();
      expect(dialog.querySelectorAll('[data-option]').length).toBe(105);
      const search = dialog.querySelector<HTMLInputElement>('[data-entry-search]')!;
      search.value = 'Операция 101';
      search.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      expect([...dialog.querySelectorAll('[data-option]')].map((o) => o.getAttribute('data-option'))).toEqual(['p-101']);
    });

    it('a failed load of the sources is an error with retry, not an empty list; retry keeps the choice', () => {
      const loans = Array.from({ length: 3 }, (_, index) => ({ id: `l-${index + 1}`, name: `Кредит ${index + 1}`, status: 'Active', currencyId: 'c-usd', amountToRepay: { amount: '100', currencyId: 'c-usd' }, createdAt: `2026-12-0${index + 1}` }));
      setUp('fp-a', {}, false);
      take('/currencies').flush(page([{ id: 'c-usd', code: 'USD', name: 'US Dollar' }]));
      take('/operation-types/tree').flush({ data: [{ id: 't-food', name: 'Продукты', behaviorKind: 'Expense', isActive: true }] });
      take('/planned-transactions').flush(page(many(100, 'p'), 'pt-2'));
      take('/planned-transactions').flush({ title: 'boom' }, { status: 500, statusText: 'Server Error' });
      flushRest(loans);
      loadPlan(planA());
      const element = fixture.nativeElement as HTMLElement;
      expect(element.querySelector('[data-sources-error]')).not.toBeNull();

      const dialog = openLink();
      expect(dialog.querySelector('[data-sources-error]')).not.toBeNull();
      // The loans loaded and can still be chosen (newest first).
      const kind = dialog.querySelector<HTMLSelectElement>('[data-entry-kind]')!;
      kind.value = 'Loan';
      kind.dispatchEvent(new Event('change'));
      fixture.detectChanges();
      expect([...dialog.querySelectorAll('[data-option]')].map((o) => o.getAttribute('data-option'))).toEqual(['l-3', 'l-2', 'l-1']);
      dialog.querySelector<HTMLElement>('[data-option="l-2"]')!.click();
      fixture.detectChanges();

      button('Повторить', dialog).click();
      fixture.detectChanges();
      take('/currencies').flush(page([{ id: 'c-usd', code: 'USD', name: 'US Dollar' }]));
      // The operation types are already loaded (the shared store) — not read again.
      take('/planned-transactions').flush(page(many(100, 'p'), 'pt-2'));
      take('/planned-transactions').flush(page(many(5, 'p', 100)));
      flushRest(loans);
      fixture.detectChanges();
      expect(element.querySelector('[data-sources-error]')).toBeNull();
      expect(dialog.querySelector('[data-option="l-2"]')?.getAttribute('aria-selected')).toBe('true');
      dialog.querySelector<HTMLButtonElement>('[data-link-submit] button')!.click();
      const write = take('/financial-plans/fp-a/template', 'PUT');
      expect(write.request.body.entries).toContainEqual({ kind: 'Loan', sourceId: 'l-2' });
      write.flush(planA({ version: 4 }));
      take('/reporting/financial-plans/fp-a/matrix').flush(matrixOf(planA()));
      // The linked kind is read again (its second line, R14).
      take('/loans').flush(page(loans));
    });

    it('a failed load of the currencies is an error too, not an amount without a code', () => {
      setUp('fp-a', {}, false);
      take('/currencies').flush({ title: 'boom' }, { status: 503, statusText: 'Unavailable' });
      take('/operation-types/tree').flush({ data: [] });
      take('/planned-transactions').flush(page([]));
      take('/loans').flush(page([]));
      take('/funds').flush(page([]));
      take('/expense-categories').flush(page([]));
      take('/wallets').flush(page([]));
      loadPlan(planA());
      expect((fixture.nativeElement as HTMLElement).querySelector('[data-sources-error]')).not.toBeNull();
    });
  });
});
