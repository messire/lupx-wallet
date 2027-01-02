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
          { id: 'pos-1', walletId: 'w-2', accountId: 'w-2', amount: { amount: '2', currencyId: 'c-usd' }, convertedAmount: money('180.00'), deficit: { amount: '0', currencyId: 'c-usd' } },
          { id: 'pos-2', walletId: 'w-2', accountId: 'acc-w2-rub', amount: money('20.00'), convertedAmount: money('20.00'), deficit: money('0') },
        ],
      }),
    );
    expect(component.spendingWallets().map((wallet) => [wallet.id, wallet.reserved, wallet.accounts.map((account) => account.currencyId)])).toEqual([
      ['w-1', '0', ['c-rub']],
      ['w-2', '200.00', ['c-usd']],
    ]);
  });

  it('offers not archived wallets with their not archived accounts, the primary currency and the free funds for a reserve; positions by id for a release (#161)', () => {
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
      { id: 'w-1', name: 'Карта', displayCurrencyId: 'c-rub', primaryAccountId: 'acc-rub', isArchived: false, accounts: [account('acc-rub', 'c-rub'), account('acc-usd', 'c-usd'), account('acc-old', 'c-usd', true)] },
      { id: 'w-9', name: 'Архив', displayCurrencyId: 'c-rub', primaryAccountId: 'acc-9', isArchived: true, accounts: [account('acc-9', 'c-rub')] },
    ] as never);
    component.reservations.set([
      {
        walletId: 'w-1',
        currencyId: 'c-rub',
        balance: money('0'),
        reserved: money('0'),
        free: money('640'),
        deficit: money('0'),
        ratesAsOfDate: null,
        excludedAccountIds: [],
        accounts: [{ accountId: 'acc-usd', currencyId: 'c-usd', isArchived: false, balance: { amount: '100', currencyId: 'c-usd' }, reserved: { amount: '30', currencyId: 'c-usd' }, free: { amount: '70', currencyId: 'c-usd' }, deficit: { amount: '0', currencyId: 'c-usd' } }],
      },
    ]);
    component.allocationState.set({ mode: 'reserve', fund: fund({}) });

    expect(component.allocationWallets()).toEqual([
      {
        id: 'w-1',
        label: 'Карта',
        primaryCurrencyId: 'c-rub',
        free: '640',
        accounts: [
          { id: 'acc-rub', walletId: 'w-1', label: 'RUB', currencyId: 'c-rub', currencyCode: 'RUB', available: '100' },
          { id: 'acc-usd', walletId: 'w-1', label: 'USD', currencyId: 'c-usd', currencyCode: 'USD', available: '70' },
        ],
      },
    ]);
    expect(component.allocationCurrencies()).toEqual([
      { id: 'c-rub', code: 'RUB' },
      { id: 'c-usd', code: 'USD' },
    ]);
    expect(component.allocationPositions()).toEqual([]);

    component.allocationState.set({
      mode: 'release',
      fund: fund({
        allocations: [
          { id: 'pos-usd', walletId: 'w-1', accountId: 'acc-usd', amount: { amount: '30', currencyId: 'c-usd' }, convertedAmount: money('2700'), deficit: { amount: '0', currencyId: 'c-usd' } },
          { id: 'pos-all', walletId: 'w-1', accountId: null, amount: { amount: '5', currencyId: 'c-usd' }, convertedAmount: money('450'), deficit: { amount: '0', currencyId: 'c-usd' } },
          { id: 'pos-rub-usd', walletId: 'w-1', accountId: 'acc-rub', amount: { amount: '7', currencyId: 'c-usd' }, convertedAmount: money('630'), deficit: { amount: '0', currencyId: 'c-usd' } },
        ],
      }),
    });
    expect(component.allocationWallets()).toEqual([]);
    expect(component.allocationPositions()).toEqual([
      { id: 'pos-usd', label: 'Карта · USD · USD', currencyId: 'c-usd', currencyCode: 'USD', available: '30' },
      { id: 'pos-all', label: 'Карта · весь кошелёк · USD', currencyId: 'c-usd', currencyCode: 'USD', available: '5' },
      { id: 'pos-rub-usd', label: 'Карта · RUB · USD', currencyId: 'c-usd', currencyCode: 'USD', available: '7' },
    ]);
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
        allocations: [{ id: 'pos-usd', walletId: 'w-1', accountId: 'acc-usd', amount: { amount: '2', currencyId: 'c-usd' }, convertedAmount: money('180.00'), deficit: { amount: '0', currencyId: 'c-usd' } }],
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

  it('shows every reserve position on the card and in the detail: nominal, equivalent, covered, shortfall and the missing pair instead of a zero (#161)', () => {
    const fixture = setup({ fundId: 'f-3' });
    const component = fixture.componentInstance;
    component.currencies.set([
      { id: 'c-rub', code: 'RUB', name: 'Рубль' },
      { id: 'c-usd', code: 'USD', name: 'Доллар' },
      { id: 'c-eur', code: 'EUR', name: 'Евро' },
      { id: 'c-gbp', code: 'GBP', name: 'Фунт' },
    ]);
    component.wallets.set([
      {
        id: 'w-1',
        name: 'Карта',
        displayCurrencyId: 'c-usd',
        primaryAccountId: 'acc-usd',
        isArchived: false,
        accounts: [
          { ...walletAccount('w-1', 'c-usd'), id: 'acc-usd' },
          { ...walletAccount('w-1', 'c-gbp'), id: 'acc-gbp' },
        ],
      },
    ] as never);
    const eur = (amount: string) => ({ amount, currencyId: 'c-eur' });
    const usd = (amount: string) => ({ amount, currencyId: 'c-usd' });
    const gbp = (amount: string) => ({ amount, currencyId: 'c-gbp' });
    const positions = fund({
      id: 'f-3',
      name: 'Позиции',
      allocations: [
        {
          id: 'pos-eur',
          walletId: 'w-1',
          accountId: null,
          amount: eur('300.00'),
          convertedAmount: money('30000.00'),
          deficit: eur('4.35'),
          coverage: [{ accountId: 'acc-usd', amount: usd('340.00'), positionAmount: eur('295.65') }],
          missingRates: [],
        },
        {
          id: 'pos-gbp',
          walletId: 'w-1',
          accountId: 'acc-gbp',
          amount: gbp('50.00'),
          convertedAmount: null,
          deficit: gbp('0'),
          coverage: [{ accountId: 'acc-gbp', amount: gbp('50.00'), positionAmount: gbp('50.00') }],
          missingRates: [],
        },
        {
          id: 'pos-rub',
          walletId: 'w-1',
          accountId: null,
          amount: money('100.00'),
          convertedAmount: money('100.00'),
          deficit: money('0'),
          coverage: [],
          missingRates: [{ fromCurrencyId: 'c-rub', toCurrencyId: 'c-usd', amount: money('100.00'), walletId: null }],
        },
      ],
    });
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([positions]));
    httpMock.expectOne(`${api}/funds/f-3`).flush(positions);
    fixture.detectChanges();

    const expected = [
      {
        id: 'pos-eur',
        label: 'Карта · весь кошелёк',
        nominalText: component.money(eur('300.00')),
        equivalentText: component.money(money('30000.00')),
        coveredText: `${component.money(usd('340.00'))} (${component.money(eur('295.65'))})`,
        deficitText: component.money(eur('4.35')),
        missingRates: [],
      },
      {
        id: 'pos-gbp',
        label: 'Карта · GBP',
        nominalText: component.money(gbp('50.00')),
        equivalentText: null,
        coveredText: component.money(gbp('50.00')),
        deficitText: null,
        missingRates: [{ pairText: 'GBP → RUB', amountText: component.money(gbp('50.00')) }],
      },
      {
        id: 'pos-rub',
        label: 'Карта · весь кошелёк',
        nominalText: component.money(money('100.00')),
        equivalentText: null,
        coveredText: null,
        deficitText: null,
        missingRates: [{ pairText: 'RUB → USD', amountText: component.money(money('100.00')) }],
      },
    ];
    expect(component.positionView(positions, positions.allocations[0])).toEqual(expected[0]);
    expect(positions.allocations.map((allocation) => component.positionView(positions, allocation))).toEqual(expected);

    const card: HTMLElement = fixture.nativeElement.querySelector('.fund-card');
    const cardPositions = card.querySelectorAll('ul[aria-label="Позиции резерва: Позиции"] li[data-allocation-id]');
    expect(Array.from(cardPositions).map((item) => item.getAttribute('data-allocation-id'))).toEqual(['pos-eur', 'pos-gbp', 'pos-rub']);
    const cells = (root: Element | null | undefined, label: string) =>
      Array.from(root?.querySelectorAll(`[data-label="${label}"] :is(dt, dd)`) ?? []).map((cell) => (cell.textContent ?? '').replace(/\s+/g, ' ').trim());
    expect(cells(card, 'Нет курса')).toEqual(['Нет курса GBP → RUB', component.money(gbp('50.00')), 'Нет курса RUB → USD', component.money(money('100.00'))]);
    expect(cells(card, 'Не хватает')).toEqual(['Не хватает', component.money(eur('4.35'))]);

    const region = document.body.querySelector('[role="region"][aria-label="Резервы фонда по кошелькам"]');
    expect(region?.querySelectorAll('li[data-allocation-id]').length).toBe(3);
    expect(cells(region?.querySelector('li[data-allocation-id="pos-eur"]'), 'Покрыто')).toEqual(['Покрыто', `${component.money(usd('340.00'))} (${component.money(eur('295.65'))})`]);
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
  it('#139: the detail shows reserved, spent and covered separately, the deadline and the priority — no contribution schedule', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([]));
    const component = fixture.componentInstance;
    component.openDetails(
      fund({ reserved: money('400'), spent: money('100'), covered: money('500'), targetDate: '2027-02-28', priority: 10 }),
    );
    fixture.detectChanges();
    const planning = component.fundDetailVm()!.planning;
    expect(component.fundDetailVm()!.reservedText).toContain('400');
    expect(component.fundDetailVm()!.spentText).toContain('100');
    expect(planning).toEqual({ coveredText: expect.stringContaining('500'), targetDateText: '28.02.2027', priorityText: '10' });
    httpMock.expectNone((req) => req.url.includes('reserve-plans') || req.url.includes('fund-contributions'));
    expect(document.body.textContent).not.toContain('Ближайший взнос');
    expect(document.body.textContent).not.toContain('Планы пополнения');
  });

  it('#139: there is no «Взносы» tab — an old ?tab=contributions link opens «Фонды»', () => {
    const fixture = setup({ tab: 'contributions' });
    httpMock.expectOne((req) => req.url === `${api}/funds`).flush(page([]));
    fixture.detectChanges();
    expect(fixture.componentInstance.activeTab()).toBe('funds');
    expect(fixture.componentInstance.tabs.map((tab) => tab.label)).toEqual(['Фонды', 'Резервы по кошелькам и счетам']);
    httpMock.expectNone((req) => req.url.includes('contribution'));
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
