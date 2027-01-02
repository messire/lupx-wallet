import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { FreeFunds } from '../../../../data-access/reporting/reporting-api.models';
import { Wallet } from '../../../../data-access/wallets/wallets-api.models';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { TransferFormComponent } from '@shared/transfers/transfer-form/transfer-form.component';
import { drainReservePositions } from './wallets-page.testing';
import { WalletsComponent } from './wallets-page.component';
import { ThemeService } from '../../../../core/theme/theme.service';
import { TEST_DUSK, TEST_DUSK_ID, provideTestThemes } from '../../../../core/theme/theme.testing';
import { WalletCardGestureDirective } from '../../view-models/wallet-card-gesture.directive';
import { WalletsListIntent, WalletsListViewModel } from '../../view-models/wallets-list.view-model';

/**
 * A theme renderer of slot `wallets.list` with nothing of the default one: its own list and card classes, the card
 * gestures only through the shared directive. The page must find its cards by the contract alone (issue #128).
 */
@Component({
  selector: 'test-themed-wallets-list',
  standalone: true,
  imports: [WalletCardGestureDirective],
  template: `
    <ol class="themed-list">
      @for (wallet of vm().wallets; track wallet.id) {
        <li class="themed-card" [class.themed-card--target]="wallet.drag.dropTarget" [lwWalletCard]="wallet.id" (lwWalletCardIntent)="action.emit($event)">
          <a class="themed-card__name" href="#">{{ wallet.name }}</a>
        </li>
      }
    </ol>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class ThemedWalletsListComponent {
  readonly vm = input.required<WalletsListViewModel>();
  readonly action = output<WalletsListIntent>();
}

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

/** UC-16 on the wallets page: a card dropped onto another wallet opens the transfer form with both wallets chosen. */
describe('WalletsComponent — transfer by drag-and-drop', () => {
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;
  let originalElementFromPoint: typeof document.elementFromPoint;

  beforeAll(() => {
    restoreDialog = stubNativeDialog();
  });
  afterAll(() => restoreDialog());

  beforeEach(() => {
    const params = new BehaviorSubject(convertToParamMap({}));
    TestBed.configureTestingModule({
      imports: [WalletsComponent, HttpClientTestingModule],
      providers: [
        provideRouter([]),
        provideTestThemes({ ...TEST_DUSK, renderers: { 'wallets.list': () => Promise.resolve(ThemedWalletsListComponent) } }),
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
    originalElementFromPoint = document.elementFromPoint;
    localStorage.clear();
  });

  afterEach(() => {
    document.elementFromPoint = originalElementFromPoint;
    drainReservePositions(httpMock);
    httpMock.verify();
  });

  function create(wallets: Wallet[] = [card, cash, euro]): ComponentFixture<WalletsComponent> {
    const fixture = TestBed.createComponent(WalletsComponent);
    // A narrow content area: the list and the detail drawer (the split layout of #163 is covered by wallets-page.layout.spec.ts).
    fixture.componentInstance.contentWidth.set(600);
    fixture.detectChanges();
    httpMock.expectOne(`${api}/reporting/free-funds`).flush(funds);
    httpMock.expectOne((r) => r.url === `${api}/wallets`).flush(page(wallets));
    httpMock.expectOne((r) => r.url === `${api}/wallet-types`).flush(page([{ id: 'wt-1', name: 'Карта', isActive: true }]));
    httpMock.expectOne((r) => r.url === `${api}/currencies`).flush(
      page([
        { id: 'c-usd', code: 'USD', name: 'US Dollar' },
        { id: 'c-eur', code: 'EUR', name: 'Euro' },
      ]),
    );
    httpMock.expectOne(`${api}/currencies/available`).flush([]);
    fixture.detectChanges();
    return fixture;
  }

  const cardOf = (fixture: ComponentFixture<unknown>, walletId: string) =>
    (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>(`.wallet-card[data-wallet-id="${walletId}"]`)!;

  const pointer = (type: string, x: number, pointerType = 'mouse') =>
    new PointerEvent(type, { bubbles: true, cancelable: true, pointerId: 1, pointerType, button: 0, clientX: x, clientY: 10 });

  /** Drags the source card with the mouse and drops it where `elementFromPoint` points. */
  function dragAndDrop(fixture: ComponentFixture<WalletsComponent>, sourceId: string, targetId: string): void {
    const source = cardOf(fixture, sourceId);
    const target = cardOf(fixture, targetId);
    document.elementFromPoint = () => target.querySelector('.wallet-card__balance');
    source.dispatchEvent(pointer('pointerdown', 10));
    source.dispatchEvent(pointer('pointermove', 60));
    fixture.detectChanges();
    source.dispatchEvent(pointer('pointerup', 60));
    fixture.detectChanges();
  }

  it('highlights a same-currency card under the dragged one and shows a drag ghost', () => {
    const fixture = create();

    const source = cardOf(fixture, 'w-2');
    const target = cardOf(fixture, 'w-1');
    document.elementFromPoint = () => target;
    source.dispatchEvent(pointer('pointerdown', 10));
    source.dispatchEvent(pointer('pointermove', 60));
    fixture.detectChanges();

    expect(fixture.componentInstance.cardDrag()?.targetId).toBe('w-1');
    expect(target.classList).toContain('wallet-card--drop-target');
    expect(source.classList).toContain('wallet-card--drag-source');
    expect(fixture.nativeElement.querySelector('.wallet-drag-ghost').textContent).toContain('Наличные');
    expect(fixture.nativeElement.querySelector('.wallet-drag-ghost').textContent).toContain('→ Карта');

    source.dispatchEvent(pointer('pointercancel', 60));
    fixture.detectChanges();
    expect(fixture.componentInstance.cardDrag()).toBeNull();
  });

  it('opens the transfer form with both wallets chosen and creates the transfer', () => {
    const fixture = create();
    dragAndDrop(fixture, 'w-2', 'w-1');

    expect(fixture.componentInstance.transferTarget()).toEqual({ sourceId: 'w-2', targetId: 'w-1' });
    const form = fixture.debugElement.query((el) => el.componentInstance instanceof TransferFormComponent).componentInstance as TransferFormComponent;
    expect(form.form.getRawValue().sourceWalletId).toBe('w-2');
    expect(form.form.getRawValue().targetWalletId).toBe('w-1');
    // Every other wallet is a target, of any currency (ADR-0012 §3: a transfer between currencies goes at a rate).
    expect(form.targetWalletOptions().map((wallet) => wallet.id)).toEqual(['w-1', 'w-3']);

    form.form.controls.amount.setValue('25.50');
    form.submit();
    const post = httpMock.expectOne(`${api}/transfers`);
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual(
      expect.objectContaining({ sourceAccountId: 'w-2', targetWalletId: 'w-1', targetAccountId: 'w-1', amount: '25.50' }),
    );
    post.flush({});

    // Balances and free funds are re-read after the transfer.
    httpMock.expectOne((r) => r.url === `${api}/wallets`).flush(page([card, cash, euro]));
    httpMock.expectOne(`${api}/reporting/free-funds`).flush(funds);
    fixture.detectChanges();
    expect(fixture.componentInstance.transferTarget()).toBeNull();
    expect(fixture.componentInstance.successMessage()).toBe('Перевод «Наличные» → «Карта» создан');
  });

  it('shows the server error in the form and keeps it open', () => {
    const fixture = create();
    dragAndDrop(fixture, 'w-1', 'w-2');
    const form = fixture.debugElement.query((el) => el.componentInstance instanceof TransferFormComponent).componentInstance as TransferFormComponent;
    form.form.controls.amount.setValue('10');
    form.submit();
    httpMock
      .expectOne(`${api}/transfers`)
      .flush({ title: 'Недостаточно средств', status: 409 }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(fixture.componentInstance.transferTarget()).not.toBeNull();
    expect(fixture.componentInstance.transferError()).toBeTruthy();
  });

  it('a card of another currency is a valid target: a transfer between currencies goes at a rate (ADR-0012 §3)', () => {
    const fixture = create();
    const source = cardOf(fixture, 'w-1');
    const target = cardOf(fixture, 'w-3');
    document.elementFromPoint = () => target;
    source.dispatchEvent(pointer('pointerdown', 10));
    source.dispatchEvent(pointer('pointermove', 60));
    fixture.detectChanges();
    expect(target.classList).toContain('wallet-card--drop-target');
    expect(target.classList).not.toContain('wallet-card--drop-blocked');

    source.dispatchEvent(pointer('pointerup', 60));
    fixture.detectChanges();
    expect(fixture.componentInstance.transferTarget()).toEqual({ sourceId: 'w-1', targetId: 'w-3' });
    expect(fixture.componentInstance.actionError()).toBeNull();

    // К13 (ADR-0012 М21): the form opens with the default mode — «Конвертация» into the receiver's display currency,
    // so the current rate of the pair is asked for at once.
    const rate = httpMock.expectOne((r) => r.urlWithParams.startsWith(`${api}/exchange-rates/rate`));
    expect(rate.request.urlWithParams).toContain('from=c-usd');
    expect(rate.request.urlWithParams).toContain('to=c-eur');
    rate.flush({ fromCurrencyId: 'c-usd', toCurrencyId: 'c-eur', rate: '0.9232', ratesAsOfDate: '2026-12-01', source: 'Frankfurter', isCross: false });
  });

  it('dropping a card back onto itself does nothing, and the click after a drag does not open the wallet', () => {
    const fixture = create();
    const router = TestBed.inject(Router);
    const navigate = vi.spyOn(router, 'navigateByUrl');
    dragAndDrop(fixture, 'w-1', 'w-1');
    expect(fixture.componentInstance.transferTarget()).toBeNull();

    cardOf(fixture, 'w-1').querySelector<HTMLAnchorElement>('.wallet-card__link')!.click();
    expect(navigate).not.toHaveBeenCalled();
  });

  it('a plain click still opens the wallet', () => {
    const fixture = create();
    const router = TestBed.inject(Router);
    const navigate = vi.spyOn(router, 'navigateByUrl');
    const source = cardOf(fixture, 'w-1');
    source.dispatchEvent(pointer('pointerdown', 10));
    source.dispatchEvent(pointer('pointerup', 10));
    source.querySelector<HTMLAnchorElement>('.wallet-card__link')!.click();
    expect(navigate).toHaveBeenCalled();
    expect(fixture.componentInstance.cardDrag()).toBeNull();
  });

  it('captures the pointer only once a drag starts, so a plain press still clicks the link', () => {
    const fixture = create();
    const source = cardOf(fixture, 'w-2');
    const capture = vi.fn();
    (source as unknown as { setPointerCapture: (id: number) => void }).setPointerCapture = capture;
    document.elementFromPoint = () => cardOf(fixture, 'w-1');
    source.dispatchEvent(pointer('pointerdown', 10));
    expect(capture).not.toHaveBeenCalled();
    source.dispatchEvent(pointer('pointermove', 60));
    expect(capture).toHaveBeenCalledWith(1);
    source.dispatchEvent(pointer('pointercancel', 60));
  });

  it('Escape cancels a drag and still closes the card menu', () => {
    const fixture = create();
    const component = fixture.componentInstance;
    const escape = () => document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));

    const source = cardOf(fixture, 'w-2');
    document.elementFromPoint = () => cardOf(fixture, 'w-1');
    source.dispatchEvent(pointer('pointerdown', 10));
    source.dispatchEvent(pointer('pointermove', 60));
    expect(component.cardDrag()).not.toBeNull();
    escape();
    expect(component.cardDrag()).toBeNull();

    component.openMenuWalletId.set('w-1');
    escape();
    expect(component.openMenuWalletId()).toBeNull();
  });

  it('touch: a long press opens the context menu, a move after it drags the card; an early move is a scroll', () => {
    vi.useFakeTimers();
    try {
      const fixture = create();
      const source = cardOf(fixture, 'w-2');
      source.dispatchEvent(pointer('pointerdown', 10, 'touch'));
      source.dispatchEvent(pointer('pointermove', 60, 'touch'));
      vi.advanceTimersByTime(500);
      expect(fixture.componentInstance.cardDrag()).toBeNull();
      expect(fixture.componentInstance.walletContextMenu()).toBeNull();

      source.dispatchEvent(pointer('pointerdown', 10, 'touch'));
      vi.advanceTimersByTime(500);
      expect(fixture.componentInstance.walletContextMenu()?.walletId).toBe('w-2');
      expect(fixture.componentInstance.cardDrag()).toBeNull();
      source.dispatchEvent(pointer('pointermove', 40, 'touch'));
      expect(fixture.componentInstance.cardDrag()?.sourceId).toBe('w-2');
      expect(fixture.componentInstance.walletContextMenu()).toBeNull();
      source.dispatchEvent(pointer('pointercancel', 10, 'touch'));
    } finally {
      vi.useRealTimers();
    }
  });

  it('is off with a single active wallet', () => {
    const fixture = create([card]);
    expect(fixture.nativeElement.querySelector('.wallet-card--draggable')).toBeNull();
    expect(fixture.nativeElement.textContent).not.toContain('перетащите карточку');

    const source = cardOf(fixture, 'w-1');
    document.elementFromPoint = () => source;
    source.dispatchEvent(pointer('pointerdown', 10));
    source.dispatchEvent(pointer('pointermove', 60));
    expect(fixture.componentInstance.cardDrag()).toBeNull();
  });

  describe('in a theme renderer (issue #128: the drop target was looked up by the default renderer\'s class)', () => {
    const flush = async () => {
      for (let i = 0; i < 5; i++) {
        await Promise.resolve();
      }
    };

    async function createThemed(): Promise<ComponentFixture<WalletsComponent>> {
      const fixture = create();
      TestBed.inject(ThemeService).setTheme(TEST_DUSK_ID);
      fixture.detectChanges();
      await flush();
      fixture.detectChanges();
      expect((fixture.nativeElement as HTMLElement).querySelector('.wallets-grid')).toBeNull();
      expect((fixture.nativeElement as HTMLElement).querySelector('.themed-list')).not.toBeNull();
      return fixture;
    }

    const themedCard = (fixture: ComponentFixture<unknown>, walletId: string) =>
      (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>(`.themed-card[data-wallet-id="${walletId}"]`)!;

    afterEach(() => TestBed.inject(ThemeService).setTheme('indigo-glass'));

    it('a drop onto another card opens the transfer form with both wallets, the target highlighted on the way', async () => {
      const fixture = await createThemed();
      const source = themedCard(fixture, 'w-2');
      const target = themedCard(fixture, 'w-1');
      // As in a browser: the point is over the card's link, a child of the card.
      document.elementFromPoint = () => target.querySelector('.themed-card__name');
      source.dispatchEvent(pointer('pointerdown', 10));
      source.dispatchEvent(pointer('pointermove', 60));
      fixture.detectChanges();
      expect(fixture.componentInstance.cardDrag()?.targetId).toBe('w-1');
      expect(target.classList).toContain('themed-card--target');
      expect(fixture.nativeElement.querySelector('.wallet-drag-ghost').textContent).toContain('→ Карта');

      source.dispatchEvent(pointer('pointerup', 60));
      fixture.detectChanges();
      expect(fixture.componentInstance.cardDrag()).toBeNull();
      expect(fixture.componentInstance.transferTarget()).toEqual({ sourceId: 'w-2', targetId: 'w-1' });
      const form = fixture.debugElement.query((el) => el.componentInstance instanceof TransferFormComponent).componentInstance as TransferFormComponent;
      expect(form.form.getRawValue().sourceWalletId).toBe('w-2');
      expect(form.form.getRawValue().targetWalletId).toBe('w-1');
      // The click that ends the drag does not open the wallet.
      const click = new MouseEvent('click', { bubbles: true, cancelable: true });
      target.querySelector('.themed-card__name')!.dispatchEvent(click);
      expect(click.defaultPrevented).toBe(true);
    });

    it('a point outside the cards, or over a card inside a dialog, is no drop target', async () => {
      const fixture = await createThemed();
      const source = themedCard(fixture, 'w-2');
      const outside = document.createElement('div');
      document.body.appendChild(outside);
      const dialog = document.createElement('dialog');
      dialog.innerHTML = '<div data-wallet-card data-wallet-id="w-1"></div>';
      (fixture.nativeElement as HTMLElement).appendChild(dialog);
      try {
        document.elementFromPoint = () => outside;
        source.dispatchEvent(pointer('pointerdown', 10));
        source.dispatchEvent(pointer('pointermove', 60));
        expect(fixture.componentInstance.cardDrag()?.targetId).toBeNull();
        document.elementFromPoint = () => dialog.firstElementChild;
        source.dispatchEvent(pointer('pointermove', 70));
        expect(fixture.componentInstance.cardDrag()?.targetId).toBeNull();
        source.dispatchEvent(pointer('pointerup', 70));
        expect(fixture.componentInstance.transferTarget()).toBeNull();
      } finally {
        outside.remove();
        dialog.remove();
      }
    });

    it('a lost capture of the card cancels the drag; the lost implicit capture of its link does not', async () => {
      const fixture = await createThemed();
      const source = themedCard(fixture, 'w-2');
      document.elementFromPoint = () => themedCard(fixture, 'w-1');
      source.dispatchEvent(pointer('pointerdown', 10, 'mouse'));
      source.dispatchEvent(pointer('pointermove', 60, 'mouse'));
      expect(fixture.componentInstance.cardDrag()).not.toBeNull();

      source.querySelector('.themed-card__name')!.dispatchEvent(pointer('lostpointercapture', 60));
      expect(fixture.componentInstance.cardDrag()).not.toBeNull();

      source.dispatchEvent(pointer('lostpointercapture', 60));
      fixture.detectChanges();
      expect(fixture.componentInstance.cardDrag()).toBeNull();
      expect(fixture.nativeElement.querySelector('.wallet-drag-ghost')).toBeNull();
    });

    it('a pointerup that reaches only the document (the card lost the pointer) still ends the drag', async () => {
      const fixture = await createThemed();
      const source = themedCard(fixture, 'w-2');
      document.elementFromPoint = () => themedCard(fixture, 'w-1');
      source.dispatchEvent(pointer('pointerdown', 10));
      source.dispatchEvent(pointer('pointermove', 60));
      document.body.dispatchEvent(pointer('pointerup', 60));
      fixture.detectChanges();
      expect(fixture.componentInstance.cardDrag()).toBeNull();
      expect(fixture.componentInstance.transferTarget()).toEqual({ sourceId: 'w-2', targetId: 'w-1' });
    });

    it('a theme switch or a lost window focus during a drag drops it with its ghost', async () => {
      const fixture = await createThemed();
      document.elementFromPoint = () => themedCard(fixture, 'w-1');
      const start = () => {
        const source = themedCard(fixture, 'w-2');
        source.dispatchEvent(pointer('pointerdown', 10));
        source.dispatchEvent(pointer('pointermove', 60));
        fixture.detectChanges();
        expect(fixture.nativeElement.querySelector('.wallet-drag-ghost')).not.toBeNull();
      };

      start();
      window.dispatchEvent(new Event('blur'));
      fixture.detectChanges();
      expect(fixture.componentInstance.cardDrag()).toBeNull();
      expect(fixture.nativeElement.querySelector('.wallet-drag-ghost')).toBeNull();

      start();
      TestBed.inject(ThemeService).setTheme('indigo-glass');
      fixture.detectChanges();
      expect(fixture.componentInstance.cardDrag()).toBeNull();
      expect(fixture.nativeElement.querySelector('.wallet-drag-ghost')).toBeNull();
      expect(fixture.componentInstance.transferTarget()).toBeNull();
    });
  });
});
