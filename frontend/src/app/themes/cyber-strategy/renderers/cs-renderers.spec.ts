import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { MotionEventsService } from '../../../core/motion/motion-events.service';
import { MotionService } from '../../../core/motion/motion.service';
import { DashboardPositionViewModel } from '../../../features/dashboard/view-models/dashboard-position.view-model';
import { FundCardViewModel } from '../../../features/funds/view-models/funds-list.view-model';
import { OperationJournalRowViewModel, OperationsJournalViewModel } from '../../../features/operations/view-models/operations-journal.view-model';
import { PlanningCalendarDayViewModel, PlanningCalendarViewModel } from '../../../features/planning/view-models/planning-calendar.view-model';
import { ForecastViewModel } from '../../../features/reporting/view-models/analytics-forecast.view-model';
import { TransfersListViewModel } from '../../../features/transfers/view-models/transfers-list.view-model';
import { WalletCardViewModel } from '../../../features/wallets/view-models/wallets-list.view-model';
import { CYBER_STRATEGY } from '../theme.definition';
import { CsAnalyticsForecastComponent } from './cs-analytics-forecast.component';
import { CsDashboardPositionComponent } from './cs-dashboard-position.component';
import { CsFundsListComponent } from './cs-funds-list.component';
import { CsOperationsJournalComponent } from './cs-operations-journal.component';
import { CsPlanningCalendarComponent } from './cs-planning-calendar.component';
import { CsTransfersListComponent } from './cs-transfers-list.component';
import { CsWalletsListComponent } from './cs-wallets-list.component';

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

