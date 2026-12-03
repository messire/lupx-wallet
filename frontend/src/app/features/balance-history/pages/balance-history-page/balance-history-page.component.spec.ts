import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Subject } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { addDays, todayIsoDate } from '@shared/ui/date-input/calendar-date';
import { BalanceHistoryComponent } from './balance-history-page.component';

const wallet = {
  id: 'wallet-1',
  name: 'Наличные',
  walletTypeId: 'wt-1',
  purposeDescription: null,
  currencyId: 'currency-1',
  initialBalance: { amount: '100.00', currencyId: 'currency-1' },
  displayCurrencyId: 'currency-1',
  balanceRatesAsOfDate: null,
  excludedAccountIds: [],
  accounts: [],
  accountingStartDate: '2026-01-01',
  currentBalance: { amount: '150.00', currencyId: 'currency-1' },
  includeInTotal: true,
  isPrimary: true,
  isArchived: false,
  displayOrder: 0,
  color: null,
  icon: null,
  createdAt: '2026-01-01T00:00:00Z',
  updatedAt: '2026-01-01T00:00:00Z',
};

const usd = (amount: string) => ({ amount, currencyId: 'currency-1' });
const freeFunds = {
  actualAmount: usd('150.00'),
  reservedAmount: usd('40.00'),
  freeAmount: usd('110.00'),
  deficitAmount: usd('0'),
  ratesAsOfDate: '2026-01-01',
  rateSource: 'Frankfurter',
  rates: [],
  excludedWallets: [],
  wallets: [
    { walletId: 'wallet-1', currencyId: 'currency-1', includeInTotal: true, isPrimary: true, balance: usd('150.00'), reserved: usd('40.00'), free: usd('110.00'), deficit: usd('0') },
  ],
};

