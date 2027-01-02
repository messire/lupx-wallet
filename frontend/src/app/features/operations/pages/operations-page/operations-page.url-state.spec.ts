import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { Operation } from '../../../../data-access/operations/operations-api.models';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { OperationsComponent } from './operations-page.component';

const wallet: Wallet = {
  id: 'wallet-1',
  name: 'Наличные USD',
  walletTypeId: 'wt-1',
  purposeDescription: null,
  displayCurrencyId: 'c-usd',
  primaryAccountId: 'wallet-1',
  balanceRatesAsOfDate: null,
  excludedAccountIds: [],
  accounts: [],
  accountingStartDate: '2026-01-01',
  currentBalance: { amount: '500', currencyId: 'c-usd' },
  includeInTotal: true,
  isPrimary: true,
  isArchived: false,
  displayOrder: 0,
  color: null,
  icon: null,
  createdAt: '2026-01-01T00:00:00Z',
  updatedAt: '2026-01-01T00:00:00Z',
};

const operation = (id: string, operationDate: string): Operation => ({
  id,
  kind: 'Expense',
  walletId: 'wallet-1',
  accountId: 'wallet-1',
  postings: [],
  operationTypeId: 'ot-exp',
  amount: { amount: '10.00', currencyId: 'c-usd' },
  operationDate,
  adjustmentMode: null,
  statedBalance: null,
  transfer: null,
  isDeleted: false,
  deletedAt: null,
  createdAt: '',
  updatedAt: '',
});

const emptyPage = { pagination: { nextCursor: null, hasMore: false } };

