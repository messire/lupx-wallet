import { Fund } from '../../../../data-access/funds/funds-api.models';
import { PlannedOccurrence } from '../../../../data-access/planning/planning-api.models';
import { HttpClientTestingModule, HttpTestingController, TestRequest } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { dataMutationsInterceptor } from '../../../../core/http/data-mutations';
import { FIXTURE_PLAN_RENT_EUR, FIXTURE_USD, decemberFinancialPlan } from '../../../../data-access/reporting/financial-plan.testing';
import { Router, provideRouter } from '@angular/router';
import { environment } from '../../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { PlanningComponent } from './planning-page.component';
import { vi } from 'vitest';

const api = environment.apiBaseUrl;
const page = (data: unknown[], nextCursor: string | null = null) => ({ data, pagination: { nextCursor, hasMore: nextCursor !== null } });
const money = (amount: string) => ({ amount, currencyId: 'c-rub' });
const month = todayIsoDate().slice(0, 7);
const day = (d: string) => `${month}-${d}`;

const occurrence = {
  plannedTransactionId: 'p-1',
  occurrenceDate: day('05'),
  effectiveDate: day('05'),
  operationTypeId: 't-rent',
  direction: 'Expense',
  plannedAmount: money('1000'),
  executedAmount: money('0'),
  expectedAmount: money('1000'),
  status: 'Expected',
  isOverdue: false,
  isMoved: false,
  isAmountChanged: false,
  executions: [],
};

const loan = (id: string, status = 'Active') => ({
  id,
  creditorName: 'Банк',
  name: `Кредит ${id}`,
  currencyId: 'c-rub',
  amountToRepay: money('3000'),
  paidAmount: money('0'),
  remainingAmount: money('3000'),
  scheduledAmount: money('3000'),
  startDate: '2026-01-01',
  status,
  nextPayment: null,
  schedule: [
    { position: 3, dueDate: day('10'), amount: money('500'), paidAmount: money('0'), outstandingAmount: money('500'), status: 'Expected', canChangeAmount: true, changeAmountUnavailableReason: null },
  ],
  payments: [],
  cancelledAt: null,
  createdAt: '2026-01-01T00:00:00Z',
  updatedAt: '2026-01-01T00:00:00Z',
  scheduleRevision: 'rev-1',
  isLegacy: false,
  legacyKind: null,
});

