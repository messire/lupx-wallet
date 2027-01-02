import { shownToasts } from '@shared/ui/toast/toast.testing';
import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { FreeFunds } from '../../../../data-access/reporting/reporting-api.models';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { isLegacyIcon, orderWallets, walletAccentColor, walletIcon } from '../../wallets.models';
import { drainReservePositions } from './wallets-page.testing';
import { WalletsComponent } from './wallets-page.component';

const api = environment.apiBaseUrl;
const usd = (amount: string) => ({ amount, currencyId: 'c-usd' });
const page = <T>(data: T[]) => ({ data, pagination: { nextCursor: null, hasMore: false } });

const base: Wallet = {
  id: 'w-1',
  name: 'Основной',
  walletTypeId: 'wt-1',
  purposeDescription: null,
  displayCurrencyId: 'c-usd',
  primaryAccountId: 'w-1',
  balanceRatesAsOfDate: null,
  excludedAccountIds: [],
  accounts: [],
  accountingStartDate: '2026-01-01',
  currentBalance: usd('100.00'),
  includeInTotal: true,
  isPrimary: true,
  isArchived: false,
  displayOrder: 1,
  color: '#3366CC',
  icon: 'card',
  createdAt: '',
  updatedAt: '',
};
const second: Wallet = { ...base, id: 'w-2', name: 'Наличные', isPrimary: false, displayOrder: 0, color: null, icon: null, includeInTotal: false };
const archived: Wallet = { ...base, id: 'w-3', name: 'Старый', isPrimary: false, isArchived: true };

const funds: FreeFunds = {
  actualAmount: usd('150.00'),
  reservedAmount: usd('40.00'),
  freeAmount: usd('110.00'),
  deficitAmount: usd('0'),
  ratesAsOfDate: '2026-09-01',
  rateSource: 'test',
  rates: [],
  excludedWallets: [],
  excludedAccounts: [],
  wallets: [
    {
      walletId: 'w-1',
      displayCurrencyId: 'c-usd',
      includeInTotal: true,
      isPrimary: true,
      balance: usd('100.00'),
      reserved: usd('40.00'),
      free: usd('60.00'),
      deficit: usd('0'),
      accounts: [{ accountId: 'w-1', currencyId: 'c-usd', isArchived: false, balance: usd('100.00'), reserved: usd('40.00'), free: usd('60.00'), deficit: usd('0') }],
      excludedAccountIds: [],
    },
    {
      walletId: 'w-2',
      displayCurrencyId: 'c-usd',
      includeInTotal: false,
      isPrimary: false,
      balance: usd('50.00'),
      reserved: usd('70.00'),
      free: usd('-20.00'),
      deficit: usd('20.00'),
      accounts: [{ accountId: 'w-2', currencyId: 'c-usd', isArchived: false, balance: usd('50.00'), reserved: usd('70.00'), free: usd('-20.00'), deficit: usd('20.00') }],
      excludedAccountIds: [],
    },
  ],
};