/** UI v2 (docs/design/v2/03 §3.2, 05 «Фильтры и периоды»): URL-held filters, `?create=` prefill, date grouping. */
describe('OperationsComponent — URL state and prefill', () => {
  let httpMock: HttpTestingController;
  let params: BehaviorSubject<ReturnType<typeof convertToParamMap>>;
  let restoreDialog: () => void;

  function setup(query: Record<string, string>): void {
    params = new BehaviorSubject(convertToParamMap(query));
    TestBed.configureTestingModule({
      imports: [OperationsComponent, HttpClientTestingModule],
      providers: [
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: {
            queryParamMap: params.asObservable(),
            get snapshot() {
              return { queryParamMap: params.value };
            },
          },
        },
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
  }

  function create(operations: Operation[] = []) {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const fixture = TestBed.createComponent(OperationsComponent);
    fixture.detectChanges();
    httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets`).flush({ data: [wallet], ...emptyPage });
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/currencies`)
      .flush({ data: [{ id: 'c-usd', code: 'USD', name: 'US Dollar' }], ...emptyPage });
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/operation-types/tree`)
      .flush({ data: [{ id: 'ot-exp', name: 'Продукты', behaviorKind: 'Expense', isActive: true }], ...emptyPage });
    const list = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/operations`);
    const listParams = list.request.params;
    list.flush({ data: operations, ...emptyPage });
    fixture.detectChanges();
    return { fixture, navigate, listParams };
  }

  // Restored after all tests: TestBed tears the component (and its open <dialog>) down after each test.
  beforeAll(() => {
    restoreDialog = stubNativeDialog();
  });

  afterAll(() => restoreDialog());

  afterEach(() => {
    httpMock.verify();
  });

  it('applies the filters from the URL to the first request', () => {
    setup({ walletId: 'wallet-1', dateFrom: '2026-09-01', dateTo: '2026-09-30' });
    const { fixture, listParams } = create();

    expect(listParams.get('walletId')).toBe('wallet-1');
    expect(listParams.get('dateFrom')).toBe('2026-09-01');
    expect(listParams.get('dateTo')).toBe('2026-09-30');
    expect(fixture.componentInstance.activeFilterCount()).toBe(3);
  });

  it('maps ?operationTypeId=&includeTypeDescendants=true to the branch filter (ADR-0018 §2, editor «История операций»)', () => {
    setup({ operationTypeId: 'ot-exp', includeTypeDescendants: 'true' });
    const { fixture, listParams } = create();

    expect(listParams.get('operationTypeId')).toBe('ot-exp');
    expect(listParams.get('includeTypeDescendants')).toBe('true');
    expect(fixture.componentInstance.filterForm.getRawValue().includeTypeDescendants).toBe(true);
    const scope = (fixture.nativeElement as HTMLElement).querySelector('[aria-label="Операции типа"]');
    expect(Array.from(scope?.querySelectorAll('button') ?? []).map((button) => [button.textContent?.trim(), button.getAttribute('aria-pressed')])).toEqual([
      ['Только этот тип', 'false'],
      ['Вся ветка', 'true'],
    ]);
  });

  it('without the flag the type filter is «Только этот тип»; «Вся ветка» sends includeTypeDescendants and writes it into the URL', () => {
    setup({ operationTypeId: 'ot-exp' });
    const { fixture, listParams, navigate } = create();
    expect(listParams.has('includeTypeDescendants')).toBe(false);

    fixture.componentInstance.setTypeScope(true);
    fixture.componentInstance.applyFilters();
    const request = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/operations`);
    expect(request.request.params.get('includeTypeDescendants')).toBe('true');
    request.flush({ data: [], ...emptyPage });
    expect(navigate).toHaveBeenLastCalledWith(
      [],
      expect.objectContaining({ queryParams: expect.objectContaining({ operationTypeId: 'ot-exp', includeTypeDescendants: 'true' }) }),
    );
  });

  it('writes the applied filters into the URL, replacing the history entry', () => {
    setup({});
    const { fixture, navigate } = create();
    const component = fixture.componentInstance;

    component.filterForm.patchValue({ walletId: 'wallet-1' });
    component.applyFilters();
    httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/operations`).flush({ data: [], ...emptyPage });

    expect(navigate).toHaveBeenLastCalledWith(
      [],
      expect.objectContaining({
        queryParams: { walletId: 'wallet-1', operationTypeId: null, includeTypeDescendants: null, dateFrom: null, dateTo: null, search: null },
        replaceUrl: true,
      }),
    );
  });

  // Issue #130: the description search is a filter like the others — URL, request, «Загрузить ещё», counter.
  it('searches by description: ?search= is applied, sent trimmed, kept for the next page and written to the URL', () => {
    setup({ search: 'guinness', walletId: 'wallet-1' });
    const { fixture, navigate, listParams } = create();
    const component = fixture.componentInstance;
    expect(listParams.get('search')).toBe('guinness');
    expect(listParams.get('walletId')).toBe('wallet-1');
    component.nextCursor.set('cursor-2');
    expect(component.filterForm.controls.search.value).toBe('guinness');
    expect(component.activeFilterCount()).toBe(2);

    component.loadMore();
    const more = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/operations` && r.params.get('cursor') === 'cursor-2');
    expect(more.request.params.get('search')).toBe('guinness');
    more.flush({ data: [], ...emptyPage });

    component.filterForm.controls.search.setValue('  Draught ');
    component.applyFilters();
    const applied = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/operations`);
    expect(applied.request.params.get('search')).toBe('Draught');
    applied.flush({ data: [], ...emptyPage });
    expect(navigate).toHaveBeenLastCalledWith([], expect.objectContaining({ queryParams: expect.objectContaining({ search: 'Draught' }) }));

    component.filterForm.controls.search.setValue('   ');
    component.applyFilters();
    const blank = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/operations`);
    expect(blank.request.params.has('search')).toBe(false);
    blank.flush({ data: [], ...emptyPage });
  });

  it('re-applies the filters when the URL changes on the same page (sidebar link without parameters)', () => {
    setup({ walletId: 'wallet-1', dateFrom: '2026-09-01' });
    const { fixture } = create();
    const component = fixture.componentInstance;

    params.next(convertToParamMap({}));

    const reload = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/operations`);
    expect(reload.request.params.get('walletId')).toBeNull();
    expect(reload.request.params.get('dateFrom')).toBeNull();
    reload.flush({ data: [], ...emptyPage });
    expect(component.filterForm.getRawValue()).toEqual({ walletId: '', operationTypeId: '', includeTypeDescendants: false, dateFrom: '', dateTo: '', search: '' });
    expect(component.activeFilterCount()).toBe(0);
  });

  it('does not reload when the URL only echoes the filters just applied', () => {
    setup({});
    const { fixture } = create();
    const component = fixture.componentInstance;

    component.filterForm.patchValue({ walletId: 'wallet-1' });
    component.applyFilters();
    httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/operations`).flush({ data: [], ...emptyPage });
    params.next(convertToParamMap({ walletId: 'wallet-1' }));

    httpMock.expectNone((r) => r.url === `${environment.apiBaseUrl}/operations`);
  });

  it('a newer filter load cancels the previous request, so a late response does not overwrite the list', () => {
    setup({});
    const { fixture } = create();
    const component = fixture.componentInstance;

    component.filterForm.patchValue({ walletId: 'wallet-1' });
    component.applyFilters();
    const first = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/operations`);
    component.resetFilters();
    const second = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/operations`);

    expect(first.cancelled).toBe(true);
    second.flush({ data: [operation('b', '2026-09-02')], ...emptyPage });
    expect(component.operations().map((item) => item.id)).toEqual(['b']);
  });

  it('a URL filter change cancels a pending «Загрузить ещё», so the old page is not appended', () => {
    setup({ walletId: 'wallet-1' });
    const { fixture } = create();
    const component = fixture.componentInstance;
    component.nextCursor.set('cursor-2');

    component.loadMore();
    const more = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/operations` && r.params.get('cursor') === 'cursor-2');
    params.next(convertToParamMap({}));
    const reload = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/operations` && !r.params.has('cursor'));

    expect(more.cancelled).toBe(true);
    reload.flush({ data: [operation('b', '2026-09-02')], ...emptyPage });
    expect(component.operations().map((item) => item.id)).toEqual(['b']);
  });

  it('?create=operation&kind=Income&walletId= opens the form with the wallet and the «Доход» segment', () => {
    setup({ create: 'operation', kind: 'Income', walletId: 'wallet-1' });
    const { fixture, navigate } = create();
    const component = fixture.componentInstance;

    expect(component.isFormOpen()).toBe(true);
    expect(component.presetKind()).toBe('Income');
    expect(component.presetWalletId()).toBe('wallet-1');
    const segment = (fixture.nativeElement as HTMLElement).querySelector('.kind-segments__item.is-active');
    expect(segment?.textContent?.trim()).toBe('Доход');
    expect(navigate).toHaveBeenCalledWith([], expect.objectContaining({ queryParams: { create: null, kind: null, date: null, draft: null } }));
  });

  it('?create=operation&kind=Expense&date= (a calendar day, #65 §3) opens the regular form on that date', () => {
    setup({ create: 'operation', kind: 'Expense', date: '2025-10-31' });
    const { fixture, navigate } = create();
    const component = fixture.componentInstance;

    expect(component.isFormOpen()).toBe(true);
    expect(component.presetDate()).toBe('2025-10-31');
    const date = (fixture.nativeElement as HTMLElement).querySelector('app-date-input');
    expect(date).toBeTruthy();
    const form = fixture.debugElement.query((el) => el.name === 'app-operation-form').componentInstance as { form: { controls: { operationDate: { value: string } } } };
    expect(form.form.controls.operationDate.value).toBe('2025-10-31');
    expect(navigate).toHaveBeenCalledWith([], expect.objectContaining({ queryParams: { create: null, kind: null, date: null, draft: null } }));
  });

  it('?create=stated-balance&walletId= opens «Указать баланс» with the wallet preset', () => {
    setup({ create: 'stated-balance', walletId: 'wallet-1' });
    const { fixture } = create();

    expect(fixture.componentInstance.isStatedBalanceFormOpen()).toBe(true);
    expect(fixture.componentInstance.presetWalletId()).toBe('wallet-1');
    // The live hint looks up the preset wallet's balance on the default date.
    httpMock.match(() => true).forEach((req) =>
      req.flush({ walletId: 'wallet-1', date: '2026-09-01', balance: { amount: '0', currencyId: 'c-usd' }, data: [], ...emptyPage }),
    );
  });

  it('a filtered list prefills a new operation with the filtered wallet', () => {
    setup({ walletId: 'wallet-1' });
    const { fixture } = create();

    fixture.componentInstance.openCreateForm();

    expect(fixture.componentInstance.presetWalletId()).toBe('wallet-1');
  });

  it('prefills a new operation with the applied wallet, not an unapplied draft of the filter', () => {
    setup({ walletId: 'wallet-1' });
    const { fixture } = create();
    const component = fixture.componentInstance;

    component.filterForm.patchValue({ walletId: 'wallet-2' });
    component.openCreateForm();

    expect(component.presetWalletId()).toBe('wallet-1');
  });

  it('«Загрузить ещё» continues the applied filters, not an unapplied draft', () => {
    setup({ walletId: 'wallet-1' });
    const { fixture } = create();
    const component = fixture.componentInstance;
    component.nextCursor.set('cursor-2');

    component.filterForm.patchValue({ walletId: 'wallet-2' });
    component.loadMore();

    const next = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/operations`);
    expect(next.request.params.get('walletId')).toBe('wallet-1');
    expect(next.request.params.get('cursor')).toBe('cursor-2');
    next.flush({ data: [], ...emptyPage });
  });

  it('marks the first row of each date so the mobile list can group rows by date', () => {
    setup({});
    const { fixture } = create([operation('a', '2026-09-01'), operation('b', '2026-09-01'), operation('c', '2026-09-02')]);
    const rows = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('tbody tr'));

    expect(rows.map((row) => row.classList.contains('is-group-start'))).toEqual([true, false, true]);
  });

  it('the row-actions dialog summarises the operation it applies to (UI v2 «Деталь»)', () => {
    setup({});
    const { fixture } = create([operation('a', '2026-09-01')]);
    fixture.componentInstance.openRowActions(operation('a', '2026-09-01'));
    fixture.detectChanges();

    const summary = (fixture.nativeElement as HTMLElement).querySelector('.operation-summary')?.textContent?.replace(/\s+/g, ' ') ?? '';
    expect(summary).toContain('2026-09-01');
    expect(summary).toContain('Продукты');
    expect(summary).toContain('Наличные USD');
    expect(summary).toContain('−10.00 USD');
    expect(summary).toContain('Учтена');
  });

  it('?create=stated-balance&walletId=&accountId= presets the account of the wallet detail row and clears it from the URL', () => {
    setup({ create: 'stated-balance', walletId: 'wallet-1', accountId: 'acc-usd' });
    const { fixture, navigate } = create();

    expect(fixture.componentInstance.isStatedBalanceFormOpen()).toBe(true);
    expect(fixture.componentInstance.presetAccountId()).toBe('acc-usd');
    expect(navigate).toHaveBeenCalledWith([], expect.objectContaining({ queryParams: { create: null, kind: null, date: null, draft: null, accountId: null } }));
    httpMock.match(() => true).forEach((req) =>
      req.flush({ walletId: 'wallet-1', date: '2026-09-01', balance: { amount: '0', currencyId: 'c-usd' }, data: [], ...emptyPage }),
    );
  });
});
