import { HttpClientTestingModule, HttpTestingController, TestRequest } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { vi } from 'vitest';
import { environment } from '../../../../../environments/environment';
import { FreeFunds, WalletFreeFunds } from '../../../../data-access/reporting/reporting-api.models';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { Fund } from '../../../../data-access/funds/funds-api.models';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { walletShare } from '../../wallets.models';
import { WalletsComponent } from './wallets-page.component';
import { reservePositionView } from '@shared/ui/reserve-positions/reserve-position-view';

const api = environment.apiBaseUrl;
const usd = (amount: string) => ({ amount, currencyId: 'c-usd' });
const eur = (amount: string) => ({ amount, currencyId: 'c-eur' });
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
  currentBalance: usd('1000.00'),
  includeInTotal: true,
  isPrimary: true,
  isArchived: false,
  displayOrder: 1,
  color: null,
  icon: null,
  createdAt: '',
  updatedAt: '',
};
const second: Wallet = { ...base, id: 'w-2', name: 'Наличные', isPrimary: false, displayOrder: 2, currentBalance: usd('340.00') };
const third: Wallet = { ...base, id: 'w-3', name: 'Копилка', isPrimary: false, displayOrder: 3, currentBalance: usd('0.00') };

const walletFunds = (wallet: Wallet, balance: string, reserved: string, free: string, deficit = '0'): WalletFreeFunds => ({
  walletId: wallet.id,
  displayCurrencyId: 'c-usd',
  includeInTotal: wallet.includeInTotal,
  isPrimary: wallet.isPrimary,
  balance: usd(balance),
  reserved: usd(reserved),
  free: usd(free),
  deficit: usd(deficit),
  accounts: [],
  excludedAccountIds: [],
});

const funds: FreeFunds = {
  actualAmount: usd('1340.00'),
  reservedAmount: usd('675.00'),
  freeAmount: usd('670.00'),
  deficitAmount: usd('5.00'),
  ratesAsOfDate: '2026-09-01',
  rateSource: 'test',
  rates: [],
  excludedWallets: [],
  excludedAccounts: [],
  wallets: [walletFunds(base, '1000.00', '330.00', '670.00'), walletFunds(second, '340.00', '345.00', '-5.00', '5.00'), walletFunds(third, '0.00', '0', '0.00')],
};

/** The fund of #163's numbers: 300 EUR reserved on the whole of w-1 (covered) and of w-2 (5 USD short), one pair without a rate. */
const fund: Fund = {
  id: 'f-1',
  name: 'Отпуск',
  currencyId: 'c-eur',
  targetAmount: eur('1000.00'),
  reserved: eur('600.00'),
  spent: eur('0'),
  progress: '0.6',
  remaining: eur('1000.00'),
  toReserve: eur('400.00'),
  allocations: [
    {
      id: 'a-1',
      walletId: 'w-1',
      accountId: null,
      amount: eur('300.00'),
      convertedAmount: eur('300.00'),
      deficit: eur('0'),
      coverage: [{ accountId: 'w-1', amount: usd('330.00'), positionAmount: eur('300.00') }],
      missingRates: [],
    },
    {
      id: 'a-2',
      walletId: 'w-2',
      accountId: null,
      amount: eur('300.00'),
      convertedAmount: eur('300.00'),
      deficit: eur('4.35'),
      coverage: [{ accountId: 'w-2', amount: usd('340.00'), positionAmount: eur('295.65') }],
      missingRates: [{ fromCurrencyId: 'c-eur', toCurrencyId: 'c-gbp', amount: eur('10.00') }],
    },
  ],
} as unknown as Fund;

