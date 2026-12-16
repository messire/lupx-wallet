import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { Transfer } from '../../../../data-access/transfers/transfers-api.models';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { TransfersComponent } from './transfers-page.component';

const emptyPage = { pagination: { nextCursor: null, hasMore: false } };

const transfer = (id: string, transferDate: string): Transfer => ({
  id,
  sourceWalletId: 'w-1',
  targetWalletId: 'w-2',
  sourceAccountId: 'w-1',
  targetAccountId: 'w-2',
  amount: { amount: '5.00', currencyId: 'c-usd' },
  targetAmount: { amount: '5.00', currencyId: 'c-usd' },
  rate: '1',
  isManualRate: false,
  fee: null,
  transferAmount: { amount: '5.00', currencyId: 'c-usd' },
  conversionRate: '1',
  transferDate,
  createdAt: '',
  isDeleted: false,
  deletedAt: null,
});

/** UI v2 (docs/design/v2/03 §3.2): the wallet filter in the URL and the «Перевод» prefill from a wallet. */
describe('TransfersComponent — URL state and prefill', () => {
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;

  function create(query: Record<string, string>, transfers: Transfer[] = []) {
    const params = new BehaviorSubject(convertToParamMap(query));
    TestBed.configureTestingModule({
      imports: [TransfersComponent, HttpClientTestingModule],
      providers: [
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { queryParamMap: params.asObservable(), snapshot: { queryParamMap: params.value } } },
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const fixture = TestBed.createComponent(TransfersComponent);
    fixture.detectChanges();
    httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets`).flush({ data: [], ...emptyPage });
    httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/currencies`).flush({ data: [], ...emptyPage });
    const list = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/transfers`);
    const walletParam = list.request.params.get('walletId');
    list.flush({ data: transfers, ...emptyPage });
    fixture.detectChanges();
    return { fixture, navigate, walletParam, params };
  }

  // Restored after all tests: TestBed tears the component (and its open <dialog>) down after each test.
  beforeAll(() => {
    restoreDialog = stubNativeDialog();
  });

  afterAll(() => restoreDialog());

  afterEach(() => {
    httpMock.verify();
  });

  it('applies ?walletId= to the first request', () => {
    const { walletParam, fixture } = create({ walletId: 'w-1' });
    expect(walletParam).toBe('w-1');
    expect(fixture.componentInstance.hasActiveFilters()).toBe(true);
  });

  it('re-applies the wallet filter when the URL changes on the same page (sidebar link without parameters)', () => {
    const { fixture, params } = create({ walletId: 'w-1' });

    params.next(convertToParamMap({}));

    const reload = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/transfers`);
    expect(reload.request.params.get('walletId')).toBeNull();
    reload.flush({ data: [], ...emptyPage });
    expect(fixture.componentInstance.filterForm.getRawValue().walletId).toBe('');
    expect(fixture.componentInstance.hasActiveFilters()).toBe(false);
  });

  it('does not reload when the URL only echoes the filter just applied', () => {
    const { fixture, params } = create({});
    fixture.componentInstance.filterForm.patchValue({ walletId: 'w-2' });
    fixture.componentInstance.applyFilters();
    httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/transfers`).flush({ data: [], ...emptyPage });

    params.next(convertToParamMap({ walletId: 'w-2' }));

    httpMock.expectNone((r) => r.url === `${environment.apiBaseUrl}/transfers`);
  });

  it('a URL filter change cancels a pending «Загрузить ещё», so the old page is not appended', () => {
    const { fixture, params } = create({ walletId: 'w-1' });
    const component = fixture.componentInstance;
    component.nextCursor.set('cursor-2');

    component.loadMore();
    const more = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/transfers` && r.params.get('cursor') === 'cursor-2');
    params.next(convertToParamMap({}));
    const reload = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/transfers` && !r.params.has('cursor'));

    expect(more.cancelled).toBe(true);
    reload.flush({ data: [transfer('b', '2026-09-02')], ...emptyPage });
    expect(component.transfers().map((item) => item.id)).toEqual(['b']);
  });

  it('writes the applied wallet filter into the URL', () => {
    const { fixture, navigate } = create({});
    fixture.componentInstance.filterForm.patchValue({ walletId: 'w-2' });
    fixture.componentInstance.applyFilters();
    httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/transfers`).flush({ data: [], ...emptyPage });

    expect(navigate).toHaveBeenLastCalledWith([], expect.objectContaining({ queryParams: { walletId: 'w-2' }, replaceUrl: true }));
  });

  it('?create=transfer&sourceWalletId= opens the form with the source preset and cleans the URL', () => {
    const { fixture, navigate } = create({ create: 'transfer', sourceWalletId: 'w-1' });

    expect(fixture.componentInstance.isFormOpen()).toBe(true);
    expect(fixture.componentInstance.presetSourceWalletId()).toBe('w-1');
    expect(navigate).toHaveBeenCalledWith([], expect.objectContaining({ queryParams: { create: null, sourceWalletId: null } }));
  });

  it('prefills the source with the applied wallet filter, not an unapplied draft', () => {
    const { fixture } = create({ walletId: 'w-1' });
    fixture.componentInstance.filterForm.patchValue({ walletId: 'w-2' });
    fixture.componentInstance.openCreateForm();

    expect(fixture.componentInstance.presetSourceWalletId()).toBe('w-1');
  });

  it('marks the first row of each date for the mobile grouping', () => {
    const { fixture } = create({}, [transfer('a', '2026-09-01'), transfer('b', '2026-09-03'), transfer('c', '2026-09-03')]);
    const rows = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('tbody tr'));
    expect(rows.map((row) => row.classList.contains('is-group-start'))).toEqual([true, true, false]);
  });
});
