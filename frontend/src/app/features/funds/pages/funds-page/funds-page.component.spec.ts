import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { environment } from '../../../../../environments/environment';
import { Fund } from '../../../../data-access/funds/funds-api.models';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { FundsComponent } from './funds-page.component';

const api = environment.apiBaseUrl;
const page = (data: unknown[]) => ({ data, pagination: { nextCursor: null, hasMore: false } });
const money = (amount: string) => ({ amount, currencyId: 'c-rub' });

function fund(overrides: Partial<Fund>): Fund {
  return {
    id: 'f-1',
    name: 'Отпуск',
    currencyId: 'c-rub',
    targetAmount: money('1000.00'),
    creditorName: null,
    startDate: null,
    reserved: money('250.50'),
    spent: money('0'),
    progress: '0.2505',
    remaining: money('1000.00'),
    toReserve: money('749.50'),
    isReached: false,
    deficit: money('0'),
    linkedLoanId: null,
    status: 'Active',
    hasAllocationHistory: true,
    hasSpendings: false,
    spendings: [],
    allocations: [],
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-01-01T00:00:00Z',
    ...overrides,
  };
}

describe('FundsComponent', () => {
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;

  function setup(query: Record<string, string> = {}) {
    TestBed.configureTestingModule({
      imports: [FundsComponent, HttpClientTestingModule],
      providers: [provideRouter([]), { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(query) } } }],
    });
    httpMock = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(FundsComponent);
    fixture.detectChanges();
    httpMock
      .match((req) => /\/(currencies|wallets|loans|operation-types|operation-behavior-kinds)$/.test(req.url))
      .forEach((req) => req.flush(req.request.url.endsWith('/operation-behavior-kinds') ? [] : page([])));
    httpMock.match((req) => req.url.endsWith('/wallet-reservations')).forEach((req) => req.flush([]));
    return fixture;
  }

  beforeEach(() => (restoreDialog = stubNativeDialog()));
  afterEach(() => {
    // Destroy open dialogs while the native dialog stub is still in place.
    TestBed.resetTestingModule();
    restoreDialog();
  });

  it('shows target, spent, the server «Осталось», reserve, server progress and the coverage deficit', () => {
    const fixture = setup();
    // remaining differs from target − spent on purpose: the card must show the server value, not compute it.
    httpMock
      .expectOne((req) => req.url === `${api}/funds`)
      .flush(page([fund({ deficit: money('50'), spent: money('100.00'), remaining: money('777.00'), progress: '0.3505' })]));
    fixture.detectChanges();

    const component = fixture.componentInstance;
    const current = component.funds()[0];
    expect(component.isGoalReached(current)).toBe(false);
    const text: string = fixture.nativeElement.querySelector('.fund-card').textContent;
    expect(text).toContain('Осталось');
    expect(text).toContain('777');
    expect(text).not.toContain('900');
    expect(text).toContain('Потрачено');
    expect(text).toContain('Зарезервировано');
    expect(text).not.toContain('Достигнут');
    expect(text).toContain('Дефицит обеспечения');
    expect(text).toContain('35%');
    expect(fixture.nativeElement.querySelector('[aria-label="Расход в счёт фонда: Отпуск"]')).not.toBeNull();
  });

  it('shows «Достигнут» from the server isReached and keeps the fund active (closed manually)', () => {
    const fixture = setup();
    httpMock
      .expectOne((req) => req.url === `${api}/funds`)
      .flush(page([fund({ spent: money('1000.00'), remaining: money('0'), progress: '1', isReached: true, hasSpendings: true })]));
    fixture.detectChanges();
    const component = fixture.componentInstance;
    const current = component.funds()[0];
    expect(component.isGoalReached(current)).toBe(true);
    const card: HTMLElement = fixture.nativeElement.querySelector('.fund-card');
    expect(card.textContent).toContain('Достигнут');
    expect(card.textContent).toContain('Активен');
    // Nothing is left to spend; a fund with expenses cannot be deleted.
    expect(component.canSpend(current)).toBe(false);
    expect(component.canDelete(current)).toBe(false);
  });

  it('shows the free-text creditor and links a fund only to a loan', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([fund({ creditorName: 'Иван' })]));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.fund-card').textContent).toContain('Кредитор: Иван');
    expect(fixture.componentInstance.linkTarget(fund({ linkedLoanId: 'l-1' }))).toEqual({ path: '/obligations/loans', query: { loanId: 'l-1' } });
    expect(fixture.componentInstance.linkTarget(fund({}))).toBeNull();
    expect(httpMock.match((req) => req.url.includes('/debts'))).toHaveLength(0);
  });

  it('opens the fund detail from ?fundId= with the history of expenses, a deleted one greyed out', () => {
    const fixture = setup({ fundId: 'f-9' });
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([]));
    httpMock.expectOne(`${api}/funds/f-9`).flush(
      fund({
        id: 'f-9',
        hasSpendings: true,
        spendings: [
          { operationId: 'op-1', walletId: 'w-1', amount: money('100.00'), spendingDate: '2026-11-01', isCounted: true },
          { operationId: 'op-2', walletId: 'w-1', amount: money('40.00'), spendingDate: '2026-11-02', isCounted: false },
        ],
      }),
    );
    fixture.detectChanges();
    expect(fixture.componentInstance.detailsFund()?.id).toBe('f-9');
    const rows = [...document.querySelectorAll('[aria-label="История расходов в счёт фонда"] tbody tr')];
    expect(rows).toHaveLength(2);
    expect(rows[0].classList.contains('is-deleted')).toBe(false);
    expect(rows[1].classList.contains('is-deleted')).toBe(true);
    expect(rows[1].textContent).toContain('Операция удалена — не учитывается');
  });

  it('records an expense against the fund and reloads funds, reserves and wallets', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([fund({})]));
    const component = fixture.componentInstance;
    component.chooseDetailAction('spend', component.funds()[0]);
    expect(component.spendingFund()?.id).toBe('f-1');

    const body = { walletId: 'w-1', operationTypeId: 'ot-1', amount: '100.00', spendingDate: '2026-12-01' };
    component.saveSpending(body);
    const post = httpMock.expectOne(`${api}/funds/f-1/spendings`);
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual(body);
    post.flush(fund({ spent: money('100.00'), remaining: money('900.00') }));

    expect(component.spendingFund()).toBeNull();
    expect(component.successMessage()).toBe('Расход учтён');
    httpMock.expectOne((req) => req.url === `${api}/funds`);
    httpMock.expectOne((req) => req.url.endsWith('/wallet-reservations'));
    httpMock.expectOne((req) => req.url === `${api}/wallets`);
  });
});