/** Issue #163: the list + one detail panel (wide content), the selection rules, the panel content. */
describe('WalletsComponent — list and detail panel (#163)', () => {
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
    // The panel's own reads (the detail of the selected wallet) are not the subject of every test.
    httpMock.match(() => true).filter((req) => !req.cancelled).forEach((req) => req.flush(page([])));
  });

  function create(options: { wallets?: Wallet[]; fundsPage?: Fund[]; width?: number } = {}): ComponentFixture<WalletsComponent> {
    const fixture = TestBed.createComponent(WalletsComponent);
    fixture.componentInstance.contentWidth.set(options.width ?? 1200);
    fixture.detectChanges();
    httpMock.expectOne(`${api}/reporting/free-funds`).flush(funds);
    httpMock.expectOne((r) => r.url === `${api}/funds`).flush(page(options.fundsPage ?? [fund]));
    httpMock.expectOne((r) => r.url === `${api}/wallets`).flush(page(options.wallets ?? [base, second, third]));
    httpMock.expectOne((r) => r.url === `${api}/wallet-types`).flush(page([{ id: 'wt-1', name: 'Карта', isActive: true }]));
    httpMock
      .expectOne((r) => r.url === `${api}/currencies`)
      .flush(page([{ id: 'c-usd', code: 'USD', name: 'US Dollar' }, { id: 'c-eur', code: 'EUR', name: 'Euro' }, { id: 'c-gbp', code: 'GBP', name: 'Pound' }]));
    httpMock.expectOne(`${api}/currencies/available`).flush([]);
    fixture.detectChanges();
    return fixture;
  }

  /** The requests of the panel's detail of `wallet` (the wallet itself, its history, its operations). */
  function detailRequests(wallet: Wallet): { wallet: TestRequest; history: TestRequest; operations: TestRequest } {
    httpMock.match((r) => r.url === `${api}/operation-types/tree`).forEach((req) => req.flush(page([])));
    return {
      wallet: httpMock.expectOne(`${api}/wallets/${wallet.id}`),
      history: httpMock.expectOne((r) => r.url === `${api}/wallets/${wallet.id}/display-balance-history`),
      operations: httpMock.expectOne((r) => r.url === `${api}/operations` && r.params.get('walletId') === wallet.id),
    };
  }

  function loadDetail(fixture: ComponentFixture<WalletsComponent>, wallet: Wallet): HTMLElement {
    const requests = detailRequests(wallet);
    requests.wallet.flush(wallet);
    requests.history.flush(page([]));
    requests.operations.flush(page([]));
    fixture.detectChanges();
    return panel(fixture)!;
  }

  const host = (fixture: ComponentFixture<unknown>) => fixture.nativeElement as HTMLElement;
  const panel = (fixture: ComponentFixture<unknown>) => host(fixture).querySelector<HTMLElement>('[data-wallet-panel]');
  const selectedRows = (fixture: ComponentFixture<unknown>) =>
    Array.from(host(fixture).querySelectorAll('[data-wallet-card]'))
      .filter((row) => row.className.includes('--selected'))
      .map((row) => row.getAttribute('data-wallet-id'));
  const text = (element: Element | null) => (element?.textContent ?? '').replace(/\s+/g, ' ');
  /** A figure of a reserve position of the shared list (`app-reserve-positions`: `[data-label] dd`). */
  const value = (position: Element, label: string) => text(position.querySelector(`[data-label="${label}"] dd`)).trim();
  /** «dt dd» of a figure: the term and the amount are separate cells. */
  const cells = (node: Element) => Array.from(node.querySelectorAll('dt, dd')).map((cell) => text(cell).trim()).join(' ');

  it('on entry selects the first visible wallet and shows it in the one panel beside the list (no drawer)', () => {
    const fixture = create();
    expect(fixture.componentInstance.splitLayout()).toBe(true);
    expect(fixture.componentInstance.selectedWalletId()).toBe('w-1');
    expect(selectedRows(fixture)).toEqual(['w-1']);
    const detail = loadDetail(fixture, base);
    expect(detail.querySelectorAll('app-wallet-detail')).toHaveLength(1);
    expect(text(detail.querySelector('.detail__name'))).toContain('Основной');
    expect(host(fixture).querySelector('dialog[open]')).toBeNull();
    // No duplicate card grid: the list holds compact rows only.
    expect(host(fixture).querySelector('.wallets-grid')).toBeNull();
  });

  it('?wallet= selects that wallet; an unknown or vanished id falls back to the first available one', () => {
    const fixture = create();
    params.next(convertToParamMap({ wallet: 'w-2' }));
    fixture.detectChanges();
    expect(fixture.componentInstance.selectedWalletId()).toBe('w-2');
    expect(selectedRows(fixture)).toEqual(['w-2']);

    params.next(convertToParamMap({ wallet: 'w-404' }));
    fixture.detectChanges();
    expect(fixture.componentInstance.selectedWalletId()).toBe('w-1');
  });

  it('keeps the selection by id across a refresh of the list, and picks the first one when the selected wallet is gone', () => {
    const fixture = create();
    params.next(convertToParamMap({ wallet: 'w-3' }));
    fixture.detectChanges();
    const component = fixture.componentInstance;

    // A refresh with another order keeps the same wallet (by id, not by position).
    component.wallets.set([third, second, base].map((wallet, index) => ({ ...wallet, displayOrder: index })));
    fixture.detectChanges();
    expect(component.selectedWalletId()).toBe('w-3');

    // The selected wallet disappears (archived elsewhere): the first visible one is selected.
    component.wallets.set([base, second]);
    fixture.detectChanges();
    expect(component.selectedWalletId()).toBe('w-1');
    expect(selectedRows(fixture)).toEqual(['w-1']);
  });

  it('an empty list has no detail panel', () => {
    const fixture = create({ wallets: [] });
    expect(fixture.componentInstance.selectedWalletId()).toBeNull();
    expect(panel(fixture)).toBeNull();
    expect(host(fixture).querySelector('app-wallet-detail')).toBeNull();
  });

  it('a quick switch A → B never shows the late answer of A (its requests are cancelled)', () => {
    const fixture = create();
    const first = detailRequests(base);
    params.next(convertToParamMap({ wallet: 'w-2' }));
    fixture.detectChanges();
    expect(first.wallet.cancelled).toBe(true);
    expect(first.history.cancelled).toBe(true);
    expect(first.operations.cancelled).toBe(true);
    const detail = loadDetail(fixture, second);
    expect(text(detail.querySelector('.detail__name'))).toContain('Наличные');
    expect(text(detail)).not.toContain('Основной кошелёк');
  });

  it('ArrowDown on a focused row selects and focuses the next one (replaceUrl), without opening a drawer', () => {
    const fixture = create({ width: 600 });
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const link = host(fixture).querySelector<HTMLElement>('[data-wallet-id="w-1"] a[href]')!;
    link.focus();
    link.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true }));
    expect(navigate).toHaveBeenCalledWith([], expect.objectContaining({ queryParams: { wallet: 'w-2' }, replaceUrl: true }));
    expect(document.activeElement).toBe(host(fixture).querySelector('[data-wallet-id="w-2"] a[href]'));
    params.next(convertToParamMap({ wallet: 'w-2' }));
    fixture.detectChanges();
    expect(fixture.componentInstance.selectedWalletId()).toBe('w-2');
    expect(fixture.componentInstance.narrowDetailOpen()).toBe(false);
  });

  it('narrow: a tap on a row opens the detail over the list; closing it keeps the selection and returns focus to the row', async () => {
    const fixture = create({ width: 600 });
    expect(panel(fixture)).toBeNull();
    params.next(convertToParamMap({ wallet: 'w-2' }));
    host(fixture).querySelector<HTMLElement>('[data-wallet-id="w-2"] .wallet-card__name')!.click();
    fixture.detectChanges();
    expect(fixture.componentInstance.narrowDetailOpen()).toBe(true);
    expect(fixture.componentInstance.shownDetailWalletId()).toBe('w-2');
    fixture.componentInstance.closeDetail();
    await Promise.resolve();
    fixture.detectChanges();
    expect(fixture.componentInstance.selectedWalletId()).toBe('w-2');
    expect(document.activeElement).toBe(host(fixture).querySelector('[data-wallet-id="w-2"] a[href]'));
  });

  it('narrow: the browser back to /wallets without ?wallet= closes the overlay', () => {
    const fixture = create({ width: 600 });
    params.next(convertToParamMap({ wallet: 'w-2' }));
    fixture.detectChanges();
    expect(fixture.componentInstance.narrowDetailOpen()).toBe(true);
    params.next(convertToParamMap({}));
    fixture.detectChanges();
    expect(fixture.componentInstance.narrowDetailOpen()).toBe(false);
    expect(fixture.componentInstance.selectedWalletId()).toBe('w-1');
  });

  it('the «···» trigger opens the menu, not the detail', () => {
    const fixture = create({ width: 600 });
    host(fixture).querySelector<HTMLElement>('[data-wallet-menu-trigger="w-2"]')!.click();
    fixture.detectChanges();
    expect(fixture.componentInstance.narrowDetailOpen()).toBe(false);
  });

  describe('panel content (#161, ADR-0032)', () => {
    it('1000 USD with 300 EUR reserved on the whole wallet: reserve 330, free 670; the position shows nominal and equivalent', () => {
      const fixture = create();
      const detail = loadDetail(fixture, base);
      const lines = text(detail.querySelector('.detail__lines'));
      expect(lines).toContain('Резерв');
      expect(lines).toContain('330.00 USD');
      expect(lines).toContain('Свободно');
      expect(lines).toContain('670.00 USD');
      expect(lines).not.toContain('Дефицит');
      expect(detail.querySelector('[data-testid="primary-wallet"]')).not.toBeNull();

      // The shared list of the fund card (#161), not a rendering of its own.
      const position = detail.querySelector('app-reserve-positions li[data-allocation-id="a-1"]')!;
      expect(text(position.querySelector('.reserve-position__label')).trim()).toBe('Отпуск · весь кошелёк');
      expect(value(position, 'Номинал')).toBe('300.00 EUR');
      expect(value(position, 'Покрыто')).toBe('330.00 USD (300.00 EUR)');
      expect(position.querySelector('[data-label="Эквивалент"]')).toBeNull();
      expect(position.querySelector('[data-label="Не хватает"]')).toBeNull();
    });

    it('340 USD under the same reserve: a deficit of 5 USD, the uncovered part and the missing rate pair with its amount', () => {
      const fixture = create();
      params.next(convertToParamMap({ wallet: 'w-2' }));
      fixture.detectChanges();
      const detail = loadDetail(fixture, second);
      const lines = text(detail.querySelector('.detail__lines'));
      expect(lines).toContain('Дефицит обеспечения');
      expect(lines).toContain('5.00 USD');
      expect(lines).toContain('-5.00 USD');
      expect(detail.querySelector('[data-testid="primary-wallet"]')).toBeNull();

      const position = detail.querySelector('app-reserve-positions li[data-allocation-id="a-2"]')!;
      expect(value(position, 'Покрыто')).toBe('340.00 USD (295.65 EUR)');
      expect(value(position, 'Не хватает')).toBe('4.35 EUR');
      expect(text(position.querySelector('[data-label="Нет курса"] dt')).trim()).toBe('Нет курса EUR → GBP');
      expect(value(position, 'Нет курса')).toBe('10.00 EUR');
      // Only the positions of the selected wallet.
      expect(detail.querySelector('[data-allocation-id="a-1"]')).toBeNull();
    });

    it('shows every figure of a position exactly as the fund card mapping builds it (one source: reservePositionView)', () => {
      const fixture = create();
      params.next(convertToParamMap({ wallet: 'w-2' }));
      fixture.detectChanges();
      const detail = loadDetail(fixture, second);
      const codes: Record<string, string> = { 'c-usd': 'USD', 'c-eur': 'EUR', 'c-gbp': 'GBP' };
      const expected = reservePositionView(fund.allocations[1], fund.currencyId, 'Отпуск · весь кошелёк', (id) => codes[id] ?? '');
      const position = detail.querySelector('app-reserve-positions li[data-allocation-id="a-2"]')!;
      expect(text(position.querySelector('.reserve-position__label')).trim()).toBe(expected.label);
      expect(value(position, 'Номинал')).toBe(expected.nominalText);
      expect(value(position, 'Покрыто')).toBe(expected.coveredText!);
      expect(value(position, 'Не хватает')).toBe(expected.deficitText!);
      expect(Array.from(position.querySelectorAll('[data-label="Нет курса"]')).map((node) => cells(node))).toEqual(
        expected.missingRates.map((pair) => `Нет курса ${pair.pairText} ${pair.amountText}`),
      );
    });

    it('shows the share of the total for an included wallet of the total currency', () => {
      const fixture = create();
      const detail = loadDetail(fixture, base);
      const lines = text(detail.querySelector('.detail__lines'));
      expect(lines).toContain('Доля общего баланса');
      expect(lines).toContain('74.6%');
      expect(lines).toContain('Остальные кошельки');
      expect(lines).toContain('340.00 USD');
    });
  });

  describe('walletShare', () => {
    const format = (value: { amount: string }) => `${value.amount} USD`;
    const entry = funds.wallets[0];

    it('is floor(balance / total) to a tenth of a percent with the rest of the total', () => {
      expect(walletShare(funds, entry, format)).toEqual({ percentText: '74.6%', percent: 74.6, restText: '340.00 USD' });
    });

    it('is hidden for an excluded wallet, an incomplete total, another currency, a zero total or a negative balance', () => {
      expect(walletShare(funds, { ...entry, includeInTotal: false }, format)).toBeNull();
      expect(walletShare({ ...funds, excludedWallets: [{ walletId: 'w-9', reason: 'NoRate' }] }, entry, format)).toBeNull();
      expect(walletShare({ ...funds, excludedAccounts: [{ walletId: 'w-9', accountId: 'a-9', reason: 'NoRate' }] } as FreeFunds, entry, format)).toBeNull();
      expect(walletShare(funds, { ...entry, excludedAccountIds: ['a-9'] }, format)).toBeNull();
      expect(walletShare(funds, { ...entry, displayCurrencyId: 'c-eur', balance: eur('1000.00') }, format)).toBeNull();
      expect(walletShare({ ...funds, actualAmount: usd('0') }, { ...entry, balance: usd('0') }, format)).toBeNull();
      expect(walletShare(funds, { ...entry, balance: usd('-1.00') }, format)).toBeNull();
    });
  });
});
