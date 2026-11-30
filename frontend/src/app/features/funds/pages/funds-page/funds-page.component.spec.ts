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
    reserved: money('250.50'),
    progress: '0.2505',
    remaining: money('749.50'),
    deficit: money('0'),
    linkedDebtId: null,
    linkedLoanId: null,
    status: 'Active',
    hasAllocationHistory: true,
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
      .match((req) => /\/(currencies|wallets|debts|loans)$/.test(req.url))
      .forEach((req) => req.flush(page([])));
    httpMock.match((req) => req.url.endsWith('/wallet-reservations')).forEach((req) => req.flush([]));
    return fixture;
  }

  beforeEach(() => (restoreDialog = stubNativeDialog()));
  afterEach(() => {
    // Destroy open dialogs while the native dialog stub is still in place.
    TestBed.resetTestingModule();
    restoreDialog();
  });

  it('shows target, reserve, server progress, the server «До цели» and the coverage deficit', () => {
    const fixture = setup();
    // remaining differs from target − reserved on purpose: the card must show the server value, not compute it.
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([fund({ deficit: money('50'), remaining: money('700.00') })]));
    fixture.detectChanges();

    const component = fixture.componentInstance;
    const current = component.funds()[0];
    expect(component.isGoalReached(current)).toBe(false);
    const text: string = fixture.nativeElement.querySelector('.fund-card').textContent;
    expect(text).toContain('До цели');
    expect(text).toContain('700');
    expect(text).not.toContain('749.50');
    expect(text).not.toContain('Цель достигнута');
    expect(text).toContain('Дефицит обеспечения');
    expect(text).toContain('25%');
  });

  it('says the target is reached by the server progress, not a negative remainder', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([fund({ reserved: money('1200'), progress: '1.2' })]));
    fixture.detectChanges();
    expect(fixture.componentInstance.isGoalReached(fixture.componentInstance.funds()[0])).toBe(true);
    expect(fixture.nativeElement.querySelector('.fund-card').textContent).toContain('Цель достигнута');
  });

  it('links a fund to the detail of its debt on the obligations page', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([]));
    expect(fixture.componentInstance.linkTarget(fund({ linkedDebtId: 'd-1' }))).toEqual({ path: '/obligations/debts', query: { debtId: 'd-1' } });
    expect(fixture.componentInstance.linkTarget(fund({ linkedLoanId: 'l-1' }))).toEqual({ path: '/obligations/loans', query: { loanId: 'l-1' } });
  });

  it('opens the fund detail from ?fundId=', () => {
    const fixture = setup({ fundId: 'f-9' });
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([]));
    httpMock.expectOne(`${api}/funds/f-9`).flush(fund({ id: 'f-9' }));
    expect(fixture.componentInstance.detailsFund()?.id).toBe('f-9');
  });
});
