import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { environment } from '../../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { LoansComponent } from './loans-page.component';

const api = environment.apiBaseUrl;
const page = (data: unknown[]) => ({ data, pagination: { nextCursor: null, hasMore: false } });
const money = (amount: string) => ({ amount, currencyId: 'c-rub' });
const loan = (status: string) => ({
  id: 'l-1',
  creditorName: 'Сбербанк',
  name: 'Автокредит',
  currencyId: 'c-rub',
  amountToRepay: money('1200'),
  paidAmount: money('300'),
  remainingAmount: money('900'),
  scheduledAmount: money('1200'),
  startDate: '2026-01-01',
  status,
  nextPayment: { dueDate: '2026-12-01', amount: money('300'), paidAmount: money('0'), outstandingAmount: money('300'), status: 'Expected' },
  schedule: [],
  payments: [],
  cancelledAt: null,
  createdAt: '2026-01-01T00:00:00Z',
  updatedAt: '2026-01-01T00:00:00Z',
  scheduleRevision: 'rev-1',
  isLegacy: false,
  legacyKind: null,
});
const scheduleItem = (position: number, dueDate: string, paid: boolean) => ({
  position,
  dueDate,
  amount: money('300'),
  paidAmount: money(paid ? '300' : '0'),
  outstandingAmount: money(paid ? '0' : '300'),
  status: paid ? 'Paid' : 'Expected',
  canChangeAmount: !paid,
  changeAmountUnavailableReason: paid ? 'ItemPaid' : null,
});
const scheduled = () => ({
  ...loan('Active'),
  schedule: [scheduleItem(0, '2026-11-01', true), scheduleItem(1, '2026-12-01', false), scheduleItem(2, '2026-12-01', false)],
});

