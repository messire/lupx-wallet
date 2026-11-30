import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { environment } from '../../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { DebtsComponent } from './debts-page.component';

const api = environment.apiBaseUrl;
const page = (data: unknown[]) => ({ data, pagination: { nextCursor: null, hasMore: false } });
const money = (amount: string) => ({ amount, currencyId: 'c-rub' });
const debt = {
  id: 'd-1',
  creditorId: 'cr-1',
  name: 'Долг другу',
  currencyId: 'c-rub',
  originalAmount: money('1000'),
  repaidAmount: money('250'),
  remainingAmount: money('750'),
  startDate: '2026-05-01',
  status: 'Active',
  repayments: [],
};
const fund = (id: string, linkedDebtId: string | null) => ({ id, name: `Фонд ${id}`, linkedDebtId, reserved: money('100') });

describe('DebtsComponent', () => {
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;

  function setup(query: Record<string, string> = {}) {
    TestBed.configureTestingModule({
      imports: [DebtsComponent, HttpClientTestingModule],
      providers: [provideRouter([]), { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(query) } } }],
    });
    httpMock = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(DebtsComponent);
    fixture.detectChanges();
    httpMock
      .match((req) => /\/(creditors|currencies|wallets|operation-types|operation-behavior-kinds)$/.test(req.url))
      .forEach((req) => req.flush(req.request.url.endsWith('/operation-behavior-kinds') ? [] : page([])));
    httpMock.match(`${api}/reporting/debts-summary`).forEach((req) => req.flush({}, { status: 404, statusText: 'Not Found' }));
    httpMock.match((req) => req.url === `${api}/debts`).forEach((req) => req.flush(page([debt])));
    httpMock.match(`${api}/debts/summary`).forEach((req) => req.flush({ currencies: [] }));
    return fixture;
  }

  beforeEach(() => (restoreDialog = stubNativeDialog()));
  afterEach(() => {
    // Destroy open dialogs while the native dialog stub is still in place.
    TestBed.resetTestingModule();
    restoreDialog();
  });

  it('opens the debt detail from ?debtId= and shows the fund linked to it', () => {
    const fixture = setup({ debtId: 'd-1' });
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([fund('f-1', 'd-1'), fund('f-2', 'd-other')]));
    httpMock.expectOne(`${api}/debts/d-1`).flush(debt);
    fixture.detectChanges();

    const component = fixture.componentInstance;
    expect(component.detailsDebt()?.id).toBe('d-1');
    expect(component.linkedFunds(debt as never).map((item) => item.id)).toEqual(['f-1']);
    expect(fixture.nativeElement.textContent).toContain('Фонд f-1');
  });

  it('jumps from a creditor to the debt list filtered by it', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([]));
    const component = fixture.componentInstance;
    component.selectTab('creditors');
    component.showCreditorDebts({ id: 'cr-1', name: 'Банк', isActive: true } as never);
    expect(component.activeTab()).toBe('debts');
    const request = httpMock.expectOne((req) => req.url === `${api}/debts`);
    expect(request.request.params.get('creditorId')).toBe('cr-1');
  });
});
