import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { environment } from '../../../../../environments/environment';
import { Fund } from '../../../../data-access/funds/funds-api.models';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { MotionEvent, MotionEventsService } from '../../../../core/motion/motion-events.service';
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
    ratesAsOfDate: null,
    missingRateCurrencyIds: [],
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-01-01T00:00:00Z',
    covered: money('250.50'),
    targetDate: null,
    priority: 0,
    strategy: 'Manual',
    contribution: null,
    nextContribution: null,
    scheduleDeficit: null,
    ...overrides,
  };
}

/** The account of a migrated single-account wallet: its id is the wallet's (ADR-0013 §2). */
const walletAccount = (walletId: string, currencyId: string) => ({
  id: walletId,
  walletId,
  currencyId,
  initialBalance: { amount: '0', currencyId },
  currentBalance: { amount: '0', currencyId },
  accountingStartDate: '2026-01-01',
  hasHistory: false,
  isArchived: false,
  createdAt: '',
});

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
      .match((req) => /\/(currencies|wallets|loans|operation-types|operation-types\/tree|operation-behavior-kinds)$/.test(req.url))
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

  it('shows reserve and what is still to reserve, «покрыто N%», spent and the server «Осталось до цели», and the coverage deficit', () => {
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
    expect(text).toContain('Отложено');
    expect(text).toContain('ещё отложить');
    expect(text).toContain('749.50');
    expect(text).toContain('Осталось до цели');
    expect(text).toContain('777');
    expect(text).not.toContain('900');
    expect(text).toContain('Потрачено');
    expect(text).not.toContain('Достигнут');
    expect(text).toContain('Дефицит обеспечения');
    expect(text.replace(/\s+/g, ' ')).toContain('покрыто 35%');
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
          { operationId: 'op-1', walletId: 'w-1', accountId: 'w-1', amount: money('100.00'), manualRate: null, convertedAmount: money('100.00'), spendingDate: '2026-11-01', isCounted: true },
          { operationId: 'op-2', walletId: 'w-1', accountId: 'w-1', amount: money('40.00'), manualRate: null, convertedAmount: money('40.00'), spendingDate: '2026-11-02', isCounted: false },
        ],
      }),
    );
    fixture.detectChanges();
    expect(fixture.componentInstance.detailsFund()?.id).toBe('f-9');
    const rows = [...document.querySelectorAll('[aria-label="История расходов в счёт фонда"] tbody tr')];
    expect(rows).toHaveLength(2);
    expect(rows[0].classList.contains('is-deleted')).toBe(false);
    expect(rows[1].classList.contains('is-deleted')).toBe(true);
    expect(rows[1].textContent).toContain('Не учитывается');
    expect(rows[1].querySelector('td[title]')?.getAttribute('title')).toContain('операция удалена или больше не расход');
  });

  it('hides spent and «Осталось до цели» on the card until something was spent', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([fund({})]));
    fixture.detectChanges();
    const text: string = fixture.nativeElement.querySelector('.fund-card').textContent;
    expect(text).not.toContain('Потрачено');
    expect(text).not.toContain('Осталось до цели');
    expect(text).toContain('Отложено');
  });

  it('offers «Внести платёж по кредиту» instead of «Расход» for a fund linked to a loan', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([fund({ linkedLoanId: 'l-1' })]));
    fixture.detectChanges();
    const component = fixture.componentInstance;
    const current = component.funds()[0];
    expect(component.canSpend(current)).toBe(false);
    expect(component.loanPaymentTarget(current)).toEqual({ path: '/obligations/loans', query: { loanId: 'l-1', action: 'pay' } });
    const card: HTMLElement = fixture.nativeElement.querySelector('.fund-card');
    expect(card.querySelector('[aria-label="Расход в счёт фонда: Отпуск"]')).toBeNull();
    const link = [...card.querySelectorAll('a')].find((a) => a.textContent?.includes('Внести платёж по кредиту'));
    expect(link?.getAttribute('href')).toBe('/obligations/loans?loanId=l-1&action=pay');
    expect(component.loanPaymentTarget(fund({ linkedLoanId: 'l-1', status: 'Closed' }))).toBeNull();
  });

  it('hides «Зарезервировать» when the goal is covered (toReserve = 0)', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([fund({ reserved: money('1000.00'), toReserve: money('0'), progress: '1' })]));
    fixture.detectChanges();
    const component = fixture.componentInstance;
    expect(component.canReserve(component.funds()[0])).toBe(false);
    expect(fixture.nativeElement.querySelector('[aria-label="Зарезервировать в фонде: Отпуск"]')).toBeNull();
  });

  it('explains a not-found fund opened from an old debt link (the debt was merged into another fund)', () => {
    const fixture = setup({ fundId: 'd-1', from: 'debt' });
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([]));
    httpMock.expectOne(`${api}/funds/d-1`).flush({ status: 404, detail: 'Фонд не найден.' }, { status: 404, statusText: 'Not Found' });
    expect(fixture.componentInstance.actionError()).toBe('Долг перенесён в фонды — найдите его в списке фондов по названию.');
  });

  it('passes every wallet with its accounts and the fund reserve on it (in the fund currency) to the expense form', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([]));
    const component = fixture.componentInstance;
    component.wallets.set([
      { id: 'w-1', name: 'Карта', currencyId: 'c-rub', isArchived: false, accountingStartDate: '2026-01-01', accounts: [walletAccount('w-1', 'c-rub')] },
      { id: 'w-2', name: 'Вклад', currencyId: 'c-usd', isArchived: false, accountingStartDate: '2026-01-01', accounts: [walletAccount('w-2', 'c-usd')] },
      { id: 'w-3', name: 'Старый', currencyId: 'c-rub', isArchived: true, accountingStartDate: '2026-01-01', accounts: [walletAccount('w-3', 'c-rub')] },
    ] as never);
    component.spendingFund.set(
      fund({
        allocations: [
          { walletId: 'w-2', accountId: 'w-2', amount: { amount: '2', currencyId: 'c-usd' }, convertedAmount: money('180.00'), deficit: { amount: '0', currencyId: 'c-usd' } },
          { walletId: 'w-2', accountId: 'acc-w2-rub', amount: money('20.00'), convertedAmount: money('20.00'), deficit: money('0') },
        ],
      }),
    );
    expect(component.spendingWallets().map((wallet) => [wallet.id, wallet.reserved, wallet.accounts.map((account) => account.currencyId)])).toEqual([
      ['w-1', '0', ['c-rub']],
      ['w-2', '200.00', ['c-usd']],
    ]);
  });

  it('offers every not archived account of any currency for a reserve, with its free funds (ADR-0012 М3)', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([]));
    const component = fixture.componentInstance;
    component.currencies.set([
      { id: 'c-rub', code: 'RUB', name: 'Рубль' },
      { id: 'c-usd', code: 'USD', name: 'Доллар' },
    ]);
    const account = (id: string, currencyId: string, isArchived = false) => ({
      id,
      walletId: 'w-1',
      currencyId,
      initialBalance: { amount: '0', currencyId },
      currentBalance: { amount: '100', currencyId },
      accountingStartDate: '2026-01-01',
      hasHistory: false,
      isArchived,
      createdAt: '',
    });
    component.wallets.set([
      { id: 'w-1', name: 'Карта', currencyId: 'c-rub', isArchived: false, accounts: [account('acc-rub', 'c-rub'), account('acc-usd', 'c-usd'), account('acc-old', 'c-usd', true)] },
    ] as never);
    component.reservations.set([
      {
        walletId: 'w-1',
        currencyId: 'c-rub',
        balance: money('0'),
        reserved: money('0'),
        free: money('0'),
        deficit: money('0'),
        ratesAsOfDate: null,
        excludedAccountIds: [],
        accounts: [{ accountId: 'acc-usd', currencyId: 'c-usd', isArchived: false, balance: { amount: '100', currencyId: 'c-usd' }, reserved: { amount: '30', currencyId: 'c-usd' }, free: { amount: '70', currencyId: 'c-usd' }, deficit: { amount: '0', currencyId: 'c-usd' } }],
      },
    ]);
    component.allocationState.set({ mode: 'reserve', fund: fund({}) });

    expect(component.allocationAccounts()).toEqual([
      { id: 'acc-rub', walletId: 'w-1', label: 'Карта · RUB', currencyId: 'c-rub', currencyCode: 'RUB', available: '100' },
      { id: 'acc-usd', walletId: 'w-1', label: 'Карта · USD', currencyId: 'c-usd', currencyCode: 'USD', available: '70' },
    ]);

    component.allocationState.set({
      mode: 'release',
      fund: fund({ allocations: [{ walletId: 'w-1', accountId: 'acc-usd', amount: { amount: '30', currencyId: 'c-usd' }, convertedAmount: money('2700'), deficit: { amount: '0', currencyId: 'c-usd' } }] }),
    });
    expect(component.allocationAccounts()).toEqual([{ id: 'acc-usd', walletId: 'w-1', label: 'Карта · USD', currencyId: 'c-usd', currencyCode: 'USD', available: '30' }]);
  });

  it('shows amounts of other currencies converted into the fund currency, the rate date and the currencies without a rate', () => {
    const fixture = setup({ fundId: 'f-2' });
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([]));
    const component = fixture.componentInstance;
    component.currencies.set([
      { id: 'c-rub', code: 'RUB', name: 'Рубль' },
      { id: 'c-usd', code: 'USD', name: 'Доллар' },
      { id: 'c-gbp', code: 'GBP', name: 'Фунт' },
    ]);
    httpMock.expectOne(`${api}/funds/f-2`).flush(
      fund({
        id: 'f-2',
        ratesAsOfDate: '2026-12-01',
        allocations: [{ walletId: 'w-1', accountId: 'acc-usd', amount: { amount: '2', currencyId: 'c-usd' }, convertedAmount: money('180.00'), deficit: { amount: '0', currencyId: 'c-usd' } }],
        spendings: [
          { operationId: 'op-1', walletId: 'w-1', accountId: 'acc-usd', amount: { amount: '1', currencyId: 'c-usd' }, manualRate: '95', convertedAmount: money('95.00'), spendingDate: '2026-11-01', isCounted: true },
        ],
      }),
    );
    fixture.detectChanges();

    const detail = document.body.textContent ?? '';
    expect(detail).toContain('Суммы в других валютах — по курсу на 01.12.2026');
    expect(detail).toContain('В валюте фонда');
    expect(detail).toContain('180.00 RUB');
    expect(detail).toContain('95.00 RUB (курс вручную 95)');

    expect(component.missingRatesNote(fund({ missingRateCurrencyIds: ['c-gbp'] }))).toBe('Нет курса к RUB: GBP — эти суммы не вошли в итоги фонда');
  });

  it('lists the accounts of a multi-currency wallet under it in the reservations overview', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([]));
    const component = fixture.componentInstance;
    const usd = (amount: string) => ({ amount, currencyId: 'c-usd' });
    const item = {
      walletId: 'w-1',
      currencyId: 'c-rub',
      balance: money('9100'),
      reserved: money('0'),
      free: money('9100'),
      deficit: money('0'),
      ratesAsOfDate: '2026-12-01',
      excludedAccountIds: [],
      accounts: [
        { accountId: 'acc-rub', currencyId: 'c-rub', isArchived: false, balance: money('100'), reserved: money('0'), free: money('100'), deficit: money('0') },
        { accountId: 'acc-usd', currencyId: 'c-usd', isArchived: false, balance: usd('100'), reserved: usd('0'), free: usd('100'), deficit: usd('0') },
        { accountId: 'acc-old', currencyId: 'c-usd', isArchived: true, balance: usd('0'), reserved: usd('0'), free: usd('0'), deficit: usd('0') },
      ],
    };
    expect(component.reservationAccounts(item).map((account) => account.accountId)).toEqual(['acc-rub', 'acc-usd']);
    expect(component.reservationAccounts({ ...item, accounts: [item.accounts[0]] })).toEqual([]);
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
  describe('motion events (ADR-0015 §5)', () => {
    function collect(): MotionEvent[] {
      const events: MotionEvent[] = [];
      TestBed.inject(MotionEventsService).events$.subscribe((event) => events.push(event));
      return events;
    }

    it('publishes no event and no milestone on the initial load, even for an already reached goal', () => {
      const fixture = setup();
      const events = collect();
      httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([fund({ isReached: true, progress: '1', remaining: money('0') })]));
      fixture.detectChanges();
      expect(events).toEqual([]);
    });

    it('publishes the data change and the «goal reached» milestone when this expense reaches the goal', () => {
      const fixture = setup();
      const events = collect();
      httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([fund({})]));
      const component = fixture.componentInstance;
      component.chooseDetailAction('spend', component.funds()[0]);
      component.saveSpending({ walletId: 'w-1', operationTypeId: 'ot-1', amount: '1000.00', spendingDate: '2026-12-01' });
      httpMock.expectOne(`${api}/funds/f-1/spendings`).flush(fund({ spent: money('1000.00'), remaining: money('0'), progress: '1', isReached: true }));

      expect(events).toEqual([
        { type: 'data-change', kind: 'fund-spending', entityId: 'f-1' },
        { type: 'milestone', kind: 'fund-goal-reached', fundId: 'f-1' },
      ]);
      expect(component.successMessage()).toBe('Расход учтён, цель достигнута');
    });

    it('publishes a data change but no milestone when the goal is not reached by the write', () => {
      const fixture = setup();
      const events = collect();
      httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([fund({})]));
      const component = fixture.componentInstance;
      component.chooseDetailAction('spend', component.funds()[0]);
      component.saveSpending({ walletId: 'w-1', operationTypeId: 'ot-1', amount: '100.00', spendingDate: '2026-12-01' });
      httpMock.expectOne(`${api}/funds/f-1/spendings`).flush(fund({ spent: money('100.00'), remaining: money('900.00') }));

      expect(events.map((event) => event.type)).toEqual(['data-change']);
    });

    it('publishes nothing when the write fails', () => {
      const fixture = setup();
      const events = collect();
      httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([fund({})]));
      const component = fixture.componentInstance;
      component.chooseDetailAction('spend', component.funds()[0]);
      component.saveSpending({ walletId: 'w-1', operationTypeId: 'ot-1', amount: '1000.00', spendingDate: '2026-12-01' });
      httpMock
        .expectOne(`${api}/funds/f-1/spendings`)
        .flush({ title: 'Validation failed', status: 422 }, { status: 422, statusText: 'Unprocessable Entity' });

      expect(events).toEqual([]);
      expect(component.spendingFund()?.id).toBe('f-1');
    });
  });
  describe('reserve plans («Планы пополнения», ADR-0017 §14)', () => {
    const plan = (overrides: Record<string, unknown> = {}) => ({
      id: 'rp-1',
      fundId: 'f-1',
      accountId: 'w-1',
      walletId: 'w-1',
      amount: money('300.00'),
      frequency: 'Monthly',
      startDate: '2027-01-31',
      endDate: '2027-12-31',
      createdAt: '',
      updatedAt: '',
      ...overrides,
    });

    function openDetail(current: Fund = fund({})) {
      const fixture = setup();
      httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([current]));
      const component = fixture.componentInstance;
      component.currencies.set([{ id: 'c-rub', code: 'RUB', name: 'Рубль' } as never]);
      component.wallets.set([{ id: 'w-1', name: 'Наличные', isArchived: false, accounts: [walletAccount('w-1', 'c-rub')] } as never]);
      component.onFundsListAction({ type: 'details', fundId: current.id });
      fixture.detectChanges();
      return { fixture, component };
    }

    const block = () => document.querySelector('.reserve-plans') as HTMLElement;
    const button = (root: ParentNode, text: string) =>
      [...root.querySelectorAll('button')].find((item) => item.textContent?.trim() === text) as HTMLButtonElement | undefined;

    it('loads the plans with the detail and lists amount, account, start, repeat and end', () => {
      const { fixture } = openDetail();
      expect(block().textContent).toContain('Загрузка');
      httpMock.expectOne(`${api}/funds/f-1/reserve-plans`).flush([plan(), plan({ id: 'rp-2', frequency: 'Once', endDate: null, walletId: null })]);
      fixture.detectChanges();
      const items = [...block().querySelectorAll('.reserve-plans__item')].map((item) => item.textContent!.replace(/\s+/g, ' '));
      expect(items).toHaveLength(2);
      expect(items[0]).toContain('300');
      expect(items[0]).toContain('Наличные · RUB');
      expect(items[0]).toContain('с 31.01.2027 · ежемесячно · до 31.12.2027');
      expect(items[1]).toContain('один раз');
      expect(items[1]).toContain('Счёт удалён');
      expect(button(block(), 'Добавить план')).toBeDefined();
    });

    it('shows the load error and retries', () => {
      const { fixture } = openDetail();
      httpMock.expectOne(`${api}/funds/f-1/reserve-plans`).flush({ status: 500, detail: 'Сбой' }, { status: 500, statusText: 'Error' });
      fixture.detectChanges();
      expect(block().querySelector('[role="alert"]')?.textContent).toContain('Сбой');
      button(block(), 'Повторить')!.click();
      httpMock.expectOne(`${api}/funds/f-1/reserve-plans`).flush([]);
      fixture.detectChanges();
      expect(block().textContent).toContain('Планов пополнения нет');
    });

    it('a newer load cancels the one in flight: a late answer never overwrites the newer list (A → reload → A)', () => {
      const { fixture, component } = openDetail();
      const first = httpMock.expectOne(`${api}/funds/f-1/reserve-plans`);
      component.loadReservePlans('f-1');
      const second = httpMock.expectOne(`${api}/funds/f-1/reserve-plans`);
      expect(first.cancelled).toBe(true);
      second.flush([plan()]);
      fixture.detectChanges();
      expect(block().querySelectorAll('.reserve-plans__item')).toHaveLength(1);
    });

    it('creates a plan over the open detail and reloads the list', () => {
      const { fixture, component } = openDetail();
      httpMock.expectOne(`${api}/funds/f-1/reserve-plans`).flush([]);
      fixture.detectChanges();
      button(block(), 'Добавить план')!.click();
      fixture.detectChanges();
      expect(component.reservePlanForm()).toEqual({ fund: component.detailsFund(), plan: null });
      expect(component.detailsFund()?.id).toBe('f-1');
      expect(component.reservePlanAccounts()).toEqual([{ id: 'w-1', label: 'Наличные · RUB', currencyCode: 'RUB' }]);

      const request = { accountId: 'w-1', amount: '100', frequency: 'Once' as const, startDate: '2027-01-15', endDate: null };
      component.saveReservePlan(request);
      const create = httpMock.expectOne((req) => req.method === 'POST' && req.url === `${api}/funds/f-1/reserve-plans`);
      expect(create.request.body).toEqual(request);
      create.flush(plan({ frequency: 'Once', endDate: null }));
      expect(component.reservePlanForm()).toBeNull();
      expect(component.successMessage()).toBe('План пополнения добавлен');
      httpMock.expectOne(`${api}/funds/f-1/reserve-plans`).flush([plan()]);
      fixture.detectChanges();
      expect(block().querySelectorAll('.reserve-plans__item')).toHaveLength(1);
    });

    it('shows the server text of 400/409 in the form and reloads the plans after 409/404', () => {
      const { fixture, component } = openDetail();
      httpMock.expectOne(`${api}/funds/f-1/reserve-plans`).flush([plan()]);
      fixture.detectChanges();
      component.onFundDetailAction({ type: 'plan-edit', planId: 'rp-1' });
      expect(component.reservePlanForm()?.plan?.id).toBe('rp-1');
      const request = { accountId: 'w-1', amount: '10', frequency: 'Monthly' as const, startDate: '2027-01-31', endDate: null };

      component.saveReservePlan(request);
      httpMock
        .expectOne((req) => req.method === 'PATCH' && req.url === `${api}/funds/f-1/reserve-plans/rp-1`)
        .flush({ status: 400, detail: 'Сумма должна быть больше нуля.' }, { status: 400, statusText: 'Bad Request' });
      expect(component.submitError()).toBe('Сумма должна быть больше нуля.');
      httpMock.expectNone(`${api}/funds/f-1/reserve-plans`);

      component.saveReservePlan(request);
      httpMock
        .expectOne((req) => req.method === 'PATCH')
        .flush({ status: 409, detail: 'Фонд закрыт.' }, { status: 409, statusText: 'Conflict' });
      expect(component.submitError()).toBe('Фонд закрыт.');
      expect(component.reservePlanForm()).not.toBeNull();
      httpMock.expectOne(`${api}/funds/f-1/reserve-plans`).flush([plan()]);
    });

    it('deletes a plan after confirmation', () => {
      const { fixture, component } = openDetail();
      httpMock.expectOne(`${api}/funds/f-1/reserve-plans`).flush([plan()]);
      fixture.detectChanges();
      component.onFundDetailAction({ type: 'plan-delete', planId: 'rp-1' });
      fixture.detectChanges();
      expect(component.reservePlanToDelete()?.plan.id).toBe('rp-1');
      component.deleteReservePlan();
      httpMock.expectOne((req) => req.method === 'DELETE' && req.url === `${api}/funds/f-1/reserve-plans/rp-1`).flush(null, { status: 204, statusText: 'No Content' });
      expect(component.reservePlanToDelete()).toBeNull();
      expect(component.successMessage()).toBe('План пополнения удалён');
      httpMock.expectOne(`${api}/funds/f-1/reserve-plans`).flush([]);
    });

    it('a closed fund offers no new plan and no edit, only deletion', () => {
      const { fixture, component } = openDetail(fund({ status: 'Closed' }));
      httpMock.expectOne(`${api}/funds/f-1/reserve-plans`).flush([plan()]);
      fixture.detectChanges();
      expect(button(block(), 'Добавить план')).toBeUndefined();
      expect(button(block(), 'Изменить')).toBeUndefined();
      expect(button(block(), 'Удалить')).toBeDefined();
      component.onFundDetailAction({ type: 'plan-create' });
      component.onFundDetailAction({ type: 'plan-edit', planId: 'rp-1' });
      expect(component.reservePlanForm()).toBeNull();
    });
  });

  it('R3: the detail shows reserved, spent and covered separately, the strategy and the nearest contribution', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([]));
    const component = fixture.componentInstance;
    component.openDetails(
      fund({
        reserved: money('400'),
        spent: money('100'),
        covered: money('500'),
        targetDate: '2027-02-28',
        priority: 10,
        strategy: 'Deadline',
        contribution: {
          walletId: 'w-1',
          currencyId: 'c-rub',
          accountId: null,
          day: 15,
          amount: null,
          startDate: null,
          revision: 2,
          effectiveFrom: '2027-01-15',
        },
        nextContribution: {
          scheduleId: 'f-1',
          scheduleKind: 'Strategy',
          revision: 2,
          originalDate: '2027-01-15',
          date: '2027-01-15',
          amount: money('300'),
          status: 'PartiallyExecuted',
        },
        scheduleDeficit: money('0'),
      }),
    );
    const planning = component.fundDetailVm()!.planning;
    expect(component.fundDetailVm()!.reservedText).toContain('400');
    expect(component.fundDetailVm()!.spentText).toContain('100');
    expect(planning.coveredText).toContain('500');
    expect(planning.strategyText).toBe('К сроку');
    expect(planning.targetDateText).toBe('28.02.2027');
    expect(planning.scheduleText).toContain('счёт недоступен');
    expect(planning.scheduleText).toContain('15-го числа');
    expect(planning.nextContributionText).toContain('исполнен частично');
    expect(planning.scheduleDeficitText).toBeNull();
    expect(planning.priorityText).toBe('10');
  });

  it('critic M7: the next contribution of a debt in a month of «Погашение долгов» is shown as superseded by the plan item', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([]));
    const component = fixture.componentInstance;
    component.openDetails(
      fund({
        kind: 'Debt',
        strategy: 'Fixed',
        nextContribution: {
          scheduleId: 'f-1',
          scheduleKind: 'Strategy',
          revision: 1,
          originalDate: '2026-12-20',
          date: '2026-12-20',
          amount: money('50'),
          status: 'Planned',
        },
      }),
    );
    httpMock.expectOne(`${api}/funds/f-1/reserve-plans`).flush([]);
    const request = httpMock.expectOne((req) => req.url === `${api}/reporting/fund-contributions`);
    expect(request.request.params.get('fundId')).toBe('f-1');
    request.flush({
      asOf: '2026-12-12',
      to: '2027-02-28',
      items: [],
      coverage: { metric: 'FreeBalance', status: 'Complete', reasons: [] },
      planBudgetMonths: [{ fundId: 'f-1', month: '2026-12', planId: 'fp-1', planName: 'Декабрь', kind: 'DebtRepayment' }],
    });
    expect(component.fundDetailVm()!.planning.nextContributionText).toContain('по статье «Погашение долгов» плана «Декабрь»');
  });

  it('R3: ?tab=contributions opens the «Взносы» tab', () => {
    const fixture = setup({ tab: 'contributions' });
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([]));
    expect(fixture.componentInstance.activeTab()).toBe('contributions');
    fixture.detectChanges();
    httpMock.expectOne((req) => req.url === `${api}/reporting/fund-contributions`);
    httpMock.expectOne((req) => req.url === `${api}/funds/contribution-executions`);
  });

  it('#127: ?create=Goal&returnTo= opens the create form with «Накопление» chosen and goes back to the plan editor after create', async () => {
    const fixture = setup({ create: 'Goal', returnTo: '/planning/saved/fp-1?tab=editor' });
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([]));
    fixture.detectChanges();
    const component = fixture.componentInstance;
    expect(component.formState()).toMatchObject({ fund: null, kind: 'Goal', returnTo: '/planning/saved/fp-1?tab=editor' });
    const router = TestBed.inject(Router);
    const visited: string[] = [];
    const original = router.navigateByUrl.bind(router);
    router.navigateByUrl = ((url: string) => {
      visited.push(String(url));
      return Promise.resolve(true);
    }) as typeof router.navigateByUrl;
    component.saveFund({ kind: 'Goal', name: 'Велосипед', targetAmount: '500', currencyId: 'c-usd' } as never);
    httpMock.expectOne((req) => req.method === 'POST' && req.url === `${api}/funds`).flush(fund({ id: 'f-new', name: 'Велосипед' }));
    expect(visited).toEqual(['/planning/saved/fp-1?tab=editor']);
    router.navigateByUrl = original;
    httpMock.match(() => true).forEach((req) => req.flush(page([])));
  });

  it('#127: an outside returnTo is ignored (no open redirect)', () => {
    const fixture = setup({ create: 'Goal', returnTo: '//evil.example' });
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([]));
    fixture.detectChanges();
    expect(fixture.componentInstance.formState()).toMatchObject({ kind: 'Goal', returnTo: null });
  });
});