describe('LoansComponent cross-links', () => {
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;

  function setup(query: Record<string, string>) {
    TestBed.configureTestingModule({
      imports: [LoansComponent, HttpClientTestingModule],
      providers: [provideRouter([]), { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(query) } } }],
    });
    httpMock = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(LoansComponent);
    fixture.detectChanges();
    httpMock
      .match((req) => /\/(loans\/creditor-names|currencies|wallets|operation-types|operation-types\/tree|operation-behavior-kinds|loans)$/.test(req.url))
      .forEach((req) => req.flush(req.request.url.endsWith('/operation-behavior-kinds') ? [] : page([])));
    httpMock.match(`${api}/reporting/debts-summary`).forEach((req) => req.flush({}, { status: 404, statusText: 'Not Found' }));
    return fixture;
  }

  beforeEach(() => (restoreDialog = stubNativeDialog()));
  afterEach(() => {
    // Destroy open dialogs while the native dialog stub is still in place.
    TestBed.resetTestingModule();
    restoreDialog();
  });

  it('opens the payment form of the loan from the calendar link (?loanId=…&action=pay)', () => {
    const fixture = setup({ loanId: 'l-1', action: 'pay' });
    httpMock.expectOne(`${api}/loans/l-1`).flush(loan('Active'));
    expect(fixture.componentInstance.paymentLoan()?.id).toBe('l-1');
    expect(fixture.componentInstance.detailsLoan()).toBeNull();
  });

  it('opens the detail instead of a payment for a loan that is no longer active', () => {
    const fixture = setup({ loanId: 'l-1', action: 'pay' });
    httpMock.expectOne(`${api}/loans/l-1`).flush(loan('Repaid'));
    expect(fixture.componentInstance.paymentLoan()).toBeNull();
    expect(fixture.componentInstance.detailsLoan()?.id).toBe('l-1');
  });

  it('filters the list by the creditor name from ?creditorName= (issue #140)', () => {
    const fixture = setup({ creditorName: 'Сбербанк' });
    expect(fixture.componentInstance.filterForm.getRawValue().creditorName).toBe('Сбербанк');
    expect(fixture.componentInstance.hasActiveFilter()).toBe(true);
  });

  it('offers the creditor names of saved loans in the filter and the form, never calling the old dictionary API (issue #140)', () => {
    TestBed.configureTestingModule({
      imports: [LoansComponent, HttpClientTestingModule],
      providers: [provideRouter([]), { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap({}) } } }],
    });
    httpMock = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(LoansComponent);
    fixture.detectChanges();
    httpMock.expectOne(`${api}/loans/creditor-names`).flush({ data: ['Альфа', 'Сбербанк'] });
    httpMock.expectNone((req) => req.url.includes('/creditors'));
    httpMock.match(() => true).forEach((req) => req.flush(req.request.url.endsWith('/operation-behavior-kinds') ? [] : page([])));
    expect(fixture.componentInstance.creditorNames()).toEqual(['Альфа', 'Сбербанк']);

    fixture.componentInstance.filterForm.setValue({ creditorName: 'Сбербанк' });
    fixture.componentInstance.loadLoans();
    const request = httpMock.expectOne((req) => req.url === `${api}/loans`);
    expect(request.request.params.get('creditorName')).toBe('Сбербанк');
    request.flush(page([loan('Active')]));
    expect(fixture.componentInstance.loansListVm().loans[0].creditorName).toBe('Сбербанк');
  });

  it('reports a missing loan instead of failing silently', () => {
    const fixture = setup({ loanId: 'gone' });
    httpMock.expectOne(`${api}/loans/gone`).flush({ detail: 'Кредит не найден.' }, { status: 404, statusText: 'Not Found' });
    expect(fixture.componentInstance.actionError()).toBeTruthy();
  });

  it('renders the loans through slot loans.list: next payment, «Платёж» opens the payment form, the name the detail', () => {
    const fixture = setup({});
    // setup() answered the first list request with an empty page; reload with one loan.
    fixture.componentInstance.onLoansListAction({ type: 'retry' });
    httpMock.expectOne((req) => req.url === `${api}/loans`).flush(page([loan('Active')]));
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;
    const list = element.querySelector('app-loans-list') as HTMLElement;
    expect(list.textContent).toContain('Автокредит');
    expect(list.textContent).toContain('погашено 25%');

    (list.querySelector('button[aria-label="Внести платёж: Автокредит"]') as HTMLButtonElement).click();
    expect(fixture.componentInstance.paymentLoan()?.id).toBe('l-1');
    fixture.componentInstance.paymentLoan.set(null);

    (list.querySelector('.title-button') as HTMLButtonElement).click();
    expect(fixture.componentInstance.detailsLoan()?.id).toBe('l-1');
  });

  it('tells an empty list from an empty filter result', () => {
    expect(setup({}).componentInstance.loansListVm().status).toBe('empty');
    TestBed.resetTestingModule();
    expect(setup({ creditorName: 'Сбербанк' }).componentInstance.loansListVm().status).toBe('empty-filtered');
  });

  it('opens «Изменить сумму платежа» of the exact item from the calendar link (?action=change-amount&position=N)', () => {
    const fixture = setup({ loanId: 'l-1', action: 'change-amount', position: '2' });
    httpMock.expectOne(`${api}/loans/l-1`).flush(scheduled());
    expect(fixture.componentInstance.amountChange()).toMatchObject({ loan: { id: 'l-1' }, position: 2 });
    expect(fixture.componentInstance.detailsLoan()).toBeNull();
    expect(fixture.componentInstance.paymentLoan()).toBeNull();
  });

  it('an unknown position of the link opens the detail instead', () => {
    const fixture = setup({ loanId: 'l-1', action: 'change-amount', position: '7' });
    httpMock.expectOne(`${api}/loans/l-1`).flush(scheduled());
    expect(fixture.componentInstance.amountChange()).toBeNull();
    expect(fixture.componentInstance.detailsLoan()?.id).toBe('l-1');
  });

  it('the schedule rows of the detail offer «Изменить сумму» by position; a paid row has no such action', () => {
    const fixture = setup({});
    fixture.componentInstance.detailsLoan.set(scheduled() as never);
    fixture.detectChanges();
    const rows = Array.from(document.querySelectorAll('tr[data-position]')) as HTMLElement[];
    expect(rows.map((row) => row.dataset['position'])).toEqual(['0', '1', '2']);
    expect(rows[0].querySelector('[data-testid="schedule-change-amount"]')).toBeNull();

    (rows[2].querySelector('[data-testid="schedule-change-amount"] button') as HTMLButtonElement).click();
    expect(fixture.componentInstance.amountChange()?.position).toBe(2);
  });

  it('executed rows are marked «Исполнен», their amount cannot be changed; the detail shows the executed sum (ADR-0026 §10)', () => {
    const fixture = setup({});
    const executed = { ...scheduleItem(0, '2026-10-01', false), status: 'Paid', outstandingAmount: money('0'), canChangeAmount: false, changeAmountUnavailableReason: 'ItemExecuted', isExecuted: true };
    fixture.componentInstance.detailsLoan.set({ ...scheduled(), schedule: [executed, scheduleItem(1, '2026-12-01', false)], executedAmount: money('300') } as never);
    fixture.detectChanges();
    const rows = Array.from(document.querySelectorAll('tr[data-position]')) as HTMLElement[];
    expect(rows[0].dataset['executed']).toBe('true');
    expect(rows[0].textContent).toContain('Исполнен');
    expect(rows[1].dataset['executed']).toBeUndefined();
    expect(rows[0].querySelector('[data-testid="schedule-change-amount"]')).toBeNull();
    expect(rows[0].querySelector('[data-label="Оплачено"]')?.textContent?.trim()).toBe('—');
    expect(document.querySelector('[data-testid="loan-executed-amount"]')?.textContent).toContain('300');
    // R-121-2: the progress counts executed items as settled — (paid + executed) / to repay.
    expect(document.querySelector('[data-testid="loan-settled-percent"]')?.textContent).toContain('Погашено 50%');
  });

  it('creating a loan sends the terms and opens no second dialog', () => {
    const fixture = setup({});
    const component = fixture.componentInstance;
    component.openCreateForm();
    component.saveLoan({
      creditorName: 'Новый банк', name: 'Кредит', currencyId: 'c-rub', startDate: '', defaultWalletId: '', expenseOperationTypeId: '',
      terms: { monthlyPaymentAmount: '500', firstPaymentDate: '2027-01-31', numberOfPayments: 12 },
    });
    const request = httpMock.expectOne((req) => req.method === 'POST' && req.url === `${api}/loans`);
    expect(request.request.body).toMatchObject({ monthlyPaymentAmount: '500', numberOfPayments: 12 });
    expect(request.request.body).not.toHaveProperty('amountToRepay');
    expect(request.request.body).toMatchObject({ creditorName: 'Новый банк' });
    expect(request.request.body).not.toHaveProperty('creditorId');
    request.flush({ ...loan('Active'), schedule: [scheduleItem(0, '2027-01-31', false)] });
    // A new name joins the suggestions after the save.
    httpMock.expectOne(`${api}/loans/creditor-names`).flush({ data: ['Новый банк'] });
    expect(component.creditorNames()).toEqual(['Новый банк']);
    component.closeForm();
    expect(component.scheduleLoan()).toBeNull();
    expect(component.amountChange()).toBeNull();
  });

  it('a legacy loan shows the notice with the reconciliation action instead of the old mismatch warning', () => {
    const fixture = setup({});
    fixture.componentInstance.detailsLoan.set({ ...scheduled(), isLegacy: true, legacyKind: 'Mismatch', amountToRepay: money('1000') } as never);
    fixture.detectChanges();
    const notice = document.querySelector('[data-testid="loan-legacy-notice"]') as HTMLElement;
    expect(notice.textContent).toContain('Согласовать');
  });
});
