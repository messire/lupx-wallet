import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { MotionEventsService } from '../../../core/motion/motion-events.service';
import { MotionService } from '../../../core/motion/motion.service';
import { DashboardPositionViewModel } from '../../../features/dashboard/view-models/dashboard-position.view-model';
import { FundCardViewModel } from '../../../features/funds/view-models/funds-list.view-model';
import { OperationJournalRowViewModel, OperationsJournalViewModel } from '../../../features/operations/view-models/operations-journal.view-model';
import { ForecastViewModel } from '../../../features/reporting/view-models/analytics-forecast.view-model';
import { TransfersListViewModel } from '../../../features/transfers/view-models/transfers-list.view-model';
import { WalletCardViewModel } from '../../../features/wallets/view-models/wallets-list.view-model';
import { ShellLayoutViewModel } from '../../../layout/shell/view-models/shell-layout.view-model';
import { CorsairShellLayoutComponent } from '../shell/corsair-shell-layout.component';
import { CORSAIR } from '../theme.definition';
import { CorsairAnalyticsForecastComponent } from './analytics-forecast/corsair-analytics-forecast.component';
import { CorsairFundsListComponent } from './funds-list/corsair-funds-list.component';
import { CorsairOperationsJournalComponent } from './operations-journal/corsair-operations-journal.component';
import { CorsairPositionComponent } from './position/corsair-position.component';
import { CorsairTransfersListComponent } from './transfers-list/corsair-transfers-list.component';
import { CorsairWalletsListComponent } from './wallets-list/corsair-wallets-list.component';

function render<T>(type: Type<T>, vm: unknown): { fixture: ComponentFixture<T>; el: HTMLElement; actions: unknown[] } {
  const fixture = TestBed.createComponent(type);
  fixture.componentRef.setInput('vm', vm);
  const actions: unknown[] = [];
  (fixture.componentInstance as { action: { subscribe(fn: (v: unknown) => void): void } }).action.subscribe((value) => actions.push(value));
  fixture.detectChanges();
  return { fixture, el: fixture.nativeElement as HTMLElement, actions };
}

function setMotion(level: 'off' | 'full'): void {
  TestBed.inject(MotionService).level.set(level);
}

beforeEach(() => {
  TestBed.configureTestingModule({ providers: [provideRouter([])] });
});

