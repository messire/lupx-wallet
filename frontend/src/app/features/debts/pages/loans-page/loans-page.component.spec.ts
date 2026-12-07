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
  creditorId: 'cr-1',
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
      .match((req) => /\/(creditors|currencies|wallets|operation-types|operation-types\/tree|operation-behavior-kinds|loans)$/.test(req.url))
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

  it('filters the list by the creditor from ?creditorId=', () => {
    const fixture = setup({ creditorId: 'cr-9' });
    expect(fixture.componentInstance.filterForm.getRawValue().creditorId).toBe('cr-9');
    expect(fixture.componentInstance.hasActiveFilter()).toBe(true);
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
    expect(list.textContent).toContain('оплачено 25%');

    (list.querySelector('button[aria-label="Внести платёж: Автокредит"]') as HTMLButtonElement).click();
    expect(fixture.componentInstance.paymentLoan()?.id).toBe('l-1');
    fixture.componentInstance.paymentLoan.set(null);

    (list.querySelector('.title-button') as HTMLButtonElement).click();
    expect(fixture.componentInstance.detailsLoan()?.id).toBe('l-1');
  });

  it('tells an empty list from an empty filter result', () => {
    expect(setup({}).componentInstance.loansListVm().status).toBe('empty');
    TestBed.resetTestingModule();
    expect(setup({ creditorId: 'cr-9' }).componentInstance.loansListVm().status).toBe('empty-filtered');
  });
});
