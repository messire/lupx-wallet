import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, ParamMap, Router, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { environment } from '../../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { SavedPlan, SavedPlanMatrix } from '../../../../data-access/financial-plans/financial-plans-api.models';
import { amounts, matrixFixture, matrixMonthFixture, matrixRowFixture, savedPlanFixture } from '../../saved/saved-plans.testing';
import { SavedPlanDetailPageComponent } from './saved-plan-detail-page.component';

const api = environment.apiBaseUrl;
const page = <T>(data: T[]) => ({ data, pagination: { nextCursor: null, hasMore: false } });

/** The matrix of the fixture plan with editor rows: «Еда» (everyday, template 600, January 900) and «Аренда» (planned transaction). */
function editorMatrix(overrides: Partial<SavedPlanMatrix> = {}): SavedPlanMatrix {
  const food = (planned: string, hasOverride = false) => ({
    kind: 'Everyday' as const,
    sourceId: 'e-1',
    name: 'Еда',
    direction: 'Limit' as const,
    group: 'Everyday' as const,
    amounts: amounts({ planned }),
    effectiveAssigned: planned,
    status: 'Ok' as const,
    reason: null,
    details: [],
    includedIn: null,
    hasOverride,
    excluded: false,
    closed: false,
  });
  const base = matrixFixture();
  return matrixFixture({
    months: [
      { ...base.months[0], items: [...base.months[0].items, food('600')] },
      matrixMonthFixture({ items: [...base.months[1].items, food('900', true)] }),
    ],
    rows: [
      matrixRowFixture(),
      matrixRowFixture({ kind: 'Everyday', sourceId: 'e-1', name: 'Еда', group: 'Everyday', direction: 'Limit', template: { state: 'Amount', amount: '600' }, editAction: { template: { action: 'EditEverydayAmount', reason: null }, month: { action: 'EditEverydayAmount', reason: null } } }),
    ],
    ...overrides,
  });
}