describe('Cyberpunk × Strategy theme definition', () => {
  it('keeps the full transition within 450 ms and has a lazy ambient layer (whether released or not)', () => {
    expect(CYBER_STRATEGY.id).toBe('cyber-strategy');
    expect(CYBER_STRATEGY.motion.fullTransitionMs).toBeLessThanOrEqual(450);
    expect(CYBER_STRATEGY.motion.ambient).toBeDefined();
  });

  it('offers 10 distinct upper-case #RRGGBB wallet colours', () => {
    const values = CYBER_STRATEGY.palette.map((entry) => entry.hex);
    expect(values.length).toBe(10);
    expect(new Set(values).size).toBe(10);
    values.forEach((value) => expect(value).toMatch(/^#[0-9A-F]{6}$/));
  });

  it('provides renderers for the required slots and its own shell layout', () => {
    const required = [
      'dashboard.position',
      'dashboard.wallets',
      'dashboard.funds',
      'dashboard.forecast',
      'wallets.list',
      'funds.list',
      'operations.journal',
      'transfers.list',
      'planning.calendar',
      'analytics.forecast',
    ];
    required.forEach((slot) => expect(Object.keys(CYBER_STRATEGY.renderers)).toContain(slot));
    expect(CYBER_STRATEGY.shellLayout).toBeDefined();
  });
});

describe('CsDashboardPositionComponent (dashboard.position)', () => {
  const amounts: DashboardPositionViewModel['amounts'] = {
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
  };
  const base: DashboardPositionViewModel = {
    status: 'success',
    error: null,
    stale: false,
    noWallets: false,
    amounts,
    currency: null,
    links: { wallets: '/wallets', details: '/dashboard/liquidity' },
  };

  it('shows the server amounts as given and keeps the block title id', () => {
    const { el } = render(CsDashboardPositionComponent, base);
    expect(el.textContent).toContain('7 645');
    expect(el.textContent).toContain('12 845.30 USD');
    expect(el.textContent).toContain('5 200.00 USD');
    expect(el.querySelector('#dash-hero-title')?.textContent).toContain('Финансовое положение');
  });

  it('renders loading, no-primary and error states and emits retry', () => {
    expect(render(CsDashboardPositionComponent, { ...base, status: 'loading', amounts: null }).el.querySelector('app-loading-state')).not.toBeNull();
    expect(render(CsDashboardPositionComponent, { ...base, status: 'no-primary', amounts: null, noWallets: true }).el.textContent).toContain(
      'Создайте первый кошелёк',
    );
    const failed = render(CsDashboardPositionComponent, { ...base, status: 'error', amounts: null, error: 'Сбой сети' });
    expect(failed.el.textContent).toContain('Сбой сети');
    failed.el.querySelector<HTMLButtonElement>('.app-error-state__retry')!.click();
    expect(failed.actions).toEqual([{ type: 'retry' }]);
  });

  it('keeps stale data with a retry note', () => {
    const view = render(CsDashboardPositionComponent, { ...base, status: 'error', stale: true });
    expect(view.el.textContent).toContain('Данные устарели');
    expect(view.el.textContent).toContain('12 845.30 USD');
    view.el.querySelector<HTMLButtonElement>('.stale__retry')!.click();
    expect(view.actions).toEqual([{ type: 'retry' }]);
  });
});

describe('CsWalletsListComponent (wallets.list)', () => {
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
    const { el, actions } = render(CsWalletsListComponent, { wallets: [wallet], dragging: false });
    expect(el.querySelector('[data-wallet-id="w-1"]')).not.toBeNull();
    const trigger = el.querySelector<HTMLButtonElement>('.wallet-card__menu [data-wallet-menu-trigger="w-1"]')!;
    expect(trigger.getAttribute('aria-label')).toBe('Действия: Основная карта');
    trigger.click();
    expect(actions).toContainEqual({ type: 'menu', walletId: 'w-1' });
    expect(el.textContent).toContain('6 120.75 USD');
    // #163: compact row — free funds live in the detail panel.
    expect(el.textContent).not.toContain('2 920.75 USD');
  });

  it('shows the wallet colour only as a ringed swatch, never as text colour', () => {
    const { el } = render(CsWalletsListComponent, { wallets: [wallet], dragging: false });
    expect(el.querySelector('cs-swatch')).not.toBeNull();
    expect(el.innerHTML).not.toMatch(/(^|[^-])color:\s*(#3E6B8A|rgb\(62, 107, 138\))/i);
  });

  it('forwards pointer gestures for drag-to-transfer', () => {
    const { el, actions } = render(CsWalletsListComponent, { wallets: [wallet], dragging: false });
    el.querySelector('[data-wallet-id="w-1"]')!.dispatchEvent(new Event('pointerdown'));
    expect(actions[0]).toMatchObject({ type: 'pointer', phase: 'down', walletId: 'w-1' });
  });
});

describe('CsFundsListComponent (funds.list)', () => {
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
    const { el, actions } = render(CsFundsListComponent, { funds: [fund] });
    el.querySelector<HTMLButtonElement>('.title-button')!.click();
    el.querySelector<HTMLButtonElement>('[aria-label="Зарезервировать в фонде: Отпуск"]')!.click();
    el.querySelector<HTMLButtonElement>('[aria-label="Расход в счёт фонда: Отпуск"]')!.click();
    el.querySelector<HTMLButtonElement>('[aria-label="Действия с фондом: Отпуск"]')!.click();
    expect(actions.map((a) => (a as { type: string }).type)).toEqual(['details', 'reserve', 'spend', 'more']);
    expect(el.textContent).toContain('1 800.00 EUR');
    expect(el.textContent).toContain('3 000.00 EUR');
  });

  it('marks only a reached fund with «Цель достигнута»', () => {
    const { el } = render(CsFundsListComponent, { funds: [{ ...fund, reached: true }, { ...fund, id: 'f-2' }] });
    const cards = el.querySelectorAll('.fund-card');
    expect(cards[0].textContent).toContain('Цель достигнута');
    expect(cards[1].textContent).not.toContain('Цель достигнута');
  });

  it('plays the milestone only on a confirmed fund-goal-reached event and never when motion is off', () => {
    const view = render(CsFundsListComponent, { funds: [{ ...fund, reached: true }] });
    setMotion('full');
    TestBed.inject(MotionEventsService).publishMilestone({ kind: 'fund-goal-reached', fundId: 'f-1' });
    view.fixture.detectChanges();
    expect(view.el.querySelector('.fund-card')!.classList).toContain('ms-play');

    const quiet = render(CsFundsListComponent, { funds: [{ ...fund, id: 'f-9', reached: true }] });
    setMotion('off');
    TestBed.inject(MotionEventsService).publishMilestone({ kind: 'fund-goal-reached', fundId: 'f-9' });
    quiet.fixture.detectChanges();
    expect(quiet.el.querySelector('.fund-card')!.classList).not.toContain('ms-play');
  });
});