/** UI v2 wallets (docs/design/v2/03 §3.1): summary, tabs, cards, the detail drawer, quick actions, unsaved changes. */
describe('WalletsComponent — UI v2', () => {
  let httpMock: HttpTestingController;
  let params: BehaviorSubject<ReturnType<typeof convertToParamMap>>;
  let restoreDialog: () => void;

  beforeAll(() => {
    restoreDialog = stubNativeDialog();
  });
  afterAll(() => restoreDialog());

  beforeEach(() => {
    params = new BehaviorSubject(convertToParamMap({}));
    TestBed.configureTestingModule({
      imports: [WalletsComponent, HttpClientTestingModule],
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
  });

  afterEach(() => {
    drainReservePositions(httpMock);
    httpMock.verify();
  });

  function create(options: { wallets?: Wallet[]; funds?: FreeFunds | 404 } = {}): ComponentFixture<WalletsComponent> {
    const fixture = TestBed.createComponent(WalletsComponent);
    // A narrow content area: the list and the detail drawer (the split layout of #163 is covered by wallets-page.layout.spec.ts).
    fixture.componentInstance.contentWidth.set(600);
    fixture.detectChanges();
    const fundsReq = httpMock.expectOne(`${api}/reporting/free-funds`);
    if (options.funds === 404) {
      fundsReq.flush(null, { status: 404, statusText: 'Not Found' });
    } else {
      fundsReq.flush(options.funds ?? funds);
    }
    httpMock.expectOne((r) => r.url === `${api}/wallets`).flush(page(options.wallets ?? [second, base]));
    httpMock.expectOne((r) => r.url === `${api}/wallet-types`).flush(page([{ id: 'wt-1', name: 'Карта', isActive: true }]));
    httpMock.expectOne((r) => r.url === `${api}/currencies`).flush(page([{ id: 'c-usd', code: 'USD', name: 'US Dollar' }]));
    httpMock.expectOne(`${api}/currencies/available`).flush([]);
    fixture.detectChanges();
    return fixture;
  }

  /** Visible words of an element, leaf by leaf (adjacent block elements have no whitespace between them). */
  const words = (element: Element | null | undefined) =>
    Array.from(element?.querySelectorAll('*') ?? [])
      .filter((node) => node.children.length === 0)
      .map((node) => node.textContent?.replace(/\s+/g, ' ').trim())
      .filter(Boolean)
      .join(' ');
  const text = (fixture: ComponentFixture<unknown>) => ((fixture.nativeElement as HTMLElement).textContent ?? '').replace(/\s+/g, ' ');
  const cards = (fixture: ComponentFixture<unknown>) => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('.wallet-card'));

  it('shows actual / reserve / free of the primary currency from the free-funds report', () => {
    const fixture = create();
    const tiles = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('.summary__tile')).map((tile) => words(tile));
    expect(tiles).toEqual(['Фактический баланс 150.00 USD', 'Резерв 40.00 USD', 'Свободно 110.00 USD']);
  });

  it('marks the summary incomplete when wallets are excluded for a missing rate', () => {
    const fixture = create({ funds: { ...funds, excludedWallets: [{ walletId: 'w-2', reason: 'NoRate' }] } });
    expect(text(fixture)).toContain('Сумма неполная: без курса не учтены — Наличные.');
  });

  it('without a primary wallet (404) explains the summary instead of showing zeros', () => {
    const fixture = create({ funds: 404 });
    expect(fixture.componentInstance.freeFunds().status).toBe('no-primary');
    expect(text(fixture)).toContain('Сводка появится после назначения основного кошелька');
    expect((fixture.nativeElement as HTMLElement).querySelector('.summary__tile')).toBeNull();
  });

  it('puts the primary wallet first and keeps the server order for the rest', () => {
    const fixture = create();
    expect(cards(fixture).map((card) => card.querySelector('.wallet-card__name')?.textContent?.trim())).toEqual(['Основной', 'Наличные']);
    expect(orderWallets([second, base, archived]).map((wallet) => wallet.id)).toEqual(['w-1', 'w-2', 'w-3']);
  });

  it('#163: a row is compact — name, marks and the balance in its currency; free/reserve and accounts are in the detail', () => {
    const account = (id: string, isArchived: boolean, amount: string) => ({
      id,
      walletId: 'w-2',
      currencyId: 'c-usd',
      initialBalance: usd('0'),
      currentBalance: usd(amount),
      accountingStartDate: '2026-01-01',
      hasHistory: true,
      isArchived,
      createdAt: '',
    });
    const fixture = create({ wallets: [{ ...second, accounts: [account('acc-old', true, '7.00'), account('acc-1', false, '43.00')] }, base] });
    const cash = text({ nativeElement: cards(fixture)[1] } as ComponentFixture<unknown>);
    expect(cash).toContain('Наличные');
    expect(cash).toContain('Не входит в итог');
    expect(cash).toContain('100.00 USD');
    expect(cash).not.toContain('Свободно');
    expect(cash).not.toContain('Резерв');
    expect(cards(fixture)[1].querySelector('.wallet-card__account')).toBeNull();
  });

  it('warns that the display currency of the primary wallet recalculates the totals (UC-32, R5)', () => {
    const fixture = create();
    fixture.componentInstance.editingWallet.set(base);
    expect(fixture.componentInstance.primaryAccountHint()).toContain('Это основной кошелёк');
    fixture.componentInstance.editingWallet.set(second);
    expect(fixture.componentInstance.primaryAccountHint()).not.toContain('основной');
  });

  it('the card name is a link to the detail (?wallet=), the menu is a separate button', () => {
    const fixture = create();
    const card = cards(fixture)[0];
    const link = card.querySelector('a.wallet-card__link') as HTMLAnchorElement;
    expect(link.getAttribute('href')).toContain('wallet=w-1');
    expect(link.querySelector('button')).toBeNull();
    expect(card.querySelector('button.wallet-card__menu-trigger')).not.toBeNull();
  });

  it('«Архивные» requests includeArchived and shows only the archived wallets', () => {
    const fixture = create();
    fixture.componentInstance.selectTab('archived');
    const req = httpMock.expectOne((r) => r.url === `${api}/wallets`);
    expect(req.request.params.get('includeArchived')).toBe('true');
    req.flush(page([base, second, archived]));
    fixture.detectChanges();

    expect(cards(fixture).map((card) => card.querySelector('.wallet-card__name')?.textContent?.trim())).toEqual(['Старый']);
  });

  it('a quick «Архивные» → «Активные» switch ignores the superseded archived response', () => {
    const fixture = create();
    fixture.componentInstance.selectTab('archived');
    const archivedReq = httpMock.expectOne((r) => r.url === `${api}/wallets`);
    fixture.componentInstance.selectTab('active');
    const activeReq = httpMock.expectOne((r) => r.url === `${api}/wallets`);

    expect(archivedReq.cancelled).toBe(true);
    activeReq.flush(page([second, base]));
    fixture.detectChanges();
    expect(cards(fixture).map((card) => card.querySelector('.wallet-card__name')?.textContent?.trim())).toEqual(['Основной', 'Наличные']);
  });

  it('«Активные» never shows archived wallets, whatever the server returned', () => {
    const fixture = create({ wallets: [second, base, archived] });
    expect(cards(fixture).map((card) => card.querySelector('.wallet-card__name')?.textContent?.trim())).toEqual(['Основной', 'Наличные']);
  });

  it('only the latest free-funds request updates the summary', () => {
    const fixture = create();
    fixture.componentInstance.loadFreeFunds();
    const first = httpMock.expectOne(`${api}/reporting/free-funds`);
    fixture.componentInstance.loadFreeFunds();
    const latest = httpMock.expectOne(`${api}/reporting/free-funds`);

    expect(first.cancelled).toBe(true);
    latest.flush({ ...funds, reservedAmount: usd('55.00') });
    expect(fixture.componentInstance.freeFunds().data?.reservedAmount.amount).toBe('55.00');
  });

  it('the card menu offers prefilled quick actions for an active wallet', () => {
    const fixture = create();
    fixture.componentInstance.toggleWalletMenu('w-2');
    fixture.detectChanges();
    const links = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('.wallet-card__menu-popover a')).map((a) =>
      a.getAttribute('href'),
    );
    expect(links).toContain('/operations?create=operation&kind=Expense&walletId=w-2');
    expect(links).toContain('/operations/transfers?create=transfer&sourceWalletId=w-2');
  });

  describe('detail drawer (?wallet=)', () => {
    function openDetail(fixture: ComponentFixture<WalletsComponent>, wallet: Wallet = second) {
      params.next(convertToParamMap({ wallet: wallet.id }));
      fixture.detectChanges();
      httpMock.expectOne((r) => r.url === `${api}/operation-types/tree`).flush(page([{ id: 'ot-1', name: 'Продукты', behaviorKind: 'Expense', isActive: true }]));
      httpMock.expectOne(`${api}/wallets/${wallet.id}`).flush(wallet);
      const history = httpMock.expectOne((r) => r.url === `${api}/wallets/${wallet.id}/display-balance-history`);
      history.flush(page([{ date: '2026-09-01', balance: usd('60.00'), ratesAsOfDate: null, excludedAccountIds: [] }, { date: '2026-09-02', balance: usd('50.00'), ratesAsOfDate: null, excludedAccountIds: [] }]));
      const ops = httpMock.expectOne((r) => r.url === `${api}/operations`);
      expect(ops.request.params.get('walletId')).toBe(wallet.id);
      ops.flush(
        page([
          {
            id: 'op-1',
            kind: 'Expense',
            walletId: wallet.id,
            accountId: wallet.id,
            postings: [{ role: 'Main', walletId: wallet.id, accountId: wallet.id, amount: usd('-10.00'), coveredAmount: null, rate: null, isManualRate: false }],
            operationTypeId: 'ot-1',
            amount: usd('10.00'),
            operationDate: '2026-09-02',
            adjustmentMode: null,
            statedBalance: null,
            transfer: null,
            isDeleted: false,
            deletedAt: null,
            createdAt: '',
            updatedAt: '',
          },
        ]),
      );
      fixture.detectChanges();
      return (fixture.nativeElement as HTMLElement).querySelector('app-wallet-detail') as HTMLElement;
    }

    it('loads the wallet by id with its balance history and operations and shows reserve/free', () => {
      const fixture = create();
      const detail = openDetail(fixture);
      const content = words(detail);

      expect(content).toContain('Фактический баланс 100.00 USD');
      expect(content).toContain('Резерв 70.00 USD');
      expect(content).toContain('Свободно -20.00 USD');
      expect(content).toContain('Дефицит обеспечения 20.00 USD');
      expect(content).toContain('Продукты');
      expect(content).toContain('−10.00 USD');
      // A complete window is shown newest first.
      const dates = Array.from(detail.querySelectorAll('.history-table tbody td:first-child')).map((cell) => cell.textContent?.trim());
      expect(dates).toEqual(['2026-09-02', '2026-09-01']);
    });

    it('offers «Добавить операцию», «Перевод», «Указать баланс» prefilled with this wallet', () => {
      const fixture = create();
      const detail = openDetail(fixture);
      const hrefs = Array.from(detail.querySelectorAll('.detail__cta a')).map((a) => a.getAttribute('href'));
      expect(hrefs).toEqual([
        '/operations?create=operation&kind=Expense&walletId=w-2',
        '/operations/transfers?create=transfer&sourceWalletId=w-2',
        '/operations?create=stated-balance&walletId=w-2',
      ]);
    });

    it('settings in the detail run the existing lifecycle (edit opens the edit form)', () => {
      const fixture = create();
      const detail = openDetail(fixture);
      const edit = Array.from(detail.querySelectorAll('.detail__settings button')).find((b) => b.textContent?.trim() === 'Изменить') as HTMLButtonElement;
      edit.click();
      fixture.detectChanges();
      expect(fixture.componentInstance.editingWallet()?.id).toBe('w-2');
    });

    it('names an archived wallet on the other side of a transfer in the history (review S7, UX R3)', () => {
      const fixture = create({ wallets: [base, second] });
      params.next(convertToParamMap({ wallet: second.id }));
      fixture.detectChanges();
      httpMock.expectOne((r) => r.url === `${api}/operation-types/tree`).flush(page([]));
      httpMock.expectOne(`${api}/wallets/${second.id}`).flush(second);
      httpMock.expectOne((r) => r.url === `${api}/wallets/${second.id}/display-balance-history`).flush(page([]));
      httpMock.expectOne((r) => r.url === `${api}/operations`).flush(
        page([
          {
            id: 'tr-1',
            kind: 'Transfer',
            walletId: archived.id,
            accountId: archived.id,
            postings: [
              { role: 'TransferSource', walletId: archived.id, accountId: archived.id, amount: usd('-5.00'), coveredAmount: null, rate: null, isManualRate: false },
              { role: 'TransferTarget', walletId: second.id, accountId: second.id, amount: usd('5.00'), coveredAmount: null, rate: '1', isManualRate: false },
            ],
            operationTypeId: null,
            amount: usd('5.00'),
            operationDate: '2026-09-02',
            adjustmentMode: null,
            statedBalance: null,
            transfer: { targetWalletId: second.id, targetAccountId: second.id, targetAmount: usd('5.00'), rate: '1', isManualRate: false, fee: null, transferAmount: usd('5.00'), conversionRate: '1' },
            isDeleted: false,
            deletedAt: null,
            createdAt: '',
            updatedAt: '',
          },
        ]),
      );
      const all = httpMock.expectOne((r) => r.url === `${api}/wallets` && r.params.get('includeArchived') === 'true');
      all.flush(page([base, second, archived]));
      fixture.detectChanges();

      const detail = (fixture.nativeElement as HTMLElement).querySelector('app-wallet-detail') as HTMLElement;
      expect(words(detail)).toContain('Перевод: Старый');
      expect(detail.textContent).not.toContain('другой кошелёк');
    });

    it('shows the transfer fee in the history of the target wallet too, in the row of the transfer (issue #120)', () => {
      const fixture = create({ wallets: [base, second] });
      params.next(convertToParamMap({ wallet: second.id }));
      fixture.detectChanges();
      httpMock.expectOne((r) => r.url === `${api}/operation-types/tree`).flush(page([]));
      httpMock.expectOne(`${api}/wallets/${second.id}`).flush(second);
      httpMock.expectOne((r) => r.url === `${api}/wallets/${second.id}/display-balance-history`).flush(page([]));
      httpMock.expectOne((r) => r.url === `${api}/operations`).flush(
        page([
          {
            id: 'tr-1',
            kind: 'Transfer',
            walletId: archived.id,
            accountId: archived.id,
            postings: [
              { role: 'TransferSource', walletId: archived.id, accountId: archived.id, amount: usd('-5.10'), coveredAmount: null, rate: null, isManualRate: false },
              { role: 'TransferTarget', walletId: second.id, accountId: second.id, amount: usd('5.00'), coveredAmount: null, rate: '0.980392', isManualRate: false },
            ],
            operationTypeId: null,
            amount: usd('5.10'),
            operationDate: '2026-09-02',
            adjustmentMode: null,
            statedBalance: null,
            transfer: { targetWalletId: second.id, targetAccountId: second.id, targetAmount: usd('5.00'), rate: '0.980392', isManualRate: false, fee: { mode: 'Fixed', value: '0.10', amount: usd('0.10') }, transferAmount: usd('5.00'), conversionRate: '1' },
            isDeleted: false,
            deletedAt: null,
            createdAt: '',
            updatedAt: '',
          },
        ]),
      );
      const all = httpMock.expectOne((r) => r.url === `${api}/wallets` && r.params.get('includeArchived') === 'true');
      all.flush(page([base, second, archived]));
      fixture.detectChanges();

      const detail = (fixture.nativeElement as HTMLElement).querySelector('app-wallet-detail') as HTMLElement;
      expect(words(detail)).toContain('комиссия 0.10 USD');
      expect(words(detail).match(/Перевод: Старый/g)?.length).toBe(1);
    });

    it('an archived wallet gets no quick operation actions (selected on «Архивные»)', () => {
      const fixture = create();
      fixture.componentInstance.selectTab('archived');
      httpMock.expectOne((r) => r.url === `${api}/wallets`).flush(page([base, second, archived]));
      const detail = openDetail(fixture, archived);
      expect(detail.querySelector('.detail__cta')).toBeNull();
      expect(detail.textContent).toContain('Архивный');
    });

    it('lists the accounts with their balances, a stated-balance link per account and archive/delete by history (К8)', () => {
      const fixture = create();
      const account = (id: string, currencyId: string, hasHistory: boolean, amount: string) => ({
        id,
        walletId: 'w-2',
        currencyId,
        initialBalance: { amount: '0', currencyId },
        currentBalance: { amount, currencyId },
        accountingStartDate: '2026-02-01',
        hasHistory,
        isArchived: false,
        createdAt: '',
      });
      const multi: Wallet = {
        ...second,
        balanceRatesAsOfDate: '2026-09-01',
        excludedAccountIds: ['acc-2'],
        primaryAccountId: 'acc-1',
        accounts: [account('acc-1', 'c-usd', true, '30.00'), account('acc-2', 'c-usd', false, '5.00')],
      };
      const detail = openDetail(fixture, multi);
      const rows = Array.from(detail.querySelectorAll('.account-list .account'));

      expect(rows.length).toBe(2);
      expect(words(rows[0] as HTMLElement)).toContain('30.00 USD');
      expect(words(rows[0] as HTMLElement)).toContain('Учёт с 01.02.2026');
      expect(words(rows[1] as HTMLElement)).toContain('нет курса');
      // #161 (ADR-0032 §1): the primary account is marked; it is changed in «Изменить» → «Основной счёт».
      expect(rows[0].querySelector('[data-testid="primary-account"]')?.textContent).toContain('Основной');
      expect(rows[1].querySelector('[data-testid="primary-account"]')).toBeNull();
      expect(rows[0].querySelector('a')?.getAttribute('href')).toBe('/operations?create=stated-balance&walletId=w-2&accountId=acc-1');
      expect(rows[0].querySelector('.account__action')?.textContent).toContain('Архивировать');
      expect(rows[1].querySelector('.account__action')?.textContent).toContain('Удалить');

      (rows[0].querySelector('.account__action') as HTMLButtonElement).click();
      fixture.detectChanges();
      expect(fixture.componentInstance.pendingAccountAction()).toEqual(expect.objectContaining({ action: 'archive' }));
      expect(fixture.componentInstance.pendingAccountAction()?.account.id).toBe('acc-1');
    });

    it('formats dates as ДД.ММ.ГГГГ, drops padding zeros of a reserve and names the display currency', () => {
      const fixture = create({
        funds: { ...funds, wallets: funds.wallets.map((wallet) => (wallet.walletId === 'w-2' ? { ...wallet, reserved: usd('0.00000') } : wallet)) },
      });
      const detail = openDetail(fixture, { ...second, balanceRatesAsOfDate: '2026-09-01' });
      const content = words(detail);

      expect(content).toContain('Резерв 0.00 USD');
      expect(content).toContain('В USD по курсам на 01.09.2026');
      expect(detail.querySelector('.detail__meta')?.textContent?.replace(/\s+/g, ' ')).toContain('валюта отображения');
    });

    it('shows the outcome of an account action inside the drawer, not under it (C1)', () => {
      const fixture = create();
      const detail = openDetail(fixture);
      fixture.componentInstance.accountActionNotice.set('Счёт USD архивирован');
      fixture.detectChanges();

      // #135: declared in the drawer, shown by the app-wide toast layer.
      expect(detail.querySelector('app-toast')).not.toBeNull();
      expect(shownToasts()).toContain('Счёт USD архивирован');
    });

    it('archiving the wallet from its drawer: the confirmation waits for the server; on «Активные» the wallet leaves the list, the page says it (C1, #163)', () => {
      const fixture = create();
      const component = fixture.componentInstance;
      const detail = openDetail(fixture);
      const archiveButton = Array.from(detail.querySelectorAll('.detail__settings button')).find((button) => button.textContent?.includes('Архивировать')) as HTMLButtonElement;
      archiveButton.click();
      fixture.detectChanges();
      expect(component.pendingConfirm()).toEqual({ walletId: 'w-2', action: 'archive' });

      component.confirmPendingAction();
      expect(component.pendingConfirm()).not.toBeNull();
      httpMock.expectOne(`${api}/wallets/w-2/archive`).flush(null);
      fixture.detectChanges();

      expect(component.pendingConfirm()).toBeNull();
      expect(component.successMessage()).toBe('Кошелек архивирован');
      expect(component.walletDetailNotice()).toBeNull();
      expect(component.narrowDetailOpen()).toBe(false);
      // The list, the free funds and the drawer itself are re-read.
      httpMock.match(() => true);
    });

    it('a failed «Сделать основным» from the drawer is shown in the drawer, not on the page under it (C1)', () => {
      const fixture = create();
      const component = fixture.componentInstance;
      openDetail(fixture);
      component.onDetailAction({ action: 'primary', wallet: second });
      httpMock
        .expectOne(`${api}/wallets/w-2/set-primary`)
        .flush({ title: 'Conflict', status: 409, detail: 'Нельзя назначить основным архивный кошелек.' }, { status: 409, statusText: 'Conflict' });
      fixture.detectChanges();

      expect(component.actionError()).toBeNull();
      const settings = (fixture.nativeElement as HTMLElement).querySelector('app-wallet-detail .detail__section--settings');
      expect(settings?.querySelector('[role="alert"]')?.textContent).toContain('Нельзя назначить основным архивный кошелек.');
    });

    it('a successful «Сделать основным» from the drawer is said in the drawer; from a card — by the page toast', () => {
      const fixture = create();
      const component = fixture.componentInstance;
      component.setPrimary(second);
      httpMock.expectOne(`${api}/wallets/w-2/set-primary`).flush(null);
      expect(component.successMessage()).toBe('Кошелек назначен основным');
      expect(component.walletDetailNotice()).toBeNull();
      httpMock.match(() => true);
      component.successMessage.set(null);

      openDetail(fixture);
      component.onDetailAction({ action: 'primary', wallet: second });
      httpMock.expectOne(`${api}/wallets/w-2/set-primary`).flush(null);
      expect(component.walletDetailNotice()).toBe('Кошелек назначен основным');
      expect(component.successMessage()).toBeNull();
      httpMock.match(() => true);
    });

    it('«Добавить счёт» and «Изменить» started from the drawer report their success in the drawer', () => {
      const fixture = create();
      const component = fixture.componentInstance;
      openDetail(fixture);

      component.onDetailAction({ action: 'add-account', wallet: second });
      component.accountForm.patchValue({ currencyCode: 'EUR', initialBalanceAmount: '0', accountingStartDate: '2026-09-01' });
      component.submitAddAccount();
      httpMock.expectOne(`${api}/wallets/w-2/accounts`).flush({});
      expect(component.accountActionNotice()).toBe('Счёт EUR добавлен в «Наличные»');
      expect(component.successMessage()).toBeNull();
      httpMock.match(() => true);

      component.onDetailAction({ action: 'edit', wallet: second });
      component.editForm.controls.name.setValue('Наличные 2');
      component.submitEdit();
      httpMock.expectOne((r) => r.url === `${api}/wallets/w-2` && r.method === 'PATCH').flush({ ...second, name: 'Наличные 2' });
      expect(component.walletDetailNotice()).toBe('Кошелек сохранён');
      expect(component.successMessage()).toBeNull();
      httpMock.match(() => true);
    });

    it('deleting the wallet from its drawer closes the drawer and says so on the page', () => {
      const fixture = create();
      const component = fixture.componentInstance;
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
      openDetail(fixture);
      component.onDetailAction({ action: 'delete', wallet: second });
      component.confirmPendingAction();
      httpMock.expectOne(`${api}/wallets/w-2`).flush(null, { status: 204, statusText: 'No Content' });

      expect(navigate).toHaveBeenCalledWith([], expect.objectContaining({ queryParams: { wallet: null } }));
      expect(component.successMessage()).toBe('Кошелек удалён');
      httpMock.match(() => true);
    });

    it('#163: closing the drawer keeps the selection (?wallet= stays) and the list under it', () => {
      const fixture = create();
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
      openDetail(fixture);
      fixture.componentInstance.closeDetail();
      fixture.detectChanges();
      expect(navigate).not.toHaveBeenCalled();
      expect(fixture.componentInstance.narrowDetailOpen()).toBe(false);
      expect(fixture.componentInstance.selectedWalletId()).toBe('w-2');
      expect((fixture.nativeElement as HTMLElement).querySelector('app-wallet-detail')).toBeNull();
    });
  });

  describe('unsaved changes', () => {
    it('«Отмена» of a dirty create form asks first; «Продолжить заполнение» keeps the input', () => {
      const fixture = create();
      const component = fixture.componentInstance;
      component.openForm();
      component.form.controls.name.setValue('Новый');
      component.form.markAsDirty();

      component.requestCancel('create');
      expect(component.discardTarget()).toBe('create');
      expect(component.isFormOpen()).toBe(true);

      component.continueEditing();
      expect(component.form.controls.name.value).toBe('Новый');

      component.requestCancel('create');
      component.confirmDiscard();
      expect(component.isFormOpen()).toBe(false);
    });

    it('Escape on a dirty edit drawer is prevented and asks; a clean one just closes', () => {
      const fixture = create();
      const component = fixture.componentInstance;
      component.openEditForm(second);
      const clean = new Event('cancel', { cancelable: true });
      component.onFormDismissRequested(clean, 'edit');
      expect(clean.defaultPrevented).toBe(false);
      expect(component.editingWallet()).toBeNull();

      component.openEditForm(second);
      component.editForm.markAsDirty();
      const dirty = new Event('cancel', { cancelable: true });
      component.onFormDismissRequested(dirty, 'edit');
      expect(dirty.defaultPrevented).toBe(true);
      expect(component.discardTarget()).toBe('edit');
    });
  });

  describe('view helpers', () => {
    it('applies only a valid #RRGGBB wallet colour', () => {
      expect(walletAccentColor('#3366CC')).toBe('#3366CC');
      expect(walletAccentColor('red')).toBeNull();
      expect(walletAccentColor('url(x)')).toBeNull();
      expect(walletAccentColor(null)).toBeNull();
    });

    it('maps allowlisted icon ids and falls back for older free-text values', () => {
      expect(walletIcon('cash')).toBe('cash');
      expect(walletIcon('🐷')).toBe('wallet');
      expect(isLegacyIcon('🐷')).toBe(true);
      expect(isLegacyIcon('card')).toBe(false);
      expect(isLegacyIcon(null)).toBe(false);
    });
  });
});
