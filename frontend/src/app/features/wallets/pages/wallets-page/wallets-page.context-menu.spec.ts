import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { FreeFunds } from '../../../../data-access/reporting/reporting-api.models';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { drainReservePositions } from './wallets-page.testing';
import { WalletsComponent } from './wallets-page.component';
import { walletContextMenuEntries } from '../../wallets.models';
import { isContextMenuSeparator } from '@shared/ui/context-menu/context-menu.models';

const api = environment.apiBaseUrl;
const usd = (amount: string) => ({ amount, currencyId: 'c-usd' });
const page = <T>(data: T[]) => ({ data, pagination: { nextCursor: null, hasMore: false } });

const account = (walletId: string, currencyId: string, amount: string): Wallet['accounts'][number] => ({
  id: walletId,
  walletId,
  currencyId,
  initialBalance: { amount: '0', currencyId },
  currentBalance: { amount, currencyId },
  accountingStartDate: '2026-01-01',
  hasHistory: false,
  isArchived: false,
  createdAt: '',
});

const card: Wallet = {
  id: 'w-1',
  name: 'Карта',
  walletTypeId: 'wt-1',
  purposeDescription: null,
  displayCurrencyId: 'c-usd',
  primaryAccountId: 'w-1',
  balanceRatesAsOfDate: null,
  excludedAccountIds: [],
  accounts: [account('w-1', 'c-usd', '100.00')],
  accountingStartDate: '2026-01-01',
  currentBalance: usd('100.00'),
  includeInTotal: true,
  isPrimary: true,
  isArchived: false,
  displayOrder: 0,
  color: null,
  icon: null,
  createdAt: '',
  updatedAt: '',
};
const cash: Wallet = { ...card, id: 'w-2', name: 'Наличные', isPrimary: false, displayOrder: 1, accounts: [account('w-2', 'c-usd', '100.00')] };
const euro: Wallet = {
  ...card,
  id: 'w-3',
  name: 'Евро',
  isPrimary: false,
  displayOrder: 2,
  displayCurrencyId: 'c-eur',
  currentBalance: { amount: '10.00', currencyId: 'c-eur' },
  accounts: [account('w-3', 'c-eur', '10.00')],
};

const funds: FreeFunds = {
  actualAmount: usd('200.00'),
  reservedAmount: usd('0'),
  freeAmount: usd('200.00'),
  deficitAmount: usd('0'),
  ratesAsOfDate: '2026-09-01',
  rateSource: 'test',
  rates: [],
  excludedWallets: [],
  excludedAccounts: [],
  wallets: [],
};