describe('PlanningComponent calendar', () => {
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;

  beforeEach(async () => {
    restoreDialog = stubNativeDialog();
    await TestBed.configureTestingModule({
      imports: [PlanningComponent, HttpClientTestingModule],
      providers: [provideRouter([])],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    // Destroy open dialogs while the native dialog stub is still in place.
    TestBed.resetTestingModule();
    restoreDialog();
    vi.useRealTimers();
  });

  function flushLookups(): void {
    httpMock
      .match((req) => /\/(currencies|wallets|operation-types|operation-types\/tree|operation-behavior-kinds)$/.test(req.url))
      .forEach((req) => req.flush(req.request.url.endsWith('/operation-behavior-kinds') ? [] : page([])));
    httpMock.match((req) => req.url === `${api}/planned-transactions`).forEach((req) => req.flush(page([])));
    httpMock.match((req) => req.url === `${api}/reporting/upcoming-payments`).forEach((req) => req.flush({ items: [] }));
  }

  function occurrencesRequest(): TestRequest {
    return httpMock.expectOne((req) => req.url === `${api}/planned-occurrences`);
  }

  it('shows loan schedule items from every loan page next to plan occurrences as links to the loan', () => {
    const fixture = TestBed.createComponent(PlanningComponent);
    fixture.detectChanges();
    flushLookups();
    occurrencesRequest().flush({ from: day('01'), to: day('28'), data: [occurrence] });
    httpMock.expectOne((req) => req.url === `${api}/loans` && !req.params.has('cursor')).flush(page([loan('l-1')], 'next'));
    httpMock.expectOne((req) => req.url === `${api}/loans` && req.params.get('cursor') === 'next').flush(page([loan('l-2', 'Cancelled')]));
    fixture.detectChanges();

    const component = fixture.componentInstance;
    expect(component.events().map((event) => event.kind)).toEqual(['plan', 'loan']);
    expect(component.loanEventCount()).toBe(1);
    // The month totals come only from the financial plan read model — nothing is added up from the occurrences.
    expect(component.periodTotals()).toBeNull();

    const loanEvent = component.events()[1];
    expect(component.loanEventQuery(loanEvent)).toEqual({ loanId: 'l-1', action: 'pay' });
    // #121: «Изменить сумму платежа» of this exact item — by its position, separate from «Внести платёж».
    expect(loanEvent.key).toBe('loan:l-1:3');
    expect(component.loanAmountLink(loanEvent)).toEqual({
      label: 'Изменить сумму платежа',
      path: '/obligations/loans',
      query: { loanId: 'l-1', action: 'change-amount', position: '3' },
    });
  });

  it('shows an executed loan item as «Исполнен», done, without payment or amount change actions (ADR-0026 §10)', () => {
    const fixture = TestBed.createComponent(PlanningComponent);
    fixture.detectChanges();
    flushLookups();
    occurrencesRequest().flush({ from: day('01'), to: day('28'), data: [] });
    const base = loan('l-1');
    const executedLoan = {
      ...base,
      schedule: base.schedule.map((item) => ({ ...item, status: 'Paid', canChangeAmount: false, changeAmountUnavailableReason: 'ItemExecuted', isExecuted: true })),
    };
    httpMock.expectOne((req) => req.url === `${api}/loans`).flush(page([executedLoan]));
    fixture.detectChanges();

    const event = fixture.componentInstance.events()[0];
    expect(fixture.componentInstance.eventStatusLabel(event)).toBe('Исполнен');
    expect(fixture.componentInstance.eventIsAttention(event)).toBe(false);
    expect(fixture.componentInstance.loanAmountLink(event)).toBeNull();
    expect(fixture.componentInstance.loanEventQuery(event)).toEqual({ loanId: 'l-1' });
  });

  it('hides loan payments while one plan is selected in the filter', () => {
    const fixture = TestBed.createComponent(PlanningComponent);
    fixture.detectChanges();
    flushLookups();
    occurrencesRequest().flush({ from: day('01'), to: day('28'), data: [occurrence] });
    httpMock.expectOne((req) => req.url === `${api}/loans`).flush(page([loan('l-1')]));

    const component = fixture.componentInstance;
    component.occurrenceFilter.setValue({ planId: 'p-1' });
    flushLookups();
    occurrencesRequest().flush({ from: day('01'), to: day('28'), data: [occurrence] });
    expect(component.events().map((event) => event.kind)).toEqual(['plan']);
  });

  it('keeps plan occurrences and reports the failure when loans cannot be loaded', () => {
    const fixture = TestBed.createComponent(PlanningComponent);
    fixture.detectChanges();
    flushLookups();
    occurrencesRequest().flush({ from: day('01'), to: day('28'), data: [occurrence] });
    httpMock.expectOne((req) => req.url === `${api}/loans`).flush({ title: 'boom' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();

    const component = fixture.componentInstance;
    expect(component.events()).toHaveLength(1);
    expect(component.loansError()).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain(component.loansError()!);
    expect(fixture.nativeElement.textContent).not.toContain('Наступления планов показаны полностью');
  });

  it('opens a month chosen in the month picker through the shared URL month and loads its occurrences', async () => {
    const fixture = TestBed.createComponent(PlanningComponent);
    const component = fixture.componentInstance;
    fixture.detectChanges();
    flushLookups();
    occurrencesRequest().flush({ from: day('01'), to: day('28'), data: [] });
    httpMock.expectOne((req) => req.url === `${api}/loans`).flush(page([]));
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    const trigger = root.querySelector('app-month-picker .app-month-picker__trigger') as HTMLButtonElement;
    trigger.click();
    fixture.detectChanges();
    (root.querySelector('.app-month-picker__title') as HTMLButtonElement).click();
    fixture.detectChanges();
    const yearCell = Array.from(root.querySelectorAll<HTMLButtonElement>('.app-month-picker__cell')).at(-1) as HTMLButtonElement;
    const year = Number(yearCell.textContent?.trim());
    yearCell.click();
    fixture.detectChanges();
    const march = Array.from(root.querySelectorAll<HTMLButtonElement>('.app-month-picker__cell')).find(
      (button) => button.textContent?.trim() === 'Март',
    ) as HTMLButtonElement;
    march.click();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(TestBed.inject(Router).url).toBe(`/?month=${year}-03`);
    expect(component.month()).toBe(`${year}-03`);
    const request = occurrencesRequest();
    expect(request.request.params.get('from')).toBe(`${year}-03-01`);
    expect(request.request.params.get('to')).toBe(`${year}-03-31`);
    httpMock.match((req) => req.url === `${api}/reporting/upcoming-payments`).forEach((req) => req.flush({ items: [] }));
    httpMock.match((req) => req.url === `${api}/loans`).forEach((req) => req.flush(page([])));
  });

  it('renders the month grid and opens the day of a clicked cell', () => {
    const fixture = TestBed.createComponent(PlanningComponent);
    const component = fixture.componentInstance;
    component.setView('month');
    fixture.detectChanges();
    flushLookups();
    occurrencesRequest().flush({ from: day('01'), to: day('28'), data: [occurrence] });
    httpMock.expectOne((req) => req.url === `${api}/loans`).flush(page([loan('l-1')]));
    fixture.detectChanges();

    const cell: HTMLButtonElement = fixture.nativeElement.querySelector(`button.day[aria-label^="5 "]`);
    expect(cell).toBeTruthy();
    cell.click();
    fixture.detectChanges();
    expect(component.selectedDate()).toBe(day('05'));
    expect(fixture.nativeElement.querySelector('.day-panel').textContent).toContain('Действия');
  });

  it('moves a plan occurrence by dragging its chip onto another day', () => {
    const fixture = TestBed.createComponent(PlanningComponent);
    const component = fixture.componentInstance;
    component.setView('month');
    fixture.detectChanges();
    flushLookups();
    occurrencesRequest().flush({ from: day('01'), to: day('28'), data: [occurrence] });
    httpMock.expectOne((req) => req.url === `${api}/loans`).flush(page([]));
    fixture.detectChanges();

    const chip: HTMLElement = fixture.nativeElement.querySelector('.chip--draggable');
    const target: HTMLButtonElement = fixture.nativeElement.querySelector(`button.day[data-date="${day('12')}"]`);
    expect(chip).toBeTruthy();
    const originalElementFromPoint = document.elementFromPoint;
    document.elementFromPoint = () => target;
    try {
      const pointer = (type: string, x: number) =>
        new PointerEvent(type, { bubbles: true, pointerId: 1, pointerType: 'mouse', button: 0, clientX: x, clientY: 10 });
      chip.dispatchEvent(pointer('pointerdown', 10));
      chip.dispatchEvent(pointer('pointermove', 40));
      fixture.detectChanges();
      expect(component.drag()?.targetDate).toBe(day('12'));
      expect(target.classList).toContain('is-drop-target');
      chip.dispatchEvent(pointer('pointerup', 40));
      fixture.detectChanges();
    } finally {
      document.elementFromPoint = originalElementFromPoint;
    }

    const move = httpMock.expectOne(`${api}/planned-transactions/p-1/occurrences/${day('05')}/move`);
    expect(move.request.body).toEqual({ date: day('12') });
    expect(component.drag()).toBeNull();
  });

  it('opens the destination month after a drop on a day of the next month', async () => {
    // A fixed month whose grid ends with days of the next month (December 2026 ends on a Thursday).
    // "Today" is pinned into December 2026: the URL omits the current month, so January 2027 must not be it.
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-15T12:00:00Z'));
    await TestBed.inject(Router).navigateByUrl('/?month=2026-12');
    const fixture = TestBed.createComponent(PlanningComponent);
    const component = fixture.componentInstance;
    component.setView('month');
    fixture.detectChanges();
    flushLookups();
    const december = { ...occurrence, occurrenceDate: '2026-12-05', effectiveDate: '2026-12-05' };
    occurrencesRequest().flush({ from: '2026-12-01', to: '2026-12-31', data: [december] });
    httpMock.expectOne((req) => req.url === `${api}/loans`).flush(page([]));
    fixture.detectChanges();

    const outside: HTMLButtonElement = fixture.nativeElement.querySelector('button.day[data-date="2027-01-03"]');
    expect(outside).toBeTruthy();
    const chip: HTMLElement = fixture.nativeElement.querySelector('.chip--draggable');
    const originalElementFromPoint = document.elementFromPoint;
    document.elementFromPoint = () => outside;
    try {
      const pointer = (type: string, x: number) =>
        new PointerEvent(type, { bubbles: true, pointerId: 1, pointerType: 'mouse', button: 0, clientX: x, clientY: 10 });
      chip.dispatchEvent(pointer('pointerdown', 10));
      chip.dispatchEvent(pointer('pointermove', 40));
      chip.dispatchEvent(pointer('pointerup', 40));
    } finally {
      document.elementFromPoint = originalElementFromPoint;
    }

    httpMock
      .expectOne(`${api}/planned-transactions/p-1/occurrences/2026-12-05/move`)
      .flush({ ...december, effectiveDate: '2027-01-03', isMoved: true });
    await fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/?month=2027-01');
    expect(component.month()).toBe('2027-01');
    expect(component.selectedDate()).toBe('2027-01-03');
    expect(occurrencesRequest().request.params.get('from')).toBe('2027-01-01');
  });

  it('changes the amount of this and all following payments when the checkbox is set', () => {
    const fixture = TestBed.createComponent(PlanningComponent);
    const component = fixture.componentInstance;
    fixture.detectChanges();
    flushLookups();
    occurrencesRequest().flush({ from: day('01'), to: day('28'), data: [occurrence] });
    httpMock.match((req) => req.url === `${api}/loans`).forEach((req) => req.flush(page([])));
    fixture.detectChanges();

    component.amountForm.reset({ amount: '1500', applyToFollowing: true });
    component.amountOccurrence.set(occurrence as PlannedOccurrence);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Изменить для всех следующих платежей');
    expect(fixture.nativeElement.textContent).not.toContain('тоже заменятся');

    component.saveAmount();
    const put = httpMock.expectOne(`${api}/planned-transactions/p-1/occurrences/${day('05')}/amount`);
    expect(put.request.body).toEqual({ amount: '1500', applyToFollowing: true });
    put.flush(occurrence);

    // The plan changed too: cached plans are reloaded so the plan form does not write the old amount back.
    expect(httpMock.match((req) => req.url === `${api}/planned-transactions`).length).toBeGreaterThanOrEqual(2);
  });

  it('does not drag a loan payment or an executed occurrence', () => {
    const fixture = TestBed.createComponent(PlanningComponent);
    const component = fixture.componentInstance;
    component.setView('month');
    fixture.detectChanges();
    flushLookups();
    occurrencesRequest().flush({ from: day('01'), to: day('28'), data: [{ ...occurrence, status: 'Executed' }] });
    httpMock.expectOne((req) => req.url === `${api}/loans`).flush(page([loan('l-1')]));
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelectorAll('.chip').length).toBe(2);
    expect(fixture.nativeElement.querySelector('.chip--draggable')).toBeNull();
    expect(component.drag()).toBeNull();
  });

  it('the month grid has one Tab stop and moves it with the arrow keys', () => {
    const fixture = TestBed.createComponent(PlanningComponent);
    const component = fixture.componentInstance;
    component.setView('month');
    fixture.detectChanges();
    flushLookups();
    occurrencesRequest().flush({ from: day('01'), to: day('28'), data: [occurrence] });
    httpMock.expectOne((req) => req.url === `${api}/loans`).flush(page([]));
    component.selectDate(day('05'));
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const tabStops = () => Array.from(el.querySelectorAll<HTMLButtonElement>('button.day[tabindex="0"]'));
    expect(tabStops().map((button) => button.dataset['date'])).toEqual([day('05')]);

    const grid = el.querySelector<HTMLElement>('[role="grid"]')!;
    tabStops()[0].dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }));
    fixture.detectChanges();
    expect(tabStops().map((button) => button.dataset['date'])).toEqual([day('06')]);
    expect(document.activeElement?.getAttribute('data-date')).toBe(day('06'));

    grid.querySelector<HTMLButtonElement>(`[data-date="${day('06')}"]`)!.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true }),
    );
    fixture.detectChanges();
    expect(tabStops().map((button) => button.dataset['date'])).toEqual([day('13')]);
    // Moving focus does not change the selected day; Enter/Space (a click) does.
    expect(component.selectedDate()).toBe(day('05'));
  });
});