describe('SavedPlanDetailPageComponent (#116)', () => {
  let fixture: ComponentFixture<SavedPlanDetailPageComponent>;
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;
  let query: BehaviorSubject<ParamMap>;
  let params: BehaviorSubject<ParamMap>;
  let navigations: Record<string, unknown>[];

  const el = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const text = (): string => (el().textContent ?? '').replace(/\s+/g, ' ');

  function take(path: string, method = 'GET'): TestRequest {
    return httpMock.expectOne((request) => request.url === `${api}${path}` && request.method === method);
  }

  function button(label: string, root: ParentNode = el()): HTMLButtonElement {
    const found = [...root.querySelectorAll<HTMLButtonElement>('button')].find((item) => item.textContent?.trim() === label);
    expect(found, label).toBeDefined();
    return found!;
  }

  const RENT_SOURCE = { id: 'p-1', operationTypeId: 't-rent', direction: 'Expense', amount: { amount: '1500', currencyId: 'c-usd' }, description: 'Аренда', startDate: '2027-01-10', status: 'Active', hasExecutions: false, createdAt: '2026-12-01', updatedAt: '' };

  /** The list of planned transactions read again (after a create with an unknown outcome, a link, a source command). */
  function flushPlannedList(extra: object[] = []): void {
    take('/planned-transactions').flush(page([...extra, RENT_SOURCE]));
    fixture.detectChanges();
  }

  function flushPlan(plan: SavedPlan, matrix: SavedPlanMatrix = editorMatrix()): void {
    take(`/financial-plans/${plan.id}`).flush(plan);
    take(`/reporting/financial-plans/${plan.id}/matrix`).flush(matrix);
    fixture.detectChanges();
  }

  function setUp(queryParams: Record<string, string> = {}, plan: SavedPlan | null = savedPlanFixture(), matrix?: SavedPlanMatrix): void {
    query = new BehaviorSubject(convertToParamMap(queryParams));
    params = new BehaviorSubject(convertToParamMap({ id: 'fp-1' }));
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
    vi.spyOn(TestBed.inject(Router), 'navigate').mockImplementation((_commands, extras) => {
      navigations.push(extras?.queryParams ?? {});
      return Promise.resolve(true);
    });
    fixture = TestBed.createComponent(SavedPlanDetailPageComponent);
    fixture.detectChanges();
    take('/currencies').flush(page([{ id: 'c-usd', code: 'USD', name: 'US Dollar' }]));
    take('/operation-types/tree').flush({ data: [{ id: 't-food', name: 'Продукты', behaviorKind: 'Expense', isActive: true }] });
    take('/planned-transactions').flush(page([RENT_SOURCE]));
    take('/loans').flush(page([]));
    take('/funds').flush(page([]));
    take('/expense-categories').flush(page([]));
    take('/wallets').flush(page([]));
    if (plan) {
      flushPlan(plan, matrix);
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

  describe('modes and deep links', () => {
    it('a filled plan opens in «План/факт» without activation, approval or a revision choice', () => {
      setUp();
      expect(el().querySelector('[data-tab="plan-fact"]')?.getAttribute('aria-selected')).toBe('true');
      expect(el().querySelector('[data-plan-fact]')).not.toBeNull();
      expect(text()).toContain('Год');
      expect(text()).toContain('декабрь 2026 – ноябрь 2027');
      expect(text()).not.toMatch(/Активировать|Утвердить|Сравнить с/);
    });

    it('an empty plan opens in the editor; the mode stays the editor after the first entry is added', () => {
      setUp({}, savedPlanFixture({ isEmpty: true, template: [], months: [] }), editorMatrix({ isEmpty: true, rows: [] }));
      expect(el().querySelector('[data-tab="editor"]')?.getAttribute('aria-selected')).toBe('true');
      expect(el().querySelector('[data-empty-start]')).not.toBeNull();
      fixture.componentInstance.createEveryday({ name: 'Еда', amount: '400', operationTypeIds: ['t-food'], where: { scope: 'template' } });
      take('/financial-plans/fp-1/template', 'PUT').flush(savedPlanFixture({ version: 4 }));
      take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix());
      fixture.detectChanges();
      expect(el().querySelector('[data-tab="editor"]')?.getAttribute('aria-selected')).toBe('true');
    });

    it('?tab=editor opens the editor; switching keeps the month in the address', () => {
      setUp({ tab: 'editor', month: '2027-01' });
      expect(el().querySelector('[data-editor]')).not.toBeNull();
      expect(el().querySelector('[data-kpis]')?.getAttribute('data-month')).toBe('2027-01');
      el().querySelector<HTMLButtonElement>('[data-tab="plan-fact"]')!.click();
      expect(navigations.at(-1)).toEqual({ tab: 'plan-fact', entry: null });
    });

    it('KPIs of the month are the API numbers: income, payments and spending, savings, assigned, unallocated', () => {
      setUp({ month: '2027-01' });
      const kpis = el().querySelector('[data-kpis]')!;
      expect(kpis.querySelector('[data-kpi="income"]')?.textContent).toContain('6');
      expect(kpis.querySelector('[data-kpi="assigned"]')?.textContent).toContain('4');
      expect(kpis.querySelector('[data-kpi="unallocated"]')?.textContent).toContain('1');
    });

    it('«История изменений» is a secondary read-only view', () => {
      setUp({ tab: 'history' });
      expect(text()).toContain('1 · Создан');
      el().querySelector<HTMLButtonElement>('[data-history-entry="3"]')!.click();
      expect(navigations.at(-1)).toEqual({ tab: 'history', entry: 3 });
      query.next(convertToParamMap({ tab: 'history', entry: '3' }));
      take('/financial-plans/fp-1/revisions/3').flush({
        financialPlanId: 'fp-1',
        number: 3,
        kind: 'Change',
        action: 'MonthChanged',
        planVersion: 3,
        recordedAt: '2026-12-12T10:00:00Z',
        approvedAt: null,
        asOf: '2026-12-12',
        parameters: { ...savedPlanFixture(), months: [{ month: '2027-01', closed: false, hasOverride: true, entries: [{ kind: 'PlannedTransaction', sourceId: 'p-1', name: 'Аренда', amount: null, operationTypeIds: [], excluded: false, unavailableReason: 'Плановая операция завершена', direction: 'Expense' }] }] },
        changes: { month: '2027-01' },
        expansion: null,
      });
      fixture.detectChanges();
      const record = el().querySelector('[data-revision]')!;
      expect(record.textContent).toContain('3 · Месяц');
      expect(record.querySelector('[data-audit-link]')).not.toBeNull();
      // The context of the source stored with the record (#116, N3).
      expect(record.textContent).toContain('Плановая операция завершена');
      expect(record.querySelector('[data-history-direction]')?.textContent).toContain('расход');
      expect(record.querySelector('input')).toBeNull();
    });

    it('shows why the plan does not apply to the common forecast, with a link to the conflicting plan', () => {
      setUp({}, savedPlanFixture(), editorMatrix({ applicability: [{ month: '2027-01', status: 'Conflict', conflictingPlans: [{ planId: 'fp-2', name: 'Старый' }] }] }));
      const mark = el().querySelector('[data-applicability="Conflict"]')!;
      expect(mark.textContent).toContain('«Старый»');
      expect(mark.textContent).toContain('январь 2027');
    });
  });

  describe('the editor', () => {
    beforeEach(() => setUp({ tab: 'editor' }));

    function openCell(source: string, month: string | null): HTMLElement {
      const row = el().querySelector(`[data-row][data-source="${source}"]`)!;
      const target = month ? row.querySelector<HTMLElement>(`[data-cell="${month}"] button`)! : row.querySelector<HTMLElement>('[data-template-cell]')!;
      target.click();
      fixture.detectChanges();
      return el().querySelector<HTMLElement>('[data-item-dialog]')!;
    }

    function typeAmount(dialog: HTMLElement, value: string): void {
      const input = dialog.querySelector<HTMLInputElement>('[data-amount-input]')!;
      input.value = value;
      input.dispatchEvent(new Event('input'));
      dialog.querySelector<HTMLFormElement>('[data-amount-form]')!.dispatchEvent(new Event('submit'));
      fixture.detectChanges();
    }

    it('an everyday amount of one month is a month override; the dialog closes only after the server confirmed', () => {
      const dialog = openCell('e-1', '2026-12');
      typeAmount(dialog, '500');
      const write = take('/financial-plans/fp-1/months/2026-12', 'PUT');
      expect(write.request.body).toEqual({ version: 3, entries: [{ kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '500', operationTypeIds: ['t-food'] }] });
      expect(el().querySelector('[data-item-dialog]')).not.toBeNull();
      expect(el().querySelector('[data-save-state]')?.textContent).toContain('Сохранение');
      write.flush(savedPlanFixture({ version: 4 }));
      take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix());
      fixture.detectChanges();
      expect(el().querySelector('[data-item-dialog]')).toBeNull();
      expect(el().querySelector('[data-save-state]')?.textContent).toContain('Сохранено');
    });

    it('an error keeps the dialog open with the input; a version conflict rereads the plan', () => {
      const dialog = openCell('e-1', null);
      typeAmount(dialog, '650');
      const write = take('/financial-plans/fp-1/template', 'PUT');
      expect(write.request.body.entries[0]).toMatchObject({ kind: 'Everyday', sourceId: 'e-1', amount: '650' });
      write.flush({ type: 'https://lupexwallet/errors/concurrency', detail: 'Версия устарела' }, { status: 409, statusText: 'Conflict' });
      fixture.detectChanges();
      const still = el().querySelector('[data-item-dialog]')!;
      expect(still.textContent).toContain('План изменился');
      expect(still.querySelector<HTMLInputElement>('[data-amount-input]')!.value).toBe('650');
      flushPlan(savedPlanFixture({ version: 5 }));
      expect(el().querySelector('[data-item-dialog]')).not.toBeNull();
    });

    it('back to the template and exclude in the month rewrite only that month', () => {
      let dialog = openCell('e-1', '2027-01');
      dialog.querySelector<HTMLElement>('[data-item-reset] button')!.click();
      const reset = take('/financial-plans/fp-1/months/2027-01', 'PUT');
      expect(reset.request.body).toEqual({ version: 3, entries: [] });
      reset.flush(savedPlanFixture({ version: 4 }));
      take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix());
      fixture.detectChanges();

      dialog = openCell('p-1', '2026-12');
      dialog.querySelector<HTMLElement>('[data-item-exclude] button')!.click();
      const exclude = take('/financial-plans/fp-1/months/2026-12', 'PUT');
      expect(exclude.request.body).toEqual({ version: 4, entries: [{ kind: 'PlannedTransaction', sourceId: 'p-1', excluded: true }] });
      exclude.flush(savedPlanFixture({ version: 5 }));
      take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix());
    });

    it('a linked planned transaction: the amount of its occurrence in the month goes through the planning command', () => {
      const dialog = openCell('p-1', '2026-12');
      expect(dialog.querySelector('[data-action-note]')?.textContent).toContain('наступление');
      typeAmount(dialog, '1600');
      const list = take('/planned-occurrences');
      expect(list.request.params.get('plannedTransactionId')).toBe('p-1');
      expect(list.request.params.get('from')).toBe('2026-12-01');
      expect(list.request.params.get('to')).toBe('2026-12-31');
      list.flush({ from: '2026-12-01', to: '2026-12-31', data: [{ plannedTransactionId: 'p-1', occurrenceDate: '2026-12-10', status: 'Expected' }] });
      const change = take('/planned-transactions/p-1/occurrences/2026-12-10/amount', 'PUT');
      expect(change.request.body).toEqual({ amount: '1600' });
      change.flush({});
      take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix());
      // The second line of the row (the amount of the source) is read again (R14).
      flushPlannedList();
      fixture.detectChanges();
      expect(el().querySelector('[data-item-dialog]')).toBeNull();
    });

    it('«Убрать из плана» removes the link, the source stays', () => {
      el().querySelector<HTMLButtonElement>('[data-row][data-source="p-1"] .row-name')!.click();
      fixture.detectChanges();
      const dialog = el().querySelector('[data-item-dialog]')!;
      expect(dialog.querySelector('[data-source-link]')).not.toBeNull();
      expect(dialog.querySelector('[data-audit-link]')?.getAttribute('href')).toContain('entityType=PlannedTransaction');
      dialog.querySelector<HTMLElement>('[data-item-remove] button')!.click();
      const write = take('/financial-plans/fp-1/template', 'PUT');
      expect(write.request.body.entries).toEqual([{ kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '600', operationTypeIds: ['t-food'] }]);
      write.flush(savedPlanFixture({ version: 4 }));
      take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix());
    });
  });

  describe('create + attach (ADR-0025 §4)', () => {
    beforeEach(() => setUp({ tab: 'editor' }));

    const request = { operationTypeId: 't-salary', amount: '5000', currencyId: 'c-usd', startDate: '2027-01-05', recurrence: null };

    it('the link fails: «Запись создана, не добавлена в план», a retry links only the created record', () => {
      fixture.componentInstance.openEntry('Income');
      fixture.componentInstance.createPlanned({ request, where: { scope: 'template' } });
      const create = take('/planned-transactions', 'POST');
      create.flush({ id: 'p-new', description: 'Зарплата' });
      const attach = take('/financial-plans/fp-1/template', 'PUT');
      expect(attach.request.body.entries).toContainEqual({ kind: 'PlannedTransaction', sourceId: 'p-new' });
      attach.flush({ detail: 'Версия плана устарела' }, { status: 409, statusText: 'Conflict' });
      fixture.detectChanges();
      const dialog = el().querySelector('[data-entry-dialog]')!;
      expect(dialog.querySelector('[data-attach-failed]')?.textContent).toContain('Запись создана, не добавлена в план');

      dialog.querySelector<HTMLElement>('[data-retry-attach] button')!.click();
      take('/financial-plans/fp-1').flush(savedPlanFixture({ version: 6 }));
      const retry = take('/financial-plans/fp-1/template', 'PUT');
      expect(retry.request.body.version).toBe(6);
      expect(retry.request.body.entries).toContainEqual({ kind: 'PlannedTransaction', sourceId: 'p-new' });
      retry.flush(savedPlanFixture({ version: 7 }));
      take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix());
      flushPlannedList([{ ...RENT_SOURCE, id: 'p-new', description: 'Зарплата' }]);
      fixture.detectChanges();
      expect(el().querySelector('[data-entry-dialog]')).toBeNull();
      httpMock.expectNone((r) => r.url === `${api}/planned-transactions` && r.method === 'POST');
    });

    it('a switch to another plan while creating: the created record is not linked to that plan', () => {
      fixture.componentInstance.openEntry('Income');
      fixture.componentInstance.createPlanned({ request, where: { scope: 'template' } });
      const create = take('/planned-transactions', 'POST');
      params.next(convertToParamMap({ id: 'fp-2' }));
      fixture.detectChanges();
      if (!create.cancelled) {
        create.flush({ id: 'p-new' });
      }
      take('/financial-plans/fp-2').flush(savedPlanFixture({ id: 'fp-2', name: 'Другой' }));
      take('/reporting/financial-plans/fp-2/matrix').flush(editorMatrix({ planId: 'fp-2' }));
      fixture.detectChanges();
      httpMock.expectNone((r) => r.url.endsWith('/template') && r.method === 'PUT');
      expect(el().querySelector('[data-entry-dialog]')).toBeNull();
    });

    it('the answer of the create was lost: nothing is created again, the existing records are offered', () => {
      fixture.componentInstance.openEntry('Income');
      fixture.detectChanges();
      fixture.componentInstance.createPlanned({ request, where: { scope: 'template' } });
      take('/planned-transactions', 'POST').flush(null, { status: 504, statusText: 'Gateway Timeout' });
      fixture.detectChanges();
      const dialog = el().querySelector('[data-entry-dialog]')!;
      expect(dialog.querySelector('[data-create-unknown]')).not.toBeNull();
      expect(dialog.querySelector('[data-entry-link]')).not.toBeNull();
      expect(el().querySelector('[data-save-state]')?.textContent).not.toContain('Сохранение');
      // Review S5 C2: the list is read again — the record created on the server is found and linked without a second create.
      flushPlannedList([{ ...RENT_SOURCE, id: 'p-new', direction: 'Income', description: 'Зарплата', createdAt: '2026-12-16' }]);
      const option = dialog.querySelector<HTMLElement>('[data-option="p-new"]')!;
      expect(option.textContent).toContain('Зарплата');
      option.click();
      fixture.detectChanges();
      dialog.querySelector<HTMLElement>('[data-link-submit] button')!.click();
      const attach = take('/financial-plans/fp-1/template', 'PUT');
      expect(attach.request.body.entries).toContainEqual({ kind: 'PlannedTransaction', sourceId: 'p-new' });
      attach.flush(savedPlanFixture({ version: 4 }));
      take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix());
      flushPlannedList([{ ...RENT_SOURCE, id: 'p-new', direction: 'Income', description: 'Зарплата' }]);
      httpMock.expectNone((r) => r.url === `${api}/planned-transactions` && r.method === 'POST');
    });
  });

  describe('parameters', () => {
    it('a 409 overlap names the conflicting plan and its months, with a link to it; nothing is archived', () => {
      setUp({}, savedPlanFixture({ parametersEditable: true, isEmpty: true }), editorMatrix({ isEmpty: true }));
      el().querySelector<HTMLElement>('[data-open-params] button')!.click();
      fixture.detectChanges();
      el().querySelector<HTMLFormElement>('[data-params-form]')!.dispatchEvent(new Event('submit'));
      const update = take('/financial-plans/fp-1', 'PATCH');
      update.flush(
        {
          type: 'https://lupexwallet/errors/financial-plan-period-overlap',
          detail: 'Период пересекается',
          conflicts: [{ planId: 'fp-2', name: 'Год 2027', from: '2027-01-01', to: '2027-12-31', months: ['2027-01', '2027-02'] }],
        },
        { status: 409, statusText: 'Conflict' },
      );
      fixture.detectChanges();
      const overlap = el().querySelector('[data-overlap]')!;
      expect(overlap.textContent).toContain('«Год 2027»');
      expect(overlap.textContent).toContain('январь 2027 – февраль 2027');
      expect(overlap.querySelector('[data-overlap-open]')?.getAttribute('href')).toContain('/planning/saved/fp-2');
      httpMock.expectNone((r) => r.url.endsWith('/archive'));
    });
  });

  it('archives an open plan after the confirmation; only an archived plan offers deletion', () => {
    setUp();
    button('В архив').click();
    fixture.detectChanges();
    const dialog = [...el().querySelectorAll('app-dialog')].at(-1)!;
    button('В архив', dialog).click();
    const archive = take('/financial-plans/fp-1/archive', 'POST');
    expect(archive.request.body).toEqual({ version: 3 });
    archive.flush(savedPlanFixture({ status: 'Archived', version: 4 }));
    take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix({ status: 'Archived' }));
    fixture.detectChanges();
    expect(text()).toContain('В архиве');
    expect(button('Удалить')).toBeTruthy();
  });

  describe('review S5', () => {
    const request = { operationTypeId: 't-salary', amount: '5000', currencyId: 'c-usd', startDate: '2027-01-05', recurrence: null };
    const saveState = (): string | null | undefined => el().querySelector('[data-save-state]')?.getAttribute('data-save-state');

    it('№14: the default mode of a plan opened without ?tab goes to the address (a reload after an edit keeps it)', () => {
      setUp({}, savedPlanFixture({ isEmpty: true, template: [], months: [] }), editorMatrix({ isEmpty: true, rows: [] }));
      expect(navigations).toContainEqual({ tab: 'editor' });
    });

    it('№14: an explicit ?tab is not rewritten', () => {
      setUp({ tab: 'plan-fact' });
      expect(navigations.filter((n) => 'tab' in n)).toEqual([]);
    });

    describe('№7: the saving state follows create + attach', () => {
      beforeEach(() => setUp({ tab: 'editor' }));

      it('createFailed — error with the text; closing — idle', () => {
        fixture.componentInstance.openEntry('Income');
        fixture.componentInstance.createPlanned({ request, where: { scope: 'template' } });
        fixture.detectChanges();
        expect(saveState()).toBe('saving');
        take('/planned-transactions', 'POST').flush({ detail: 'Неверная сумма' }, { status: 400, statusText: 'Bad Request' });
        fixture.detectChanges();
        expect(saveState()).toBe('error');
        expect(el().querySelector('[data-save-error]')?.getAttribute('title')).toContain('Неверная сумма');
        fixture.componentInstance.closeEntry();
        fixture.detectChanges();
        expect(saveState()).not.toBe('saving');
      });

      it('attachFailed — error; createUnknown — error; a cancelled link — idle, not «Сохранение…»', () => {
        fixture.componentInstance.openEntry('Income');
        fixture.componentInstance.createPlanned({ request, where: { scope: 'template' } });
        take('/planned-transactions', 'POST').flush({ id: 'p-new', description: 'Зарплата' });
        take('/financial-plans/fp-1/template', 'PUT').flush({ detail: 'Версия устарела' }, { status: 409, statusText: 'Conflict' });
        fixture.detectChanges();
        expect(saveState()).toBe('error');
        // Closing «created, not added» rereads the list: the record is found by «Связать» later.
        fixture.componentInstance.closeEntry();
        flushPlannedList([{ ...RENT_SOURCE, id: 'p-new' }]);
        expect(saveState()).toBe('error');

        fixture.componentInstance.openEntry('Income');
        fixture.componentInstance.createPlanned({ request, where: { scope: 'template' } });
        take('/planned-transactions', 'POST').flush(null, { status: 0, statusText: 'Unknown Error' });
        fixture.detectChanges();
        expect(saveState()).toBe('error');
        flushPlannedList();

        fixture.componentInstance.linkSource({ source: { kind: 'PlannedTransaction', id: 'p-1', name: 'Аренда' }, where: { scope: 'month', month: '2027-01' } });
        fixture.detectChanges();
        expect(saveState()).toBe('saving');
        fixture.componentInstance.closeEntry();
        fixture.detectChanges();
        expect(saveState()).toBe('idle');
        httpMock.match(() => true).filter((r) => !r.cancelled).forEach((r) => r.flush(savedPlanFixture({ version: 9 })));
      });

      it('a retry with nothing to retry sends no command and leaves the state as it is', () => {
        fixture.componentInstance.retryAttach();
        fixture.detectChanges();
        expect(saveState()).not.toBe('saving');
        httpMock.expectNone(() => true);
      });
    });

    it('№8: «Убрать из плана» failing in the middle of the chain rereads the plan and says «Удалено частично», the dialog stays', () => {
      const plan = savedPlanFixture({
        overrides: [{ month: '2027-01', closed: false, hasOverride: true, entries: [{ kind: 'PlannedTransaction', sourceId: 'p-1', name: null, amount: null, operationTypeIds: [], excluded: false }] }],
      });
      setUp({ tab: 'editor' }, plan);
      el().querySelector<HTMLButtonElement>('[data-row][data-source="p-1"] .row-name')!.click();
      fixture.detectChanges();
      el().querySelector<HTMLElement>('[data-item-dialog] [data-item-remove] button')!.click();
      take('/financial-plans/fp-1/template', 'PUT').flush(savedPlanFixture({ ...plan, version: 4 }));
      take('/financial-plans/fp-1/months/2027-01', 'PUT').flush({ detail: 'boom' }, { status: 500, statusText: 'Server Error' });
      fixture.detectChanges();
      expect(el().querySelector('[data-item-dialog]')?.textContent).toContain('Удалено частично — данные обновлены');
      flushPlan(savedPlanFixture({ version: 4 }));
      expect(el().querySelector('[data-item-dialog]')).not.toBeNull();
    });

    describe('#143: a category limit is the plan\'s own amount', () => {
      const categoryEntry = (amount: string | null) => ({ kind: 'BudgetCategory' as const, sourceId: 'cat-1', name: null, amount, operationTypeIds: [], excluded: false });
      const categoryRow = (state: 'Amount' | 'NoAmount', amount: string | null) =>
        matrixRowFixture({
          kind: 'BudgetCategory',
          sourceId: 'cat-1',
          name: 'Продукты',
          group: 'Everyday',
          direction: 'Limit',
          template: { state, amount },
          editAction: {
            template: { action: 'EditLimitAmount', reason: null, sourceCurrencyId: 'c-usd' },
            month: { action: 'EditLimitAmount', reason: null, sourceCurrencyId: 'c-usd' },
          },
        });
      function open(templateAmount: string | null, planned: string | null, hasOverride = false, overrides: SavedPlan['overrides'] = []): void {
        const base = editorMatrix();
        const item = {
          ...base.months[1].items[0],
          kind: 'BudgetCategory' as const,
          sourceId: 'cat-1',
          name: 'Продукты',
          group: 'Everyday' as const,
          status: 'Ok' as const,
          hasOverride,
          amounts: amounts({ planned, unavailable: { ...amounts().unavailable, planned: planned === null ? 'NoPlannedAmount' : null } }),
        };
        const plan = savedPlanFixture();
        setUp(
          { tab: 'editor' },
          savedPlanFixture({ template: [...plan.template, categoryEntry(templateAmount)], overrides }),
          editorMatrix({
            rows: [...base.rows, categoryRow(templateAmount === null ? 'NoAmount' : 'Amount', templateAmount)],
            months: [base.months[0], { ...base.months[1], items: [...base.months[1].items, item] }],
          }),
        );
      }
      function type(amount: string): void {
        const dialog = el().querySelector<HTMLElement>('[data-item-dialog]')!;
        const input = dialog.querySelector<HTMLInputElement>('[data-amount-input]')!;
        input.value = amount;
        input.dispatchEvent(new Event('input'));
        dialog.querySelector<HTMLFormElement>('[data-amount-form]')!.dispatchEvent(new Event('submit'));
      }

      it('a plan made before #143 has no template amount: «Шаблон» offers to set it once and writes the template, no budget is touched', () => {
        open(null, null);
        const cell = el().querySelector<HTMLElement>('[data-row][data-source="cat-1"] [data-template-cell]')!;
        expect(cell.textContent).toContain('Задать лимит');
        expect(el().textContent).not.toContain('В бюджетах месяца нет лимита этой категории');
        cell.click();
        fixture.detectChanges();
        type('100');
        const put = take('/financial-plans/fp-1/template', 'PUT');
        expect(put.request.body.entries).toContainEqual({ kind: 'BudgetCategory', sourceId: 'cat-1', amount: '100' });
        expect(put.request.body.entries).toHaveLength(3);
        put.flush(savedPlanFixture({ version: 4 }));
        take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix());
        httpMock.expectNone((request) => request.url.includes('/budget'));
      });

      it('a month takes its own amount; the template and its other entries are sent back unchanged', () => {
        open('100', '100');
        el().querySelector<HTMLElement>('[data-row][data-source="cat-1"] [data-cell="2027-01"] button')!.click();
        fixture.detectChanges();
        type('150');
        const put = take('/financial-plans/fp-1/months/2027-01', 'PUT');
        expect(put.request.body.entries).toEqual([{ kind: 'BudgetCategory', sourceId: 'cat-1', amount: '150' }]);
        put.flush(savedPlanFixture({ version: 4 }));
        take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix());
        httpMock.expectNone((request) => request.url.includes('/budget'));
      });

      it('«Вернуть к шаблону» removes only the month amount of the category; a template change keeps the month amounts of the other entries', () => {
        const monthOverride = [{ month: '2027-01', closed: false, hasOverride: true, entries: [categoryEntry('150'), { kind: 'Everyday' as const, sourceId: 'e-1', name: 'Еда', amount: '900', operationTypeIds: ['t-food'], excluded: false }] }];
        open('100', '150', true, monthOverride);
        el().querySelector<HTMLElement>('[data-row][data-source="cat-1"] [data-cell="2027-01"] button')!.click();
        fixture.detectChanges();
        el().querySelector<HTMLElement>('[data-item-dialog] [data-item-reset] button')!.click();
        const put = take('/financial-plans/fp-1/months/2027-01', 'PUT');
        expect(put.request.body.entries).toEqual([{ kind: 'Everyday', sourceId: 'e-1', name: 'Еда', amount: '900', operationTypeIds: ['t-food'] }]);
        put.flush(savedPlanFixture({ version: 4 }));
        take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix());
      });
    });
  });

  describe('Codex review of PR #119', () => {
    it('«Вернуть в месяц» of a source linked only through month overrides writes its link back, not only removes the exclusion', () => {
      const fundEntry = { kind: 'Fund' as const, sourceId: 'f-1', name: null, amount: null, operationTypeIds: [], excluded: false };
      setUp(
        { tab: 'editor' },
        savedPlanFixture({
          overrides: [
            { month: '2026-12', closed: false, hasOverride: true, entries: [{ ...fundEntry, excluded: true }] },
            { month: '2027-01', closed: false, hasOverride: true, entries: [fundEntry] },
          ],
        }),
      );
      const component = fixture.componentInstance;
      component.itemContext.set({
        mode: 'cell',
        row: matrixRowFixture({ kind: 'Fund', sourceId: 'f-1', name: 'Отпуск', group: 'Goals' }),
        month: '2026-12',
        item: { excluded: true },
        closed: false,
        inTemplate: false,
        entry: null,
      } as never);
      component.runItem({ type: 'include' });
      const write = take('/financial-plans/fp-1/months/2026-12', 'PUT');
      expect(write.request.body).toEqual({ version: 3, entries: [{ kind: 'Fund', sourceId: 'f-1' }] });
      write.flush(savedPlanFixture({ version: 4 }));
      take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix());
    });

    it('a module panel whose create got no answer: the dialog warns and offers the existing records, though the flow was idle', () => {
      setUp({ tab: 'editor' });
      const component = fixture.componentInstance;
      component.openEntry('Payments');
      fixture.detectChanges();
      expect(component.flow.state().phase).toBe('idle');
      component.panelUnknown({ kind: 'Loan', where: { scope: 'template' } });
      fixture.detectChanges();
      expect(component.flow.state()).toMatchObject({ planId: 'fp-1', phase: 'createUnknown', kind: 'Loan' });
      const dialog = el().querySelector('[data-entry-dialog]')!;
      expect(dialog.querySelector('[data-create-unknown]')).not.toBeNull();
      expect(dialog.querySelector('[data-entry-link]')).not.toBeNull();
      expect(el().querySelector('[data-save-state]')?.getAttribute('data-save-state')).toBe('error');
      for (const request of httpMock.match((r) => r.method === 'GET')) {
        request.flush(request.request.url.endsWith('/operation-types/tree') ? { data: [] } : page([]));
      }
    });
  });

  describe('#126/#127: goal saving and debt repayment items', () => {
    const debtEntry = { kind: 'DebtRepayment' as const, sourceId: 'd-key', name: null, amount: '100', operationTypeIds: [], excluded: false, currencyId: 'c-usd' };

    it('a new debt budget goes into the template without a key; the existing one keeps its key and gets the new amount', () => {
      setUp({ tab: 'editor' });
      fixture.componentInstance.addFundBudget({ kind: 'DebtRepayment', sourceId: null, amount: '100', currencyId: 'c-usd', where: { scope: 'template' } });
      let write = take('/financial-plans/fp-1/template', 'PUT');
      expect(write.request.body.entries.at(-1)).toEqual({ kind: 'DebtRepayment', amount: '100', currencyId: 'c-usd' });
      write.flush(savedPlanFixture({ version: 4, template: [debtEntry] }));
      take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix());

      fixture.componentInstance.addFundBudget({ kind: 'DebtRepayment', sourceId: null, amount: '50', currencyId: 'c-usd', where: { scope: 'month', month: '2027-01' } });
      write = take('/financial-plans/fp-1/months/2027-01', 'PUT');
      expect(write.request.body.entries).toEqual([{ kind: 'DebtRepayment', sourceId: 'd-key', amount: '50', currencyId: 'c-usd' }]);
      write.flush(savedPlanFixture({ version: 5 }));
      take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix());
    });

    it('a month cell of a budget item in another currency opens with the item amount, not the converted planned (Codex P1)', () => {
      const eurEntry = { ...debtEntry, currencyId: 'c-eur' };
      const base = matrixFixture();
      const row = matrixRowFixture({
        kind: 'DebtRepayment',
        sourceId: 'd-key',
        name: 'Погашение долгов',
        group: 'Goals',
        template: { state: 'Amount', amount: '100' },
        editAction: { template: { action: 'EditItemAmount', reason: null, sourceCurrencyId: 'c-eur' }, month: { action: 'EditItemAmount', reason: null, sourceCurrencyId: 'c-eur' } },
      });
      const month = base.months[0];
      const item = { ...base.months[0].items[0], kind: 'DebtRepayment' as const, sourceId: 'd-key', name: 'Погашение долгов', group: 'Goals' as const, amounts: amounts({ planned: '110' }) };
      setUp({ tab: 'editor' }, savedPlanFixture({ template: [eurEntry] }), matrixFixture({ months: [{ ...month, items: [...month.items, item] }, ...base.months.slice(1)], rows: [...base.rows, row] }));
      const component = fixture.componentInstance;
      component.editCell({ row, month: month.month });
      expect(component.itemContext()?.amount).toBe('100');
      component.runItem({ type: 'amount', amount: component.itemContext()!.amount! });
      const write = take(`/financial-plans/fp-1/months/${month.month}`, 'PUT');
      expect(write.request.body.entries).toEqual([{ kind: 'DebtRepayment', sourceId: 'd-key', amount: '100', currencyId: 'c-eur' }]);
      write.flush(savedPlanFixture({ version: 4 }));
      take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix());
    });

    it('EditItemAmount of a month: only that month, 0 skips it; the template keeps its amount', () => {
      setUp({ tab: 'editor' }, savedPlanFixture({ template: [debtEntry] }));
      const component = fixture.componentInstance;
      component.itemContext.set({
        mode: 'cell',
        row: matrixRowFixture({ kind: 'DebtRepayment', sourceId: 'd-key', name: 'Погашение долгов', group: 'Goals' }),
        month: '2027-01',
        item: null,
        closed: false,
        action: { action: 'EditItemAmount', reason: null, sourceCurrencyId: 'c-usd' },
        inTemplate: true,
        entry: debtEntry,
        amount: '100',
      });
      component.runItem({ type: 'amount', amount: '0' });
      const write = take('/financial-plans/fp-1/months/2027-01', 'PUT');
      expect(write.request.body).toEqual({ version: 3, entries: [{ kind: 'DebtRepayment', sourceId: 'd-key', amount: '0', currencyId: 'c-usd' }] });
      write.flush(savedPlanFixture({ version: 4 }));
      take('/reporting/financial-plans/fp-1/matrix').flush(editorMatrix());
    });
  });

  describe('#142: rate commands of the plan issues', () => {
    const KEY = 'rate:c-eur:c-usd:latest';
    const detail = { code: 'RateMissing', kind: 'RateMissing' as const, scope: 'Metric' as const, text: 'Счета без курса не учтены', exclusionIds: [1], rateCurrencyId: null, planId: null, entryId: null };
    const partial = { status: 'Partial' as const, reasons: [detail.text], details: [detail] };
    const complete = { status: 'Complete' as const, reasons: [], details: [] };
    const withGap = (): SavedPlanMatrix =>
      editorMatrix({
        exclusions: [
          {
            id: 1,
            reasonCode: 'RateMissing',
            rate: { fromCurrencyId: 'c-eur', toCurrencyId: 'c-usd', basis: 'Latest', date: null },
            sourceType: 'Account',
            walletId: 'w-1',
            accountId: 'a-1',
            amount: { amount: '350', currencyId: 'c-eur' },
            valuationDate: null,
            reason: 'Курс валюты EUR недоступен.',
            metrics: ['CashBalance', 'FreeBalance'],
          },
        ],
        months: [matrixMonthFixture({ month: '2027-01', coverage: partial, closingFreeCoverage: partial })],
      });
    const fixed = (): SavedPlanMatrix => editorMatrix({ exclusions: [], months: [matrixMonthFixture({ month: '2027-01', coverage: complete, closingFreeCoverage: complete })] });
    const issue = (): HTMLElement | null => el().querySelector<HTMLElement>(`[data-issue="${KEY}"]`);
    const action = (id: string): HTMLButtonElement => issue()!.querySelector<HTMLButtonElement>(`[data-issue-action="${id}"]`)!;
    const matrixPath = '/reporting/financial-plans/fp-1/matrix';

    it('«Обновить курсы» refreshes and rereads the matrix of the same plan; a reason that stayed keeps its actions and says so', () => {
      setUp({ tab: 'editor' }, savedPlanFixture(), withGap());
      expect(issue(), 'the issue is shown in the editor').not.toBeNull();
      expect(el().querySelector('[data-free-note]')?.textContent).toContain('не учтено');

      action('refresh-rates').click();
      fixture.detectChanges();
      expect(action('refresh-rates').disabled).toBe(true);
      take('/exchange-rates/refresh', 'POST').flush({ lastSuccessfulUpdate: null, rates: [] });
      fixture.detectChanges();
      // Only the matrix is recalculated: the plan (its period, currency and wallets) is not reread or changed.
      httpMock.expectNone(`${api}/financial-plans/fp-1`);
      expect(issue()!.querySelector('[data-issue-status]'), 'no outcome before the new answer').toBeNull();
      take(matrixPath).flush(withGap());
      fixture.detectChanges();

      expect(issue()!.querySelector('[data-issue-status]')?.textContent).toContain('Курсы обновлены');
      expect(action('refresh-rates').disabled).toBe(false);
      expect(action('enter-rate').disabled).toBe(false);
    });

    it('a failed refresh keeps the issue with the error text and asks for no recalculation', () => {
      setUp({ tab: 'editor' }, savedPlanFixture(), withGap());
      action('refresh-rates').click();
      take('/exchange-rates/refresh', 'POST').flush({ detail: 'Источник курсов недоступен.' }, { status: 502, statusText: 'Bad Gateway' });
      fixture.detectChanges();

      httpMock.expectNone(`${api}${matrixPath}`);
      expect(issue()!.querySelector('[data-issue-status]')?.textContent).toContain('Источник курсов недоступен.');
      expect(action('refresh-rates').disabled).toBe(false);
    });

    it('«Указать вручную» saves the rate of exactly the pair of the issue, rereads the matrix and the fixed reason disappears', () => {
      setUp({ tab: 'plan-fact' }, savedPlanFixture(), withGap());
      action('enter-rate').click();
      fixture.detectChanges();
      const input = el().querySelector<HTMLInputElement>('[data-manual-rate-input]')!;
      input.value = '1,1';
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      el().querySelector<HTMLFormElement>('[data-manual-rate]')!.dispatchEvent(new Event('submit'));

      const write = take('/exchange-rates/manual', 'PUT');
      expect(write.request.body).toEqual({ fromCurrencyId: 'c-eur', toCurrencyId: 'c-usd', rate: '1.1', date: null });
      write.flush({ fromCurrencyId: 'c-eur', toCurrencyId: 'c-usd', rate: '1.1', date: null, stored: { fromCurrencyId: 'c-eur', toCurrencyId: 'c-usd', rate: '1.1', isManual: true } });
      take(matrixPath).flush(fixed());
      fixture.detectChanges();

      expect(issue()).toBeNull();
      expect(el().querySelector('[data-manual-rate]')).toBeNull();
      expect(el().querySelector('[data-free-note]')).toBeNull();
    });

    it('a refused manual rate stays in the dialog with the server text; nothing is recalculated', () => {
      setUp({ tab: 'editor' }, savedPlanFixture(), withGap());
      action('enter-rate').click();
      fixture.detectChanges();
      fixture.componentInstance.rateActions.save('0.9', fixture.componentInstance.recalculateIssues);
      take('/exchange-rates/manual', 'PUT').flush({ detail: 'Курсы хранятся к основной валюте RSD.' }, { status: 409, statusText: 'Conflict' });
      fixture.detectChanges();

      httpMock.expectNone(`${api}${matrixPath}`);
      expect(el().querySelector('[data-manual-rate-error]')?.textContent).toContain('Курсы хранятся к основной валюте RSD.');
      expect(issue()).not.toBeNull();
    });

    it('a recalculation that never gets its matrix (the plan cannot be reread) does not leave the issues busy', () => {
      setUp({ tab: 'editor' }, savedPlanFixture(), withGap());
      const recalculating = (): boolean => (fixture.componentInstance as unknown as { issueRecalculating: () => boolean }).issueRecalculating();
      action('refresh-rates').click();
      take('/exchange-rates/refresh', 'POST').flush({ lastSuccessfulUpdate: null, rates: [] });
      // The matrix answers for another period: the plan is reread before the next matrix request…
      take(matrixPath).flush({ ...withGap(), from: '2030-01-01', to: '2030-12-31' });
      fixture.detectChanges();
      fixture.componentInstance.recalculateIssues();
      expect(recalculating()).toBe(true);
      // …and that reread fails: no matrix request follows.
      take('/financial-plans/fp-1').flush({ detail: 'Сервис недоступен.' }, { status: 503, statusText: 'Service Unavailable' });
      fixture.detectChanges();

      httpMock.expectNone(`${api}${matrixPath}`);
      expect(recalculating()).toBe(false);
    });
  });
});