/** Issue #65 §2: the wallet context menu — right click, touch long press, ContextMenu key / Shift+F10. */
describe('WalletsComponent — wallet context menu', () => {
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;
  let router: Router;
  let params: BehaviorSubject<ReturnType<typeof convertToParamMap>>;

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
    router = TestBed.inject(Router);
  });

  afterEach(() => {
    drainReservePositions(httpMock);
    httpMock.verify();
    vi.useRealTimers();
  });

  function create(wallets: Wallet[] = [card, cash, euro]): ComponentFixture<WalletsComponent> {
    const fixture = TestBed.createComponent(WalletsComponent);
    // A narrow content area: the list and the detail drawer (the split layout of #163 is covered by wallets-page.layout.spec.ts).
    fixture.componentInstance.contentWidth.set(600);
    fixture.detectChanges();
    httpMock.expectOne(`${api}/reporting/free-funds`).flush(funds);
    httpMock.expectOne((r) => r.url === `${api}/wallets`).flush(page(wallets));
    httpMock.expectOne((r) => r.url === `${api}/wallet-types`).flush(page([{ id: 'wt-1', name: 'Карта', isActive: true }]));
    httpMock.expectOne((r) => r.url === `${api}/currencies`).flush(page([{ id: 'c-usd', code: 'USD', name: 'US Dollar' }, { id: 'c-eur', code: 'EUR', name: 'Euro' }]));
    httpMock.expectOne(`${api}/currencies/available`).flush([]);
    fixture.detectChanges();
    return fixture;
  }

  const cardOf = (fixture: ComponentFixture<unknown>, walletId: string) =>
    (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>(`.wallet-card[data-wallet-id="${walletId}"]`)!;
  const menuOf = (fixture: ComponentFixture<unknown>) => (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>('app-context-menu');
  const labels = (menu: HTMLElement) => Array.from(menu.querySelectorAll('[role="menuitem"] .app-context-menu__label')).map((el) => el.textContent?.trim());
  const item = (menu: HTMLElement, label: string) =>
    Array.from(menu.querySelectorAll<HTMLButtonElement>('[role="menuitem"]')).find((el) => el.querySelector('.app-context-menu__label')?.textContent?.trim() === label)!;

  function rightClick(fixture: ComponentFixture<WalletsComponent>, walletId: string): MouseEvent {
    const target = cardOf(fixture, walletId).querySelector('.wallet-card__balance') ?? cardOf(fixture, walletId);
    const event = new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 20, clientY: 30 });
    target.dispatchEvent(event);
    fixture.detectChanges();
    return event;
  }

  const pointer = (type: string, x: number, pointerType = 'touch') =>
    new PointerEvent(type, { bubbles: true, cancelable: true, pointerId: 7, pointerType, button: 0, clientX: x, clientY: 10 });

  it('right click opens the menu instead of the system one: six actions in order, a separator before «Архивировать»', () => {
    const fixture = create();
    const event = rightClick(fixture, 'w-2');
    expect(event.defaultPrevented).toBe(true);
    const menu = menuOf(fixture)!;
    expect(menu.getAttribute('role')).toBe('menu');
    expect(menu.getAttribute('aria-label')).toBe('Действия с кошельком «Наличные»');
    expect(labels(menu)).toEqual(['Добавить трату', 'Добавить доход', 'Изменить остаток', 'Добавить счёт', 'История', 'Архивировать']);
    const children = Array.from(menu.children).map((el) => el.getAttribute('role'));
    expect(children).toEqual(['menuitem', 'menuitem', 'menuitem', 'menuitem', 'menuitem', 'separator', 'menuitem']);
    expect(menu.querySelectorAll('[aria-disabled="true"]').length).toBe(0);
  });

  it.each([
    ['Добавить трату', { create: 'operation', kind: 'Expense', walletId: 'w-2' }],
    ['Добавить доход', { create: 'operation', kind: 'Income', walletId: 'w-2' }],
    ['Изменить остаток', { create: 'stated-balance', walletId: 'w-2' }],
    ['История', { walletId: 'w-2' }],
  ])('«%s» opens the existing form / filter of /operations with this wallet', (label, queryParams) => {
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    const fixture = create();
    rightClick(fixture, 'w-2');
    item(menuOf(fixture)!, label).click();
    fixture.detectChanges();
    expect(navigate).toHaveBeenCalledWith(['/operations'], { queryParams });
    expect(menuOf(fixture)).toBeNull();
  });

  it('«Добавить счёт» opens the add-account dialog of this wallet', () => {
    const fixture = create();
    rightClick(fixture, 'w-3');
    item(menuOf(fixture)!, 'Добавить счёт').click();
    fixture.detectChanges();
    expect(fixture.componentInstance.addingAccountWallet()?.id).toBe('w-3');
  });

  it('«Архивировать» asks for the existing confirmation; nothing is sent before it', () => {
    const fixture = create();
    rightClick(fixture, 'w-2');
    item(menuOf(fixture)!, 'Архивировать').click();
    fixture.detectChanges();
    expect(fixture.componentInstance.pendingConfirm()).toEqual({ walletId: 'w-2', action: 'archive' });
    httpMock.expectNone((r) => r.url.includes('/archive'));
  });

  it('the primary wallet: «Архивировать» is disabled with the reason and does nothing', () => {
    const fixture = create();
    rightClick(fixture, 'w-1');
    const archive = item(menuOf(fixture)!, 'Архивировать');
    expect(archive.getAttribute('aria-disabled')).toBe('true');
    expect(archive.textContent).toContain('Основной кошелёк нельзя архивировать');
    archive.click();
    fixture.detectChanges();
    expect(fixture.componentInstance.pendingConfirm()).toBeNull();
    expect(menuOf(fixture)).not.toBeNull();
  });

  it('an archived wallet: only «История» is available, the rest explain why', () => {
    const entries = walletContextMenuEntries({ isArchived: true, isPrimary: false }).filter((entry) => !isContextMenuSeparator(entry));
    expect(entries.map((entry) => ('label' in entry ? [entry.label, !!entry.disabled] : null))).toEqual([
      ['Добавить трату', true],
      ['Добавить доход', true],
      ['Изменить остаток', true],
      ['Добавить счёт', true],
      ['История', false],
      ['Архивировать', true],
    ]);
    expect(entries.every((entry) => !('disabled' in entry) || !entry.disabled || !!entry.disabledReason)).toBe(true);
  });

  it('touch long press (500 ms) opens the menu for any wallet, a single one too; a move before it is a scroll', () => {
    vi.useFakeTimers();
    const fixture = create([card]);
    const target = cardOf(fixture, 'w-1');
    target.dispatchEvent(pointer('pointerdown', 10));
    vi.advanceTimersByTime(499);
    expect(fixture.componentInstance.walletContextMenu()).toBeNull();
    target.dispatchEvent(pointer('pointermove', 40));
    vi.advanceTimersByTime(100);
    expect(fixture.componentInstance.walletContextMenu()).toBeNull();

    target.dispatchEvent(pointer('pointerdown', 10));
    vi.advanceTimersByTime(500);
    fixture.detectChanges();
    expect(fixture.componentInstance.walletContextMenu()?.walletId).toBe('w-1');
    target.dispatchEvent(pointer('pointerup', 10));
    // The browser's own contextmenu of the same press does not reopen or close it.
    const native = new MouseEvent('contextmenu', { bubbles: true, cancelable: true });
    target.dispatchEvent(native);
    expect(native.defaultPrevented).toBe(true);
    expect(fixture.componentInstance.walletContextMenu()?.walletId).toBe('w-1');
  });

  it('the mouse does not start a long press', () => {
    vi.useFakeTimers();
    const fixture = create();
    const target = cardOf(fixture, 'w-2');
    target.dispatchEvent(pointer('pointerdown', 10, 'mouse'));
    vi.advanceTimersByTime(1000);
    expect(fixture.componentInstance.walletContextMenu()).toBeNull();
    target.dispatchEvent(pointer('pointerup', 10, 'mouse'));
  });

  it('Shift+F10 on the focused card opens the menu under it; Escape closes it and returns focus', async () => {
    const fixture = create();
    const link = cardOf(fixture, 'w-2').querySelector<HTMLElement>('.wallet-card__link')!;
    link.focus();
    const key = new KeyboardEvent('keydown', { key: 'F10', shiftKey: true, bubbles: true, cancelable: true });
    link.dispatchEvent(key);
    fixture.detectChanges();
    expect(key.defaultPrevented).toBe(true);
    const menu = menuOf(fixture)!;
    expect(menu).not.toBeNull();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(document.activeElement?.getAttribute('data-menu-item')).toBe('add-expense');
    menu.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true }));
    fixture.detectChanges();
    expect(menuOf(fixture)).toBeNull();
    expect(document.activeElement).toBe(link);
  });

  it('the «···» menu keeps working and closes the context menu', () => {
    const fixture = create();
    rightClick(fixture, 'w-2');
    fixture.componentInstance.toggleWalletMenu('w-2');
    fixture.detectChanges();
    expect(menuOf(fixture)).toBeNull();
    expect(fixture.componentInstance.openMenuWalletId()).toBe('w-2');
  });

  it.each([
    ['add-account', (fixture: ComponentFixture<WalletsComponent>) => expect(fixture.componentInstance.addingAccountWallet()?.id).toBe('w-3')],
    ['archive', (fixture: ComponentFixture<WalletsComponent>) => expect(fixture.componentInstance.pendingConfirm()).toEqual({ walletId: 'w-3', action: 'archive' })],
  ])('`?walletAction=%s&walletId=` (the menu of the Dashboard) runs the same command once the wallets are loaded', (action, check) => {
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    params.next(convertToParamMap({ walletAction: action, walletId: 'w-3' }));
    const fixture = create();
    check(fixture);
    expect(navigate).toHaveBeenCalledWith([], expect.objectContaining({ queryParams: { walletAction: null, walletId: null }, replaceUrl: true }));
    httpMock.expectNone((r) => r.url.includes('/archive'));
  });

  it('the wallet detail header asks for the menu: the same entries, rendered inside the detail drawer', () => {
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    const fixture = create();
    const component = fixture.componentInstance;
    component.onDetailContextMenu({ wallet: card, request: { x: 10, y: 10, returnFocus: null } });
    const menu = component.walletContextMenu();
    expect(menu?.inDetail).toBe(true);
    expect(menu?.entries).toEqual(walletContextMenuEntries(card));
    component.onWalletContextSelect('w-1', 'add-income', card);
    expect(navigate).toHaveBeenCalledWith(['/operations'], { queryParams: { create: 'operation', kind: 'Income', walletId: 'w-1' } });
  });
});