describe('BalanceHistoryComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [BalanceHistoryComponent, HttpClientTestingModule],
      providers: [provideRouter([])],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  function createComponent() {
    const fixture = TestBed.createComponent(BalanceHistoryComponent);
    fixture.detectChanges();

    httpMock.expectOne((req) => req.url === `${environment.apiBaseUrl}/wallets`).flush({
      data: [wallet],
      pagination: { nextCursor: null, hasMore: false },
    });
    httpMock.expectOne((req) => req.url === `${environment.apiBaseUrl}/currencies`).flush({
      data: [{ id: 'currency-1', code: 'USD', name: 'US Dollar' }],
      pagination: { nextCursor: null, hasMore: false },
    });
    httpMock.expectOne((req) => req.url === `${environment.apiBaseUrl}/reporting/free-funds`).flush(freeFunds);

    fixture.detectChanges();
    return fixture;
  }

  function selectWallet(fixture: ReturnType<typeof createComponent>): void {
    const component = fixture.componentInstance;
    component.walletForm.controls.walletId.setValue('wallet-1');
    fixture.detectChanges();
  }

  it('should create and load wallets/currencies', () => {
    const fixture = createComponent();
    expect(fixture.componentInstance.wallets().length).toBe(1);
    expect(fixture.componentInstance.currencies().length).toBe(1);
  });

  it('shows a prompt to select a wallet before any wallet is chosen', () => {
    const fixture = createComponent();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.app-empty-state__title')?.textContent).toContain('Выберите кошелек');
  });

  it('shows the accounting-start-date hint (Q13) once a wallet is selected', () => {
    const fixture = createComponent();
    selectWallet(fixture);

    const compiled = fixture.nativeElement as HTMLElement;
    const hint = compiled.querySelector('.wallet-accounting-note')?.textContent ?? '';
    expect(hint).toContain('01.01.2026');
    expect(hint).toContain('считается равным 0');
  });

  it('requests balance on date and displays the result', () => {
    const fixture = createComponent();
    selectWallet(fixture);

    const component = fixture.componentInstance;
    component.balanceDateForm.controls.date.setValue('2026-06-01');
    component.showBalanceOnDate();

    const req = httpMock.expectOne(
      (r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance` && r.params.get('date') === '2026-06-01',
    );
    req.flush({ walletId: 'wallet-1', date: '2026-06-01', balance: { amount: '75.00', currencyId: 'currency-1' } });
    fixture.detectChanges();

    expect(component.balanceSnapshot()?.balance.amount).toBe('75.00');
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.balance-result')?.textContent).toContain('75.00');
  });

  it('flags a balance-on-date result that falls before the accounting start date (Q13)', () => {
    const fixture = createComponent();
    selectWallet(fixture);

    const component = fixture.componentInstance;
    component.balanceDateForm.controls.date.setValue('2025-01-01');
    component.showBalanceOnDate();

    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance`)
      .flush({ walletId: 'wallet-1', date: '2025-01-01', balance: { amount: '0', currencyId: 'currency-1' } });
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.balance-result app-badge')).not.toBeNull();
  });

  it('does not send a request when from > to and shows a validation error', () => {
    const fixture = createComponent();
    selectWallet(fixture);

    const component = fixture.componentInstance;
    component.rangeForm.setValue({ from: '2026-06-01', to: '2026-01-01' });
    component.showHistory();

    httpMock.expectNone((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history`);
    expect(component.rangeValidationError()).toContain('не может быть позже');
  });

  it('loads history for a valid range and supports load-more via cursor', () => {
    const fixture = createComponent();
    selectWallet(fixture);

    const component = fixture.componentInstance;
    component.rangeForm.setValue({ from: '2026-01-01', to: '2026-01-31' });
    component.showHistory();

    const req = httpMock.expectOne(
      (r) =>
        r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history` &&
        r.params.get('from') === '2026-01-01' &&
        r.params.get('to') === '2026-01-31',
    );
    req.flush({
      data: [{ walletId: 'wallet-1', date: '2026-01-01', balance: { amount: '10.00', currencyId: 'currency-1' } }],
      pagination: { nextCursor: 'cursor-1', hasMore: true },
    });
    fixture.detectChanges();

    expect(component.history().length).toBe(1);
    expect(component.hasMore()).toBe(true);

    component.loadMoreHistory();
    const moreReq = httpMock.expectOne(
      (r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history` && r.params.get('cursor') === 'cursor-1',
    );
    moreReq.flush({
      data: [{ walletId: 'wallet-1', date: '2026-01-02', balance: { amount: '20.00', currencyId: 'currency-1' } }],
      pagination: { nextCursor: null, hasMore: false },
    });
    fixture.detectChanges();

    expect(component.history().length).toBe(2);
    expect(component.hasMore()).toBe(false);
  });

  it('surfaces a server 400 (e.g. unexpected from > to) via problem-details', () => {
    const fixture = createComponent();
    selectWallet(fixture);

    const component = fixture.componentInstance;
    component.rangeForm.setValue({ from: '2026-01-01', to: '2026-01-31' });
    component.showHistory();

    const req = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history`);
    req.flush(
      { title: 'Bad Request', status: 400, detail: 'Диапазон дат некорректен.' },
      { status: 400, statusText: 'Bad Request' },
    );
    fixture.detectChanges();

    expect(component.historyLoadError()).toBe('Диапазон дат некорректен.');
  });

  // ADR-0003 §6: a stated balance only changes the numbers the server returns (the correction amount is part
  // of the daily balance); the screen shows them as they are, with no extra marking of such dates.
  it('shows the stated-balance day as an ordinary row with the exact balance and no extra badge', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;
    component.rangeForm.setValue({ from: '2026-09-09', to: '2026-09-11' });
    component.showHistory();

    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history`)
      .flush({
        data: [
          { walletId: 'wallet-1', date: '2026-09-09', balance: { amount: '300.00', currencyId: 'currency-1' } },
          { walletId: 'wallet-1', date: '2026-09-10', balance: { amount: '350.00', currencyId: 'currency-1' } },
          { walletId: 'wallet-1', date: '2026-09-11', balance: { amount: '-50.00', currencyId: 'currency-1' } },
        ],
        pagination: { nextCursor: null, hasMore: false },
      });
    fixture.detectChanges();

    const rows = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('.history-table tbody tr'));
    expect(rows.map((row) => row.querySelectorAll('td')[1].textContent?.trim())).toEqual(['300.00 USD', '350.00 USD', '-50.00 USD']);
    expect(rows.every((row) => row.querySelector('app-badge') === null)).toBe(true);
  });

  it('shows the balance on a stated-balance date as returned by the server', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;
    component.balanceDateForm.controls.date.setValue('2026-09-10');
    component.showBalanceOnDate();

    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance` && r.params.get('date') === '2026-09-10')
      .flush({ walletId: 'wallet-1', date: '2026-09-10', balance: { amount: '350.00', currencyId: 'currency-1' } });
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).querySelector('.balance-result')?.textContent).toContain('350.00');
    expect((fixture.nativeElement as HTMLElement).querySelector('.balance-result app-badge')).toBeNull();
  });

  it('resets results when the selected wallet changes', () => {
    const fixture = createComponent();
    selectWallet(fixture);

    const component = fixture.componentInstance;
    component.rangeForm.setValue({ from: '2026-01-01', to: '2026-01-31' });
    component.showHistory();

    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history`)
      .flush({
        data: [{ walletId: 'wallet-1', date: '2026-01-01', balance: { amount: '10.00', currencyId: 'currency-1' } }],
        pagination: { nextCursor: null, hasMore: false },
      });
    fixture.detectChanges();
    expect(component.history().length).toBe(1);

    component.walletForm.controls.walletId.setValue('');
    fixture.detectChanges();

    expect(component.history().length).toBe(0);
    expect(component.selectedWallet()).toBeNull();
  });

  // The public showBalanceOnDate()/showHistory() re-entrancy guard (`if (...
  // this.balanceLoading()) return;`) already blocks a *second click of the same
  // button* while a request is in flight, so that particular path can never race
  // in practice. The tests below instead exercise the underlying `Subject` +
  // `switchMap` pipeline directly (bypassing the guard via the private trigger
  // subjects) to prove the race-protection mechanism itself: a superseded
  // in-flight request is unsubscribed (and so can never deliver a "late" response)
  // as soon as a newer request for the same scenario is issued — e.g. via wallet
  // change (B7) racing with an already-submitted query, which the guard cannot
  // prevent since it resets `*Loading` back to `false`.
  it('cancels a superseded balance-on-date request as soon as a newer one is issued (race protection, B6)', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const trigger = (fixture.componentInstance as unknown as { balanceDateTrigger$: Subject<unknown> }).balanceDateTrigger$;

    trigger.next({ walletId: 'wallet-1', date: '2026-01-01' });
    const firstReq = httpMock.expectOne(
      (r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance` && r.params.get('date') === '2026-01-01',
    );

    trigger.next({ walletId: 'wallet-1', date: '2026-02-01' });
    const secondReq = httpMock.expectOne(
      (r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance` && r.params.get('date') === '2026-02-01',
    );

    // The superseded request is cancelled (its subscription torn down by switchMap)
    // — it can no longer deliver a late response that would overwrite the newer one.
    expect(firstReq.cancelled).toBe(true);

    secondReq.flush({ walletId: 'wallet-1', date: '2026-02-01', balance: { amount: '20.00', currencyId: 'currency-1' } });
    fixture.detectChanges();
    expect(fixture.componentInstance.balanceSnapshot()?.date).toBe('2026-02-01');
  });

  it('cancels a superseded history request as soon as a newer one is issued (race protection, B6)', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const trigger = (fixture.componentInstance as unknown as { historyTrigger$: Subject<unknown> }).historyTrigger$;

    trigger.next({ walletId: 'wallet-1', from: '2026-01-01', to: '2026-01-10', mode: 'replace' });
    const firstReq = httpMock.expectOne(
      (r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history` && r.params.get('to') === '2026-01-10',
    );

    trigger.next({ walletId: 'wallet-1', from: '2026-02-01', to: '2026-02-10', mode: 'replace' });
    const secondReq = httpMock.expectOne(
      (r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history` && r.params.get('to') === '2026-02-10',
    );

    expect(firstReq.cancelled).toBe(true);

    secondReq.flush({
      data: [{ walletId: 'wallet-1', date: '2026-02-01', balance: { amount: '20.00', currencyId: 'currency-1' } }],
      pagination: { nextCursor: null, hasMore: false },
    });
    fixture.detectChanges();
    expect(fixture.componentInstance.history().map((snapshot) => snapshot.date)).toEqual(['2026-02-01']);
  });

  it('cancels an in-flight balance-on-date request when the wallet changes (B7)', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;

    component.balanceDateForm.controls.date.setValue('2026-01-01');
    component.showBalanceOnDate();
    const req = httpMock.expectOne(
      (r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance` && r.params.get('date') === '2026-01-01',
    );

    component.walletForm.controls.walletId.setValue('');
    fixture.detectChanges();

    // switchMap unsubscribes the in-flight request as soon as the wallet changes
    // (resetResults() pushes a cancelling `null` through the same trigger subject)
    // — it is aborted and can no longer deliver a late response for a wallet that
    // is no longer selected.
    expect(req.cancelled).toBe(true);
    expect(component.balanceSnapshot()).toBeNull();
  });

  it('cancels an in-flight history request when the wallet changes (B7)', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;

    component.rangeForm.setValue({ from: '2026-01-01', to: '2026-01-31' });
    component.showHistory();
    const req = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history`);

    component.walletForm.controls.walletId.setValue('');
    fixture.detectChanges();

    expect(req.cancelled).toBe(true);
    expect(component.history().length).toBe(0);
  });

  // Plan B5: the caption of an already-shown result must reflect the request
  // that produced it, not the current (possibly-since-edited) form value. The
  // component achieves this by rendering the caption from the response itself
  // (`snapshot.date`, a signal set once per response) rather than re-reading
  // the form — so it is stable by construction once a response has landed,
  // independent of the race-protection tests above.
  it('keeps the balance-on-date caption tied to the request that produced it, even after the date field is edited afterward', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;

    component.balanceDateForm.controls.date.setValue('2026-06-01');
    component.showBalanceOnDate();
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance` && r.params.get('date') === '2026-06-01')
      .flush({ walletId: 'wallet-1', date: '2026-06-01', balance: { amount: '75.00', currencyId: 'currency-1' } });
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.balance-result')?.textContent).toContain('01.06.2026');

    // Edit the date field after the response landed — no new request is sent
    // (showBalanceOnDate() was not called again), so the caption of the
    // already-shown result must not change.
    component.balanceDateForm.controls.date.setValue('2026-07-15');
    fixture.detectChanges();

    expect(component.balanceSnapshot()?.date).toBe('2026-06-01');
    expect(compiled.querySelector('.balance-result')?.textContent).toContain('01.06.2026');
    expect(compiled.querySelector('.balance-result')?.textContent).not.toContain('15.07.2026');
    httpMock.expectNone((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance` && r.params.get('date') === '2026-07-15');
  });

  it('keeps the applied history period caption (appliedRangeFrom/To) stable after the range fields are edited afterward', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;

    component.rangeForm.setValue({ from: '2026-01-01', to: '2026-01-31' });
    component.showHistory();
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history`)
      .flush({ data: [], pagination: { nextCursor: null, hasMore: false } });
    fixture.detectChanges();

    expect(component.appliedRangeFrom()).toBe('2026-01-01');
    expect(component.appliedRangeTo()).toBe('2026-01-31');

    // Editing the range fields after the response must not retroactively change
    // the caption of the period that was actually applied — only a fresh
    // "Показать историю" submission may do that.
    component.rangeForm.setValue({ from: '2026-03-01', to: '2026-03-31' });
    fixture.detectChanges();

    expect(component.appliedRangeFrom()).toBe('2026-01-01');
    expect(component.appliedRangeTo()).toBe('2026-01-31');
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.history-period')?.textContent).toContain('01.01.2026');
    expect(compiled.querySelector('.history-period')?.textContent).not.toContain('01.03.2026');
  });

  // Plan B4: an unknown balance must render as "—", never as a fabricated 0 or
  // an empty string, across all three states where no real result is available.
  it('shows "—" before the first balance-on-date request', () => {
    const fixture = createComponent();
    selectWallet(fixture);

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.balance')?.textContent?.trim()).toBe('—');
  });

  it('does not render any balance value (in particular no fabricated 0) while a balance-on-date request is loading', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;

    component.balanceDateForm.controls.date.setValue('2026-06-01');
    component.showBalanceOnDate();
    fixture.detectChanges();

    // While loading, the template swaps the `.balance` paragraph for a loading
    // skeleton (see balance-history-page.component.html) — no numeric value,
    // fabricated or otherwise, is rendered at all during this state.
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.balance')).toBeNull();
    expect(compiled.querySelector('app-skeleton')).not.toBeNull();

    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance`)
      .flush({ walletId: 'wallet-1', date: '2026-06-01', balance: { amount: '10.00', currencyId: 'currency-1' } });
  });

  it('shows "—" (not 0 and not a stale value) when a balance-on-date request fails with a server error', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;

    component.balanceDateForm.controls.date.setValue('2026-06-01');
    component.showBalanceOnDate();
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance`)
      .flush({ title: 'Server error', status: 500, detail: 'Внутренняя ошибка сервера.' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();

    expect(component.balanceSnapshot()).toBeNull();
    const compiled = fixture.nativeElement as HTMLElement;
    const balanceText = compiled.querySelector('.balance')?.textContent?.trim();
    expect(balanceText).toBe('—');
    expect(balanceText).not.toContain('0');
  });

  // Plan B4 (client side of the rule): the client must never invent a 0 itself —
  // a 0 balance can only ever come from an actual API response.
  it('never substitutes a client-side 0 for a missing result — the "unknown" state stays "—" through an initial load and a failed request', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;
    const compiled = fixture.nativeElement as HTMLElement;

    expect(component.balanceSnapshot()).toBeNull();
    expect(compiled.querySelector('.balance')?.textContent?.trim()).toBe('—');

    component.balanceDateForm.controls.date.setValue('2025-01-01');
    component.showBalanceOnDate();
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance`)
      .flush({ title: 'Server error', status: 500, detail: 'Ошибка сервера.' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();

    expect(component.balanceSnapshot()).toBeNull();
    expect(compiled.querySelector('.balance')?.textContent?.trim()).toBe('—');
  });

  it('renders a real 0 balance returned by the API as an actual value, not as the "—" unknown placeholder', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;

    component.balanceDateForm.controls.date.setValue('2025-01-01');
    component.showBalanceOnDate();
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance`)
      .flush({ walletId: 'wallet-1', date: '2025-01-01', balance: { amount: '0', currencyId: 'currency-1' } });
    fixture.detectChanges();

    expect(component.balanceSnapshot()?.balance.amount).toBe('0');
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.balance')?.textContent?.trim()).not.toBe('—');
  });

  it('requires both dates for the history range — a single filled date shows a validation error without calling the API', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;

    component.rangeForm.setValue({ from: '2026-01-01', to: '' });
    component.showHistory();

    httpMock.expectNone((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history`);
    expect(component.rangeValidationError()).toContain('Укажите обе даты');
  });

  it('clears both form dates (balance-on-date and history range), not just the results, when the wallet changes (B7)', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;

    component.balanceDateForm.controls.date.setValue('2026-06-01');
    component.rangeForm.setValue({ from: '2026-01-01', to: '2026-01-31' });
    fixture.detectChanges();
    expect(component.balanceDateForm.controls.date.value).toBe('2026-06-01');
    expect(component.rangeForm.controls.from.value).toBe('2026-01-01');
    expect(component.rangeForm.controls.to.value).toBe('2026-01-31');

    component.walletForm.controls.walletId.setValue('');
    fixture.detectChanges();

    expect(component.balanceDateForm.controls.date.value).toBe('');
    expect(component.rangeForm.controls.from.value).toBe('');
    expect(component.rangeForm.controls.to.value).toBe('');
  });

  // MINOR-4 (code review of plan B5): a stale error from a failed "Load more"
  // attempt must not remain visible once the retried page has loaded successfully.
  it('clears a "Load more" error once the retried page loads successfully', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;

    component.rangeForm.setValue({ from: '2026-01-01', to: '2026-01-31' });
    component.showHistory();
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history`)
      .flush({
        data: [{ walletId: 'wallet-1', date: '2026-01-01', balance: { amount: '10.00', currencyId: 'currency-1' } }],
        pagination: { nextCursor: 'cursor-1', hasMore: true },
      });
    fixture.detectChanges();

    component.loadMoreHistory();
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history` && r.params.get('cursor') === 'cursor-1')
      .flush({ title: 'Server error', status: 500, detail: 'Ошибка сервера.' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(component.historyLoadError()).toBeTruthy();

    component.loadMoreHistory();
    fixture.detectChanges();
    expect(component.historyLoadError()).toBeNull();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('app-error-state')).toBeNull();

    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history` && r.params.get('cursor') === 'cursor-1')
      .flush({
        data: [{ walletId: 'wallet-1', date: '2026-01-02', balance: { amount: '20.00', currencyId: 'currency-1' } }],
        pagination: { nextCursor: null, hasMore: false },
      });
    fixture.detectChanges();

    expect(component.historyLoadError()).toBeNull();
    expect(component.history().length).toBe(2);
  });

  // MINOR-5.1: "Повторить" must replay the request that actually failed, not
  // whatever the form currently holds — otherwise editing a field after a
  // failure but before clicking retry silently sends different parameters
  // than the ones the user was shown an error for.
  it('retries a failed balance-on-date request with its original parameters, not a since-edited form value', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;

    component.balanceDateForm.controls.date.setValue('2026-06-01');
    component.showBalanceOnDate();
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance` && r.params.get('date') === '2026-06-01')
      .flush({ title: 'Server error', status: 500, detail: 'Ошибка сервера.' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(component.balanceError()).toBeTruthy();

    // Field is edited after the failure but before "Повторить" is clicked.
    component.balanceDateForm.controls.date.setValue('2026-07-15');
    fixture.detectChanges();

    component.retryBalanceOnDate();
    httpMock.expectNone((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance` && r.params.get('date') === '2026-07-15');
    const retryReq = httpMock.expectOne(
      (r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance` && r.params.get('date') === '2026-06-01',
    );
    retryReq.flush({ walletId: 'wallet-1', date: '2026-06-01', balance: { amount: '75.00', currencyId: 'currency-1' } });
    fixture.detectChanges();

    expect(component.balanceSnapshot()?.date).toBe('2026-06-01');
  });

  it('retries a failed history request with its original range, not a since-edited form value', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;

    component.rangeForm.setValue({ from: '2026-01-01', to: '2026-01-31' });
    component.showHistory();
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history`)
      .flush({ title: 'Server error', status: 500, detail: 'Ошибка сервера.' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(component.historyLoadError()).toBeTruthy();

    // Range is edited after the failure but before "Повторить" is clicked.
    component.rangeForm.setValue({ from: '2026-03-01', to: '2026-03-31' });
    fixture.detectChanges();

    component.retryHistory();
    httpMock.expectNone((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history` && r.params.get('from') === '2026-03-01');
    const retryReq = httpMock.expectOne(
      (r) =>
        r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history` &&
        r.params.get('from') === '2026-01-01' &&
        r.params.get('to') === '2026-01-31',
    );
    retryReq.flush({
      data: [{ walletId: 'wallet-1', date: '2026-01-01', balance: { amount: '10.00', currencyId: 'currency-1' } }],
      pagination: { nextCursor: null, hasMore: false },
    });
    fixture.detectChanges();

    expect(component.history().length).toBe(1);
  });

  // MINOR-5.2: while a new balance-on-date request is loading, the caption must
  // not display the date of a previous (unrelated) result — that would be read
  // as describing the value currently loading.
  it('does not show the previous result\'s date as a caption while a new balance-on-date request is loading', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;

    component.balanceDateForm.controls.date.setValue('2026-06-01');
    component.showBalanceOnDate();
    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance` && r.params.get('date') === '2026-06-01')
      .flush({ walletId: 'wallet-1', date: '2026-06-01', balance: { amount: '75.00', currencyId: 'currency-1' } });
    fixture.detectChanges();

    component.balanceDateForm.controls.date.setValue('2026-07-15');
    component.showBalanceOnDate();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.balance-result')?.textContent).not.toContain('01.06.2026');

    httpMock
      .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance` && r.params.get('date') === '2026-07-15')
      .flush({ walletId: 'wallet-1', date: '2026-07-15', balance: { amount: '90.00', currencyId: 'currency-1' } });
  });

  it('shows the current fact / reserve / free split of the selected wallet from the free-funds report', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const text = ((fixture.nativeElement as HTMLElement).textContent ?? '').replace(/\s+/g, ' ');
    expect(text).toMatch(/Фактический баланс\s*150\.00 USD/);
    expect(text).toMatch(/Резерв в фондах\s*40\.00 USD/);
    expect(text).toMatch(/Свободно\s*110\.00 USD/);
  });

  it('a quick period requests the last N days including today with one large page and draws the actual-balance chart', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    const component = fixture.componentInstance;
    component.applyPreset(30);

    const today = todayIsoDate();
    const req = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history`);
    expect(req.request.params.get('to')).toBe(today);
    expect(req.request.params.get('from')).toBe(addDays(today, -29));
    expect(req.request.params.get('limit')).toBe('100');
    req.flush({
      data: [
        { walletId: 'wallet-1', date: addDays(today, -1), balance: { amount: '120.00', currencyId: 'currency-1' } },
        { walletId: 'wallet-1', date: today, balance: { amount: '150.00', currencyId: 'currency-1' } },
      ],
      pagination: { nextCursor: null, hasMore: false },
    });
    fixture.detectChanges();

    expect(component.activePreset()).toBe(30);
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('app-balance-chart svg')?.getAttribute('aria-label')).toContain('Фактический баланс');
    expect(element.querySelector('.history-period')?.textContent).toContain('последние 30 дней');
  });

  it('says the history is partial when more pages remain', () => {
    const fixture = createComponent();
    selectWallet(fixture);
    fixture.componentInstance.applyPreset(90);
    httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history`).flush({
      data: [{ walletId: 'wallet-1', date: '2026-01-01', balance: { amount: '1.00', currencyId: 'currency-1' } }],
      pagination: { nextCursor: 'c-2', hasMore: true },
    });
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).querySelector('.history-partial')?.textContent).toContain('загруженная часть периода');
  });

  describe('several accounts (ADR-0012 К5)', () => {
    const account = (id: string, currencyId: string, extra: Partial<{ isArchived: boolean; accountingStartDate: string }> = {}) => ({
      id,
      walletId: 'wallet-1',
      currencyId,
      initialBalance: { amount: '0', currencyId },
      currentBalance: { amount: '10.00', currencyId },
      accountingStartDate: extra.accountingStartDate ?? '2026-01-01',
      hasHistory: true,
      isArchived: extra.isArchived ?? false,
      createdAt: '',
    });
    const multiWallet = {
      ...wallet,
      balanceRatesAsOfDate: '2026-05-31',
      excludedAccountIds: ['acc-eur'],
      accounts: [account('acc-eur', 'currency-2', { isArchived: true }), account('acc-usd', 'currency-1'), account('acc-gel', 'currency-3', { accountingStartDate: '2026-03-01' })],
    };

    function createMulti(shown: typeof multiWallet = multiWallet) {
      const fixture = TestBed.createComponent(BalanceHistoryComponent);
      fixture.detectChanges();
      httpMock.expectOne((req) => req.url === `${environment.apiBaseUrl}/wallets`).flush({ data: [shown], pagination: { nextCursor: null, hasMore: false } });
      httpMock.expectOne((req) => req.url === `${environment.apiBaseUrl}/currencies`).flush({
        data: [
          { id: 'currency-1', code: 'USD', name: 'US Dollar' },
          { id: 'currency-2', code: 'EUR', name: 'Euro' },
          { id: 'currency-3', code: 'GEL', name: 'Lari' },
        ],
        pagination: { nextCursor: null, hasMore: false },
      });
      httpMock.expectOne((req) => req.url === `${environment.apiBaseUrl}/reporting/free-funds`).flush(freeFunds);
      fixture.componentInstance.walletForm.controls.walletId.setValue('wallet-1');
      fixture.detectChanges();
      return fixture;
    }

    it('lists active accounts first, archived ones last, and names the accounts left out for a missing rate', () => {
      const fixture = createMulti();
      const component = fixture.componentInstance;

      expect(component.accounts().map((a) => a.id)).toEqual(['acc-usd', 'acc-gel', 'acc-eur']);
      expect(component.accountLabel(component.accounts()[2])).toBe('Счёт EUR (архив)');
      expect(component.excludedAccountCodes()).toEqual(['EUR']);
      expect((fixture.nativeElement as HTMLElement).textContent).toContain('Без курса не учтены: EUR');
    });

    it('the whole wallet starts at the earliest accounting date of its accounts (UC-20, R9)', () => {
      const fixture = createMulti({
        ...multiWallet,
        accounts: [...multiWallet.accounts, account('acc-try', 'currency-1', { accountingStartDate: '2025-11-01' })],
      });
      const component = fixture.componentInstance;

      expect(component.accountingStartDate()).toBe('2025-11-01');
      expect(component.isBeforeAccountingStart('2025-12-01')).toBe(false);
      expect(component.isBeforeAccountingStart('2025-10-31')).toBe(true);
      expect((fixture.nativeElement as HTMLElement).querySelector('.wallet-accounting-note')?.textContent).toContain('01.11.2025');
    });

    it('one account: balance and history are requested with accountId in the account currency', () => {
      const fixture = createMulti();
      const component = fixture.componentInstance;
      component.accountForm.controls.accountId.setValue('acc-gel');
      fixture.detectChanges();

      expect(component.viewCurrencyId()).toBe('currency-3');
      expect(component.isBeforeAccountingStart('2026-02-15')).toBe(true);

      component.balanceDateForm.controls.date.setValue('2026-06-01');
      component.showBalanceOnDate();
      const balance = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance`);
      expect(balance.request.params.get('accountId')).toBe('acc-gel');
      balance.flush({ walletId: 'wallet-1', accountId: 'acc-gel', date: '2026-06-01', balance: { amount: '5.00', currencyId: 'currency-3' } });

      component.applyPreset(30);
      const history = httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance-history`);
      expect(history.request.params.get('accountId')).toBe('acc-gel');
      history.flush({ data: [], pagination: { nextCursor: null, hasMore: false } });
      httpMock.expectNone((r) => r.url.endsWith('/display-balance-history'));
    });

    it('switching the account resets the results; «Весь кошелёк» goes back to the display-currency history', () => {
      const fixture = createMulti();
      const component = fixture.componentInstance;
      component.balanceDateForm.controls.date.setValue('2026-06-01');
      component.showBalanceOnDate();
      httpMock
        .expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/balance`)
        .flush({ walletId: 'wallet-1', accountId: null, date: '2026-06-01', balance: { amount: '75.00', currencyId: 'currency-1' }, ratesAsOfDate: '2026-05-31', excludedAccountIds: ['acc-eur'] });
      fixture.detectChanges();
      const text = (fixture.nativeElement as HTMLElement).querySelector('.balance-result')?.textContent ?? '';
      expect(text).toContain('Без курса на эту дату не учтены: EUR');

      component.accountForm.controls.accountId.setValue('acc-usd');
      expect(component.balanceSnapshot()).toBeNull();
      component.accountForm.controls.accountId.setValue('');
      component.applyPreset(7);
      httpMock.expectOne((r) => r.url === `${environment.apiBaseUrl}/wallets/wallet-1/display-balance-history`).flush({
        walletId: 'wallet-1',
        displayCurrencyId: 'currency-1',
        data: [{ date: '2026-06-01', balance: { amount: '75.00', currencyId: 'currency-1' }, ratesAsOfDate: '2026-05-31', excludedAccountIds: [] }],
        pagination: { nextCursor: null, hasMore: false },
      });
      expect(component.history()[0]).toEqual(expect.objectContaining({ walletId: 'wallet-1', accountId: null, date: '2026-06-01' }));
    });
  });
});