describe('PlanningComponent ?planId= drill-down', () => {
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;
  const plan = {
    id: 'p-1',
    operationTypeId: 't-rent',
    direction: 'Expense',
    amount: money('1000'),
    walletId: null,
    description: 'Аренда',
    startDate: day('01'),
    recurrence: { frequency: 'Monthly', interval: 1 },
    status: 'Active',
    hasExecutions: false,
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-01-01T00:00:00Z',
  };

  beforeEach(async () => {
    restoreDialog = stubNativeDialog();
    await TestBed.configureTestingModule({
      imports: [PlanningComponent, HttpClientTestingModule],
      providers: [provideRouter([])],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    TestBed.resetTestingModule();
    restoreDialog();
  });

  async function open(planId: string, plans: unknown[]) {
    await TestBed.inject(Router).navigateByUrl(`/?planId=${planId}`);
    const fixture = TestBed.createComponent(PlanningComponent);
    fixture.detectChanges();
    httpMock.match((req) => req.url === `${api}/planned-transactions`).forEach((req) => req.flush(page(plans)));
    httpMock
      .match((req) => /\/(currencies|wallets|operation-types|operation-types\/tree|operation-behavior-kinds|loans)$/.test(req.url))
      .forEach((req) => req.flush(req.request.url.endsWith('/operation-behavior-kinds') ? [] : page([])));
    return fixture;
  }

  it('opens the plan detail of the linked plan once the plans are loaded', async () => {
    const fixture = await open('p-1', [plan]);
    expect(fixture.componentInstance.detailPlan()?.id).toBe('p-1');
  });

  it('explains a plan that is not in the loaded list instead of doing nothing', async () => {
    const fixture = await open('p-missing', [plan]);
    expect(fixture.componentInstance.detailPlan()).toBeNull();
    expect(fixture.componentInstance.actionError()).toContain('не найден');
    await fixture.whenStable();
    // The broken link is dropped, so a reload does not show the same error again.
    expect(TestBed.inject(Router).url).toBe('/');
  });

  it('keeps ?planId= while the detail is open and drops it when the detail closes', async () => {
    const fixture = await open('p-1', [plan]);
    const router = TestBed.inject(Router);
    expect(router.url).toBe('/?planId=p-1');

    fixture.componentInstance.closePlanDetail();
    await fixture.whenStable();
    expect(router.url).toBe('/');
  });
  it('a late response of the previously opened plan does not overwrite the detail shown now', async () => {
    const other = { ...plan, id: 'p-2', description: 'Связь' };
    const fixture = await open('p-1', [plan, other]);
    const detailRequest = (planId: string) =>
      httpMock.expectOne((req) => req.url === `${api}/planned-occurrences` && req.params.get('plannedTransactionId') === planId);
    const first = detailRequest('p-1');

    fixture.componentInstance.openPlanDetail(other as never);
    const second = detailRequest('p-2');

    expect(first.cancelled).toBe(true);
    expect(fixture.componentInstance.detailOccurrences()).toEqual([]);
    second.flush(page([{ ...occurrence, plannedTransactionId: 'p-2' }]));
    expect(fixture.componentInstance.detailOccurrences().map((item) => item.plannedTransactionId)).toEqual(['p-2']);
    expect(fixture.componentInstance.detailLoading()).toBe(false);
  });
});

/** Routed as `/planning/calendar` and `/planning/plans` (ADR-0017 §11): the section tabs switch the view. */
describe('PlanningComponent routed views', () => {
  let restoreDialog: () => void;

  beforeEach(async () => {
    restoreDialog = stubNativeDialog();
    await TestBed.configureTestingModule({
      imports: [HttpClientTestingModule],
      providers: [provideRouter([{ path: 'planning/:view', component: PlanningComponent }])],
    }).compileComponents();
  });

  afterEach(() => {
    TestBed.resetTestingModule();
    restoreDialog();
  });

  it('shows the view of the URL, hides the inner tabs and switches the view through the URL keeping shared params', async () => {
    const { RouterTestingHarness } = await import('@angular/router/testing');
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/planning/plans?month=2026-12&planId=p-9', PlanningComponent);
    harness.detectChanges();
    expect(component.routedView()).toBe(true);
    expect(component.activeTab()).toBe('plans');
    expect(harness.routeNativeElement!.querySelector('h1')!.textContent!.trim()).toBe('Планы');
    expect(harness.routeNativeElement!.querySelector<HTMLElement>('app-tabs')!.parentElement!.hidden).toBe(true);

    component.selectTab('occurrences');
    await harness.fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/planning/calendar?month=2026-12');
    expect(component.activeTab()).toBe('occurrences');
  });
});

/** P3.6: sums of the calendar come from GET /reporting/financial-plan (ADR-0017 §11), the month is the shared URL month. */
describe('PlanningComponent calendar from the financial plan read model', () => {
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;
  const rentPlan = {
    id: FIXTURE_PLAN_RENT_EUR,
    operationTypeId: 't-rent',
    direction: 'Expense',
    amount: { amount: '650', currencyId: 'c-eur' },
    walletId: null,
    description: 'Аренда',
    startDate: '2026-01-27',
    recurrence: { frequency: 'Monthly', interval: 1 },
    status: 'Active',
    hasExecutions: false,
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-01-01T00:00:00Z',
  };
  const oneOffPlan = { ...rentPlan, id: 'p-once', description: 'Ремонт', recurrence: null };
  const december = { ...occurrence, occurrenceDate: '2026-12-05', effectiveDate: '2026-12-05' };

  beforeEach(async () => {
    // "Today" is pinned into December 2026 — the month of the fixtures (the URL omits the current month).
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-15T12:00:00Z'));
    restoreDialog = stubNativeDialog();
    await TestBed.configureTestingModule({
      imports: [PlanningComponent],
      providers: [provideRouter([]), provideHttpClient(withInterceptors([dataMutationsInterceptor])), provideHttpClientTesting()],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    TestBed.resetTestingModule();
    restoreDialog();
    vi.useRealTimers();
  });

  const planRequests = () => httpMock.match((req) => req.url === `${api}/reporting/financial-plan`);

  async function openDecember(): Promise<ComponentFixture<PlanningComponent>> {
    await TestBed.inject(Router).navigateByUrl('/?month=2026-12');
    const fixture = TestBed.createComponent(PlanningComponent);
    fixture.componentInstance.setView('month');
    fixture.detectChanges();
    httpMock
      .match((req) => /\/(currencies|wallets|operation-types|operation-types\/tree|operation-behavior-kinds)$/.test(req.url))
      .forEach((req) =>
        req.flush(
          req.request.url.endsWith('/currencies')
            ? page([{ id: FIXTURE_USD, code: 'USD', name: 'Доллар', isActive: true }])
            : req.request.url.endsWith('/operation-behavior-kinds')
              ? []
              : page([]),
        ),
      );
    httpMock.match((req) => req.url === `${api}/planned-transactions`).forEach((req) => req.flush(page([rentPlan, oneOffPlan])));
    httpMock.match((req) => req.url === `${api}/reporting/upcoming-payments`).forEach((req) => req.flush({ items: [] }));
    httpMock.match((req) => req.url === `${api}/loans`).forEach((req) => req.flush(page([])));
    httpMock.match((req) => req.url === `${api}/planned-occurrences`).forEach((req) => req.flush({ data: [december] }));
    const [request] = planRequests();
    expect(request.request.params.get('from')).toBe('2026-12-01');
    expect(request.request.params.get('to')).toBe('2026-12-31');
    request.flush(decemberFinancialPlan());
    fixture.detectChanges();
    return fixture;
  }

  const dayVm = (fixture: ComponentFixture<PlanningComponent>, date: string) =>
    fixture.componentInstance
      .calendarVm()
      .weeks.flat()
      .find((cell) => cell.date === date)!;

  it('fills the day cells and the month totals from scheduled.days[] and totals.schedule', async () => {
    const fixture = await openDecember();
    const vm = fixture.componentInstance.calendarVm();

    expect(dayVm(fixture, '2026-12-17').amounts).toEqual({ incomeText: null, expenseText: '−300 USD', incomplete: false });
    expect(dayVm(fixture, '2026-12-31').amounts?.incomeText).toBe('+4 000 USD');
    expect(dayVm(fixture, '2026-12-05').amounts).toBeNull();
    expect(dayVm(fixture, '2026-12-17').ariaLabel).toContain('ожидается −300 USD');
    expect(vm.totals).toEqual([
      { currencyId: FIXTURE_USD, currencyCode: 'USD', label: 'Осталось', scopeText: 'Доступные счета', incomeText: '+4 000 USD', expenseText: '−1 815 USD', subsetLabel: null, incomplete: false },
    ]);
    const cell = (fixture.nativeElement as HTMLElement).querySelector('button.day[data-date="2026-12-27"] .day__sums');
    expect(cell?.textContent).toContain('−715 USD');
  });

  it('with the plan filter shows the byPlan totals labelled as a subset and only that plan in the cells', async () => {
    const fixture = await openDecember();
    fixture.componentInstance.occurrenceFilter.setValue({ planId: FIXTURE_PLAN_RENT_EUR });
    httpMock.match((req) => req.url === `${api}/planned-occurrences`).forEach((req) => req.flush({ data: [] }));
    httpMock.match((req) => req.url === `${api}/reporting/upcoming-payments`).forEach((req) => req.flush({ items: [] }));
    fixture.detectChanges();

    // The filter is local: the read model is not requested again.
    expect(planRequests()).toHaveLength(0);
    const [total] = fixture.componentInstance.calendarVm().totals;
    expect(total.expenseText).toBe('−715 USD');
    expect(total.subsetLabel).toBe('План «Аренда»');
    expect(dayVm(fixture, '2026-12-27').amounts?.expenseText).toBe('−715 USD');
    expect(dayVm(fixture, '2026-12-17').amounts).toBeNull();
    expect((fixture.nativeElement as HTMLElement).querySelector('.metrics')?.textContent).toContain('План «Аренда»');
  });

  it('reloads the read model after a confirmed write (skip) and keeps the totals of the server', async () => {
    const fixture = await openDecember();
    fixture.componentInstance.toggleSkip(december as PlannedOccurrence);
    httpMock.expectOne(`${api}/planned-transactions/p-1/occurrences/2026-12-05/skip`).flush({ ...december, status: 'Skipped' });

    const [reload] = planRequests();
    expect(reload).toBeTruthy();
    const plan = decemberFinancialPlan();
    plan.totals.schedule = { ...plan.totals.schedule, remainingExpense: { amount: '815', currencyId: FIXTURE_USD } };
    reload.flush(plan);
    expect(fixture.componentInstance.calendarVm().totals[0].expenseText).toBe('−815 USD');
  });

  it('switches the month through the shared state: the URL, the occurrences and the read model follow', async () => {
    const fixture = await openDecember();
    fixture.componentInstance.nextMonth();
    await fixture.whenStable();

    expect(TestBed.inject(Router).url).toBe('/?month=2027-01');
    expect(httpMock.expectOne((req) => req.url === `${api}/planned-occurrences`).request.params.get('from')).toBe('2027-01-01');
    expect(planRequests().map((req) => req.request.params.get('from'))).toEqual(['2027-01-01']);
  });

  it('offers retry when the read model fails while the occurrences stay usable', async () => {
    await TestBed.inject(Router).navigateByUrl('/?month=2026-12');
    const fixture = TestBed.createComponent(PlanningComponent);
    fixture.detectChanges();
    planRequests()[0].flush({ title: 'boom' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(fixture.componentInstance.calendarVm().totals).toEqual([]);
    expect(fixture.componentInstance.calendarVm().totalsError).toBeTruthy();

    fixture.componentInstance.onCalendarAction({ type: 'retry-totals' });
    expect(planRequests()).toHaveLength(1);
  });

  it('the execute dialog says a new operation is created, in its title and button', async () => {
    const fixture = await openDecember();
    fixture.componentInstance.executeOccurrence.set(december as PlannedOccurrence);
    fixture.detectChanges();
    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Новая операция по плану');
    expect(text).toContain('Создать операцию');
    expect(text).not.toContain('Будет создана');
  });

  it('the execute dialog of a fund-linked occurrence is a spending of the fund (#96)', async () => {
    const fixture = await openDecember();
    fixture.componentInstance.funds.set([{ id: 'f-1', name: 'Отпуск', currencyId: (december as PlannedOccurrence).plannedAmount.currencyId } as Fund]);
    fixture.componentInstance.executeOccurrence.set({ ...(december as PlannedOccurrence), fundId: 'f-1' });
    fixture.detectChanges();
    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Трата фонда по плану');
    expect(text).toContain('Трата фонда «Отпуск»');
    expect(text).toContain('Оплатить из фонда');
    expect(text).not.toContain('Создать операцию');
  });

  it('the plans tab marks one-off and recurring plans and filters by kind without losing one-off plans', async () => {
    const fixture = await openDecember();
    const component = fixture.componentInstance;
    expect(component.plansListVm().plans.map((row) => [row.title, row.kindLabel])).toEqual([
      ['Аренда', 'Повторяющийся'],
      ['Ремонт', 'Разовый'],
    ]);

    component.planFilter.controls.kind.setValue('once');
    expect(component.plansListVm().plans.map((row) => row.title)).toEqual(['Ремонт']);
    component.planFilter.controls.kind.setValue('recurring');
    expect(component.plansListVm().plans.map((row) => row.title)).toEqual(['Аренда']);
  });
});