describe('Corsair theme definition', () => {
  it('keeps the full transition within 450 ms and has an ambient layer (whether released or not)', () => {
    expect(CORSAIR.id).toBe('corsair');
    expect(CORSAIR.motion.fullTransitionMs).toBeLessThanOrEqual(450);
    expect(CORSAIR.motion.ambient).toBeDefined();
    expect(CORSAIR.shellLayout).toBeDefined();
  });

  it('offers ten distinct upper-case #RRGGBB wallet colours', () => {
    const values = CORSAIR.palette.map((entry) => entry.hex);
    expect(values.length).toBe(10);
    expect(new Set(values).size).toBe(10);
    values.forEach((value) => expect(value).toMatch(/^#[0-9A-F]{6}$/));
  });

  it('provides renderers for the required slots', () => {
    [
      'dashboard.position',
      'dashboard.wallets',
      'dashboard.funds',
      'dashboard.forecast',
      'wallets.list',
      'funds.list',
      'operations.journal',
      'transfers.list',
      'planning.overview',
      'planning.matrix',
      'planning.calendar',
      'analytics.forecast',
    ].forEach((slot) => expect(Object.keys(CORSAIR.renderers)).toContain(slot));
  });
});

describe('CorsairShellLayoutComponent (shell.layout)', () => {
  const vm: ShellLayoutViewModel = {
    mainNav: [
      { path: '/dashboard', label: 'Обзор', icon: 'dashboard' },
      { path: '/wallets', label: 'Кошельки', icon: 'wallet' },
      { path: '/funds', label: 'Фонды', icon: 'fund' },
    ],
    navGroups: [
      {
        id: 'daily',
        label: 'Повседневное',
        items: [
          { path: '/dashboard', label: 'Обзор', icon: 'dashboard' },
          { path: '/wallets', label: 'Кошельки', icon: 'wallet' },
        ],
      },
      { id: 'manage', label: 'Управление', items: [{ path: '/funds', label: 'Фонды', icon: 'fund' }] },
    ],
    settingsNav: { path: '/settings', label: 'Настройки', icon: 'settings' },
    bottomNav: [{ path: '/dashboard', label: 'Обзор', icon: 'dashboard' }],
    moreNav: [{ path: '/funds', label: 'Фонды', icon: 'fund' }],
    moreActive: false,
    activePath: '/dashboard',
    addActions: [{ label: 'Операция', hint: 'Доход или расход', path: '/operations', create: 'operation', icon: 'plus' }],
    themes: [],
    currentThemeId: 'corsair',
    currentThemeLabel: 'Corsair',
    openMenu: null,
    collapsed: false,
    today: '2026-11-30',
  };

  it('keeps the menu contract and shows the ship names of the sections', () => {
    const { el, actions } = render(CorsairShellLayoutComponent, vm);
    expect(el.querySelectorAll('[data-menu-root]').length).toBe(3);
    expect(el.textContent).toContain('Капитанский мостик');
    expect(el.textContent).toContain('Такелаж');
    el.querySelector<HTMLButtonElement>('[data-menu-trigger="add"]')!.click();
    el.querySelector<HTMLButtonElement>('[data-menu-trigger="more"]')!.click();
    el.querySelector<HTMLButtonElement>('.crs-collapse')!.click();
    expect(actions).toEqual([{ type: 'toggle-menu', menu: 'add' }, { type: 'toggle-menu', menu: 'more' }, { type: 'toggle-collapsed' }]);
  });

  it('renders the «Ещё» sheet with sections and logout only while open', () => {
    expect(render(CorsairShellLayoutComponent, vm).el.querySelector('#more-menu')).toBeNull();
    const { el, actions } = render(CorsairShellLayoutComponent, { ...vm, openMenu: 'more' });
    const sheet = el.querySelector('#more-menu')!;
    expect(sheet.textContent).toContain('Фонды');
    expect(sheet.textContent).toContain('Карта кладов');
    sheet.querySelector<HTMLButtonElement>('.crs-more__exit')!.click();
    expect(actions).toEqual([{ type: 'logout' }]);
  });

  it('emits the add action from the add menu', () => {
    const { el, actions } = render(CorsairShellLayoutComponent, { ...vm, openMenu: 'add' });
    el.querySelector<HTMLButtonElement>('#add-menu .crs-mi')!.click();
    expect(actions).toEqual([{ type: 'add', action: vm.addActions[0] }]);
  });
});

describe('CorsairPositionComponent (dashboard.position)', () => {
  const base: DashboardPositionViewModel = {
    status: 'success',
    error: null,
    stale: false,
    noWallets: false,
    amounts: {
      currencyCode: 'USD',
      free: { integer: '7 645', fraction: '.30', code: 'USD' },
      freeText: '7 645.30 USD',
      freeNegative: false,
      actualText: '12 845.30 USD',
      reservedText: '5 200.00 USD',
      deficitText: '',
      composition: { kind: 'bar', freeShare: 60, reservedShare: 40 },
      excluded: [],
      ratesAsOf: '30 ноября',
      rateSource: 'Frankfurter',
    },
    currency: null,
    links: { wallets: '/wallets', details: '/dashboard/liquidity' },
  };

  it('shows the server amounts with the real terms and keeps the block title id', () => {
    const { el } = render(CorsairPositionComponent, base);
    expect(el.textContent).toContain('7 645');
    expect(el.textContent).toContain('Общий баланс');
    expect(el.textContent).toContain('12 845.30 USD');
    expect(el.textContent).toContain('5 200.00 USD');
    expect(el.querySelector('#dash-hero-title')?.textContent).toContain('Финансовое положение');
  });

  it('renders loading, no-primary, error and stale states and emits retry', () => {
    expect(render(CorsairPositionComponent, { ...base, status: 'loading', amounts: null }).el.querySelector('app-loading-state')).not.toBeNull();
    expect(render(CorsairPositionComponent, { ...base, status: 'no-primary', amounts: null, noWallets: true }).el.textContent).toContain(
      'Создайте первый кошелёк',
    );
    const failed = render(CorsairPositionComponent, { ...base, status: 'error', amounts: null, error: 'Сбой сети' });
    expect(failed.el.textContent).toContain('Сбой сети');
    failed.el.querySelector<HTMLButtonElement>('.app-error-state__retry')!.click();
    expect(failed.actions).toEqual([{ type: 'retry' }]);
    const stale = render(CorsairPositionComponent, { ...base, status: 'error', stale: true });
    expect(stale.el.textContent).toContain('12 845.30 USD');
    stale.el.querySelector<HTMLButtonElement>('.stale button')!.click();
    expect(stale.actions).toEqual([{ type: 'retry' }]);
  });
});

describe('CorsairWalletsListComponent (wallets.list)', () => {
  const wallet: WalletCardViewModel = {
    id: 'w-1',
    name: 'Основная карта',
    typeName: 'Карта',
    displayCurrencyCode: 'USD',
    icon: 'wallet',
    color: '#3E6B8A',
    isPrimary: true,
    isArchived: false,
    includeInTotal: true,
    editing: false,
    selected: false,
    detailQueryParams: { wallet: 'w-1' },
    balanceText: '6 120.75 USD',
    balanceNegative: false,
    accounts: [],
    excludedAccountCodes: [],
    funds: { freeText: '2 920.75 USD', freeNegative: false, reservedText: '3 200.00 USD', deficitText: null },
    menuOpen: false,
    drag: { draggable: true, source: false, dropTarget: false, dropBlocked: false },
  };

  it('keeps the DOM contract and emits the menu intent', () => {
    const { el, actions } = render(CorsairWalletsListComponent, { wallets: [wallet], dragging: false });
    const card = el.querySelector('.wallet-card[data-wallet-id="w-1"]')!;
    expect(card.querySelector('.wallet-card__name')?.textContent).toContain('Основная карта');
    expect(card.querySelector('.wallet-card__balance')?.textContent).toContain('6 120.75 USD');
    const trigger = el.querySelector<HTMLButtonElement>('.wallet-card__menu [data-wallet-menu-trigger="w-1"]')!;
    expect(trigger.getAttribute('aria-label')).toBe('Действия: Основная карта');
    trigger.click();
    expect(actions).toContainEqual({ type: 'menu', walletId: 'w-1' });
  });

  it('never uses the wallet colour as text colour', () => {
    const { el } = render(CorsairWalletsListComponent, { wallets: [wallet], dragging: false });
    expect(el.innerHTML).not.toMatch(/(^|[^-])color:\s*(#3E6B8A|rgb\(62, 107, 138\))/i);
  });

  it('forwards pointer gestures for drag-to-transfer', () => {
    const { el, actions } = render(CorsairWalletsListComponent, { wallets: [wallet], dragging: false });
    el.querySelector('[data-wallet-id="w-1"]')!.dispatchEvent(new Event('pointerdown'));
    expect(actions[0]).toMatchObject({ type: 'pointer', phase: 'down', walletId: 'w-1' });
  });
});

describe('CorsairFundsListComponent (funds.list)', () => {
  const fund: FundCardViewModel = {
    id: 'f-1',
    name: 'Отпуск',
    kind: 'Goal',
    kindLabel: 'Накопление',
    overdue: false,
    active: true,
    reached: false,
    creditorName: null,
    link: null,
    reservedText: '1 800.00 EUR',
    toReserveText: '1 200.00 EUR',
    percentText: '60',
    progress: 60,
    targetText: '3 000.00 EUR',
    spending: null,
    deficitText: null,
    ratesNote: null,
    positions: [{ id: 'a-1', label: 'Карта · весь кошелёк', nominalText: '300.00 EUR', equivalentText: null, coveredText: '340.00 USD (295.65 EUR)', deficitText: '4.35 EUR', missingRates: [{ pairText: 'EUR → RUB', amountText: '300.00 EUR' }] }],
    canSpend: true,
    canReserve: true,
    loanPayment: null,
  };

  it('emits details, reserve, spend and more', () => {
    const { el, actions } = render(CorsairFundsListComponent, { funds: [fund] });
    el.querySelector<HTMLButtonElement>('.title-button')!.click();
    el.querySelector<HTMLButtonElement>('[aria-label="Зарезервировать в фонде: Отпуск"]')!.click();
    el.querySelector<HTMLButtonElement>('[aria-label="Расход в счёт фонда: Отпуск"]')!.click();
    el.querySelector<HTMLButtonElement>('[aria-label="Действия с фондом: Отпуск"]')!.click();
    expect(actions.map((a) => (a as { type: string }).type)).toEqual(['details', 'reserve', 'spend', 'more']);
    expect(el.textContent).toContain('1 800.00 EUR');
    expect(el.textContent).toContain('3 000.00 EUR');
  });

  it('marks the voyage only on a confirmed fund-goal-reached milestone and never when motion is off', () => {
    const view = render(CorsairFundsListComponent, { funds: [{ ...fund, reached: true }] });
    setMotion('full');
    TestBed.inject(MotionEventsService).publishMilestone({ kind: 'fund-goal-reached', fundId: 'f-1' });
    view.fixture.detectChanges();
    expect(view.el.querySelector('.voyage')!.classList).toContain('has-milestone');

    const quiet = render(CorsairFundsListComponent, { funds: [{ ...fund, id: 'f-9', reached: true }] });
    setMotion('off');
    TestBed.inject(MotionEventsService).publishMilestone({ kind: 'fund-goal-reached', fundId: 'f-9' });
    quiet.fixture.detectChanges();
    expect(quiet.el.querySelector('.voyage')!.classList).not.toContain('has-milestone');
  });
});

describe('CorsairOperationsJournalComponent (operations.journal)', () => {
  const row: OperationJournalRowViewModel = {
    key: 'o-1',
    operationId: 'o-1',
    kind: 'operation',
    date: '2026-11-29',
    groupStart: true,
    typeLabel: 'Продукты',
    typeTone: 'neutral',
    note: 'Изменение на сумму',
    description: null,
    walletText: 'Основная карта',
    amountText: '−64.20 USD',
    amountDirection: 'expense',
    amountCategory: 'расход',
    partsText: null,
    system: null,
    deleted: null,
    actionsLabel: 'Действия с операцией: 2026-11-29, Продукты, −64.20 USD',
    canEdit: true,
    canDelete: true,
    canRestore: false,
    transferLink: null,
    historyLink: null,
  };
  const vm: OperationsJournalViewModel = { state: 'list', errorMessage: null, rows: [row], hasMore: true, loadingMore: false };

  it('keeps the row contract and emits actions and load-more', () => {
    const { el, actions } = render(CorsairOperationsJournalComponent, vm);
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
    expect(el.querySelector('td.type-col .row-note')?.textContent).toContain('Изменение на сумму');
    el.querySelector<HTMLButtonElement>('[aria-label^="Действия с операцией"]')!.click();
    el.querySelector<HTMLButtonElement>('.log-foot button')!.click();
    expect(actions).toEqual([{ type: 'actions', operationId: 'o-1' }, { type: 'load-more' }]);
    expect(el.textContent).toContain('−64.20 USD');
  });

  it('marks deleted, system and transfer rows with their links', () => {
    const { el } = render(CorsairOperationsJournalComponent, {
      ...vm,
      rows: [
        { ...row, deleted: { title: 'Удалена 30.11' }, canEdit: false, canRestore: true },
        {
          ...row,
          key: 'c',
          operationId: 'c',
          kind: 'correction',
          actionsLabel: null,
          canEdit: false,
          system: { title: 'Система' },
          historyLink: { path: '/settings/audit', query: { entityId: 'c' }, ariaLabel: 'История корректировки' },
        },
        {
          ...row,
          key: 't',
          operationId: 't',
          kind: 'transfer',
          actionsLabel: null,
          canEdit: false,
          transferLink: { path: '/operations/transfers', query: {} },
          historyLink: null,
        },
      ],
    });
    const rows = el.querySelectorAll('tbody tr');
    expect(rows[0].classList).toContain('is-deleted');
    expect(rows[0].textContent).toContain('Удалена');
    expect(rows[1].classList).toContain('is-system');
    expect(rows[1].querySelector('td.actions [aria-label="История корректировки"]')).not.toBeNull();
    expect(rows[2].classList).toContain('transfer-row');
    expect(rows[2].textContent).toContain('Открыть перевод');
  });

  it('renders loading, error with retry and both empty states', () => {
    expect(render(CorsairOperationsJournalComponent, { ...vm, state: 'loading', rows: [] }).el.querySelector('app-loading-state')).not.toBeNull();
    const failed = render(CorsairOperationsJournalComponent, { ...vm, state: 'error', rows: [], errorMessage: 'Нет связи' });
    failed.el.querySelector<HTMLButtonElement>('.app-error-state__retry')!.click();
    expect(failed.actions).toEqual([{ type: 'retry' }]);
    expect(render(CorsairOperationsJournalComponent, { ...vm, state: 'empty', rows: [] }).el.textContent).toContain('Операций пока нет');
    expect(render(CorsairOperationsJournalComponent, { ...vm, state: 'empty-filtered', rows: [] }).el.textContent).toContain('ничего не найдено');
  });

  it('highlights a row only for a confirmed data change of that operation', () => {
    const view = render(CorsairOperationsJournalComponent, vm);
    setMotion('full');
    TestBed.inject(MotionEventsService).publishDataChange({ kind: 'expense', entityId: 'other' });
    view.fixture.detectChanges();
    expect(view.el.querySelector('tbody tr')!.classList).not.toContain('is-latest');
    TestBed.inject(MotionEventsService).publishDataChange({ kind: 'expense', entityId: 'o-1' });
    view.fixture.detectChanges();
    expect(view.el.querySelector('tbody tr')!.classList).toContain('is-latest');
  });
});

describe('CorsairTransfersListComponent (transfers.list)', () => {
  const vm: TransfersListViewModel = {
    state: 'list',
    errorMessage: null,
    hasMore: true,
    loadingMore: false,
    rows: [
      {
        id: 't-1',
        date: '2026-11-24',
        groupStart: true,
        sourceWalletName: 'Карта',
        targetWalletName: 'Наличные',
        amountText: '300.00 USD',
        rateText: null,
        feeText: null,
        deleted: true,
        actionsLabel: 'Действия с переводом Карта → Наличные',
      },
    ],
  };

  it('keeps is-deleted, shows the route and emits actions and load-more', () => {
    const { el, actions } = render(CorsairTransfersListComponent, vm);
    const row = el.querySelector('li.route-row')!;
    expect(row.classList).toContain('is-deleted');
    expect(row.textContent).toContain('Карта');
    expect(row.textContent).toContain('Наличные');
    expect(row.textContent).toContain('300.00 USD');
    el.querySelector<HTMLButtonElement>('[aria-label^="Действия с переводом"]')!.click();
    el.querySelector<HTMLButtonElement>('.log-foot button')!.click();
    expect(actions).toEqual([{ type: 'actions', transferId: 't-1' }, { type: 'load-more' }]);
  });

  it('renders error with retry', () => {
    const failed = render(CorsairTransfersListComponent, { ...vm, state: 'error', rows: [], errorMessage: 'Нет связи' });
    failed.el.querySelector<HTMLButtonElement>('.app-error-state__retry')!.click();
    expect(failed.actions).toEqual([{ type: 'retry' }]);
  });
});

describe('CorsairAnalyticsForecastComponent (analytics.forecast)', () => {
  const vm: ForecastViewModel = {
    horizons: [
      { value: 1, label: '1 мес.', selected: false },
      { value: 3, label: '3 мес.', selected: true },
    ] as ForecastViewModel['horizons'],
    status: 'loading',
    error: null,
    stale: false,
    data: null,
    links: { wallets: '/wallets', planning: '/planning' },
  };

  it('keeps the pressed horizon and emits the horizon intent', () => {
    const { el, actions } = render(CorsairAnalyticsForecastComponent, vm);
    const items = el.querySelectorAll<HTMLButtonElement>('.segmented__item');
    expect(items[1].getAttribute('aria-pressed')).toBe('true');
    items[0].click();
    expect(actions).toEqual([{ type: 'horizon', horizon: 1 }]);
  });

  it('renders no-primary and error states and emits retry', () => {
    expect(render(CorsairAnalyticsForecastComponent, { ...vm, status: 'no-primary' }).el.textContent).toContain('основн');
    const failed = render(CorsairAnalyticsForecastComponent, { ...vm, status: 'error', error: 'Сбой' });
    failed.el.querySelector<HTMLButtonElement>('.app-error-state__retry')!.click();
    expect(failed.actions).toEqual([{ type: 'retry' }]);
  });
});