describe('CsOperationsJournalComponent (operations.journal)', () => {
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
    const { el, actions } = render(CsOperationsJournalComponent, vm);
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
    expect(el.querySelector('td.type-col .row-note')?.textContent).toContain('Изменение на сумму');
    el.querySelector<HTMLButtonElement>('td.actions [aria-label^="Действия с операцией"]')!.click();
    el.querySelector<HTMLButtonElement>('.load-more button')!.click();
    expect(actions).toEqual([{ type: 'actions', operationId: 'o-1' }, { type: 'load-more' }]);
    expect(el.textContent).toContain('−64.20 USD');
  });

  it('marks deleted, system and transfer rows', () => {
    const { el } = render(CsOperationsJournalComponent, {
      ...vm,
      rows: [
        { ...row, deleted: { title: 'Удалена 30.11' }, canEdit: false, canRestore: true },
        { ...row, key: 'c', operationId: 'c', kind: 'correction', actionsLabel: null, canEdit: false, system: { title: 'Система' } },
        { ...row, key: 't', operationId: 't', kind: 'transfer', actionsLabel: null, canEdit: false, transferLink: { path: '/operations/transfers', query: {} } },
      ],
    });
    const rows = el.querySelectorAll('tbody tr');
    expect(rows[0].classList).toContain('is-deleted');
    expect(rows[0].textContent).toContain('Удалена');
    expect(rows[1].classList).toContain('is-system');
    expect(rows[1].textContent).toContain('Система');
    expect(rows[2].classList).toContain('transfer-row');
    expect(rows[2].textContent).toContain('Открыть перевод');
  });

  it('renders loading, error with retry and both empty states', () => {
    expect(render(CsOperationsJournalComponent, { ...vm, state: 'loading', rows: [] }).el.querySelector('app-loading-state')).not.toBeNull();
    const failed = render(CsOperationsJournalComponent, { ...vm, state: 'error', rows: [], errorMessage: 'Нет связи' });
    failed.el.querySelector<HTMLButtonElement>('.app-error-state__retry')!.click();
    expect(failed.actions).toEqual([{ type: 'retry' }]);
    expect(render(CsOperationsJournalComponent, { ...vm, state: 'empty', rows: [] }).el.textContent).toContain('Операций пока нет');
    expect(render(CsOperationsJournalComponent, { ...vm, state: 'empty-filtered', rows: [] }).el.textContent).toContain('ничего не найдено');
  });

  it('highlights a row only for a confirmed data change of that operation', () => {
    const view = render(CsOperationsJournalComponent, vm);
    setMotion('full');
    TestBed.inject(MotionEventsService).publishDataChange({ kind: 'expense', entityId: 'other' });
    view.fixture.detectChanges();
    expect(view.el.querySelector('tbody tr')!.classList).not.toContain('is-hot');
    TestBed.inject(MotionEventsService).publishDataChange({ kind: 'expense', entityId: 'o-1' });
    view.fixture.detectChanges();
    expect(view.el.querySelector('tbody tr')!.classList).toContain('is-hot');
  });
});

describe('CsTransfersListComponent (transfers.list)', () => {
  const vm: TransfersListViewModel = {
    state: 'list',
    errorMessage: null,
    hasMore: false,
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

  it('keeps is-deleted, shows the route and emits actions', () => {
    const { el, actions } = render(CsTransfersListComponent, vm);
    const tr = el.querySelector('tbody tr')!;
    expect(tr.classList).toContain('is-deleted');
    expect(tr.textContent).toContain('Карта');
    expect(tr.textContent).toContain('Наличные');
    expect(tr.textContent).toContain('300.00 USD');
    el.querySelector<HTMLButtonElement>('[aria-label^="Действия с переводом"]')!.click();
    expect(actions).toEqual([{ type: 'actions', transferId: 't-1' }]);
  });

  it('renders error with retry and the empty state', () => {
    const failed = render(CsTransfersListComponent, { ...vm, state: 'error', rows: [], errorMessage: 'Нет связи' });
    failed.el.querySelector<HTMLButtonElement>('.app-error-state__retry')!.click();
    expect(failed.actions).toEqual([{ type: 'retry' }]);
    expect(render(CsTransfersListComponent, { ...vm, state: 'empty', rows: [] }).el.textContent).toContain('Переводов пока нет');
  });
});

describe('CsPlanningCalendarComponent (planning.calendar)', () => {
  const day = (date: string, extra: Partial<PlanningCalendarDayViewModel> = {}): PlanningCalendarDayViewModel => ({
    date,
    day: Number(date.slice(-2)),
    inMonth: true,
    isToday: false,
    selected: false,
    tabStop: false,
    dropTarget: false,
    ariaLabel: date,
    chips: [],
    moreCount: 0,
    ...extra,
  });
  const vm: PlanningCalendarViewModel = {
    view: 'month',
    status: 'ready',
    errorMessage: null,
    refreshing: false,
    monthLabel: 'Ноябрь 2026',
    totals: [{ currencyId: 'usd', currencyCode: 'USD', label: 'Осталось', scopeText: 'Кошельки «в общей сумме»', incomeText: '+0.00 USD', expenseText: '−225.00 USD' }],
    overdueCount: 2,
    overdueHint: 'Исполните или пропустите эти наступления',
    loanPayments: { count: 1, openCount: 1 },
    loansError: null,
    overdueElsewhere: [],
    weekdays: ['пн', 'вт', 'ср', 'чт', 'пт', 'сб', 'вс'],
    weeks: [
      [
        day('2026-11-02', {
          tabStop: true,
          chips: [{ key: 'e-1', title: 'Закупка продуктов', kind: 'expense', attention: false, done: false, draggable: true, dragging: false }],
        }),
        day('2026-11-03'),
        day('2026-11-04'),
        day('2026-11-05'),
        day('2026-11-06'),
        day('2026-11-07'),
        day('2026-11-08'),
      ],
    ],
    selectedDay: null,
    drag: null,
    dayGroups: [],
    empty: null,
  };

  it('renders the month grid with roving tab stop and emits select-day and chip gestures', () => {
    const { el, actions } = render(CsPlanningCalendarComponent, vm);
    const grid = el.querySelector('.month__grid[role="grid"]')!;
    expect(grid.getAttribute('aria-label')).toBe('Ноябрь 2026');
    const first = el.querySelector<HTMLButtonElement>('[data-date="2026-11-02"]')!;
    expect(first.getAttribute('tabindex')).toBe('0');
    expect(el.querySelector('[data-date="2026-11-03"]')!.getAttribute('tabindex')).toBe('-1');
    expect(el.textContent).toContain('Закупка продуктов');
    expect(el.textContent).toContain('−225.00 USD');
    first.click();
    expect(actions).toContainEqual({ type: 'select-day', date: '2026-11-02' });
  });

  it('renders the error state and emits retry', () => {
    const failed = render(CsPlanningCalendarComponent, { ...vm, status: 'error', errorMessage: 'Нет связи', weeks: [] });
    failed.el.querySelector<HTMLButtonElement>('.app-error-state__retry')!.click();
    expect(failed.actions).toContainEqual({ type: 'retry' });
  });
});

describe('CsAnalyticsForecastComponent (analytics.forecast)', () => {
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
    const { el, actions } = render(CsAnalyticsForecastComponent, vm);
    const items = el.querySelectorAll<HTMLButtonElement>('.segmented__item');
    expect(items[1].getAttribute('aria-pressed')).toBe('true');
    items[0].click();
    expect(actions).toEqual([{ type: 'horizon', horizon: 1 }]);
  });

  it('renders no-primary and error states and emits retry', () => {
    expect(render(CsAnalyticsForecastComponent, { ...vm, status: 'no-primary' }).el.textContent).toContain('основной кошелёк');
    const failed = render(CsAnalyticsForecastComponent, { ...vm, status: 'error', error: 'Сбой' });
    failed.el.querySelector<HTMLButtonElement>('.app-error-state__retry')!.click();
    expect(failed.actions).toEqual([{ type: 'retry' }]);
  });
});
