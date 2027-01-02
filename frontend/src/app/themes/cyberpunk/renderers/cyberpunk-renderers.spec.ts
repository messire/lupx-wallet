import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { MotionEventsService } from '../../../core/motion/motion-events.service';
import { MotionService } from '../../../core/motion/motion.service';
import { DashboardPositionViewModel } from '../../../features/dashboard/view-models/dashboard-position.view-model';
import { FundCardViewModel } from '../../../features/funds/view-models/funds-list.view-model';
import { OperationJournalRowViewModel, OperationsJournalViewModel } from '../../../features/operations/view-models/operations-journal.view-model';
import { TransfersListViewModel } from '../../../features/transfers/view-models/transfers-list.view-model';
import { WalletCardViewModel } from '../../../features/wallets/view-models/wallets-list.view-model';
import { CyberpunkDashboardPositionComponent } from './dashboard-position/dashboard-position.component';
import { CyberpunkFundsListComponent } from './funds-list/funds-list.component';
import { CyberpunkOperationsJournalComponent } from './operations-journal/operations-journal.component';
import { CyberpunkTransfersListComponent } from './transfers-list/transfers-list.component';
import { CpProjectionChartComponent } from './ui/cp-projection-chart.component';
import { CyberpunkWalletsListComponent } from './wallets-list/wallets-list.component';
import { walletColourAsTextViolations } from '../../../core/theme/theme.testing';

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

describe('CyberpunkDashboardPositionComponent (dashboard.position)', () => {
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

  it('shows the server amounts unchanged under the hero heading id', () => {
    const { el } = render(CyberpunkDashboardPositionComponent, base);
    expect(el.textContent).toContain('12 845.30 USD');
    expect(el.textContent).toContain('7 645.30 USD');
    expect(el.textContent).toContain('5 200.00 USD');
    expect(el.querySelector('#dash-hero-title')?.textContent).toContain('Финансовое положение');
  });

  it('renders loading, no-primary and error states and emits retry', () => {
    expect(render(CyberpunkDashboardPositionComponent, { ...base, status: 'loading', amounts: null }).el.querySelector('app-loading-state')).not.toBeNull();
    expect(render(CyberpunkDashboardPositionComponent, { ...base, status: 'no-primary', amounts: null, noWallets: true }).el.textContent).toContain(
      'Создайте первый кошелёк',
    );
    const failed = render(CyberpunkDashboardPositionComponent, { ...base, status: 'error', amounts: null, error: 'Сбой сети' });
    expect(failed.el.textContent).toContain('Сбой сети');
    failed.el.querySelector<HTMLButtonElement>('app-error-state button')!.click();
    expect(failed.actions).toEqual([{ type: 'retry' }]);
  });

  it('keeps stale data visible with a retry note', () => {
    const view = render(CyberpunkDashboardPositionComponent, { ...base, status: 'error', stale: true, error: 'Сбой' });
    expect(view.el.textContent).toContain('12 845.30 USD');
    view.el.querySelector<HTMLButtonElement>('.cp-note__retry')!.click();
    expect(view.actions).toEqual([{ type: 'retry' }]);
  });
});

describe('CyberpunkWalletsListComponent (wallets.list)', () => {
  const wallet: WalletCardViewModel = {
    id: 'w-1',
    name: 'Основная карта',
    typeName: 'Карта',
    displayCurrencyCode: 'USD',
    icon: 'wallet',
    color: '#2DE2F0',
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
    const { el, actions } = render(CyberpunkWalletsListComponent, { wallets: [wallet], dragging: false });
    expect(el.querySelector('.wallet-card[data-wallet-id="w-1"]')).not.toBeNull();
    const trigger = el.querySelector<HTMLButtonElement>('.wallet-card__menu [data-wallet-menu-trigger="w-1"]')!;
    expect(trigger.getAttribute('aria-label')).toBe('Действия: Основная карта');
    trigger.click();
    expect(actions).toContainEqual({ type: 'menu', walletId: 'w-1' });
  });

  it('shows the wallet colour only as a swatch, never as text colour', () => {
    const { el } = render(CyberpunkWalletsListComponent, { wallets: [wallet], dragging: false });
    const swatch = el.querySelector<HTMLElement>('.cp-sw')!;
    expect(swatch.style.getPropertyValue('--c')).toBe('#2DE2F0');
    expect(walletColourAsTextViolations(el, '#2DE2F0')).toEqual([]);
  });

  it('forwards pointer gestures for drag-to-transfer', () => {
    const { el, actions } = render(CyberpunkWalletsListComponent, { wallets: [wallet], dragging: false });
    el.querySelector('[data-wallet-id="w-1"]')!.dispatchEvent(new Event('pointerdown'));
    expect(actions[0]).toMatchObject({ type: 'pointer', phase: 'down', walletId: 'w-1' });
  });
});

describe('CyberpunkFundsListComponent (funds.list)', () => {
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
    const { el, actions } = render(CyberpunkFundsListComponent, { funds: [fund] });
    el.querySelector<HTMLButtonElement>('.title-button')!.click();
    el.querySelector<HTMLButtonElement>('[aria-label="Зарезервировать в фонде: Отпуск"]')!.click();
    el.querySelector<HTMLButtonElement>('[aria-label="Расход в счёт фонда: Отпуск"]')!.click();
    el.querySelector<HTMLButtonElement>('[aria-label="Действия с фондом: Отпуск"]')!.click();
    expect(actions.map((a) => (a as { type: string }).type)).toEqual(['details', 'reserve', 'spend', 'more']);
  });

  it('shows «Цель достигнута» only for a reached fund', () => {
    const { el } = render(CyberpunkFundsListComponent, { funds: [{ ...fund, reached: true }, { ...fund, id: 'f-2' }] });
    const cards = el.querySelectorAll('.fund');
    expect(cards[0].textContent).toContain('Цель достигнута');
    expect(cards[1].textContent).not.toContain('Цель достигнута');
  });

  it('marks the milestone only on a confirmed fund-goal-reached event and never when motion is off', () => {
    const view = render(CyberpunkFundsListComponent, { funds: [{ ...fund, reached: true }] });
    setMotion('full');
    TestBed.inject(MotionEventsService).publishMilestone({ kind: 'fund-goal-reached', fundId: 'f-1' });
    view.fixture.detectChanges();
    expect(view.el.querySelector('.fund')!.classList).toContain('is-milestone');

    const quiet = render(CyberpunkFundsListComponent, { funds: [{ ...fund, id: 'f-9', reached: true }] });
    setMotion('off');
    TestBed.inject(MotionEventsService).publishMilestone({ kind: 'fund-goal-reached', fundId: 'f-9' });
    quiet.fixture.detectChanges();
    expect(quiet.el.querySelector('.fund')!.classList).not.toContain('is-milestone');
  });
});

describe('CyberpunkOperationsJournalComponent (operations.journal)', () => {
  const row: OperationJournalRowViewModel = {
    key: 'o-1',
    operationId: 'o-1',
    kind: 'operation',
    date: '2026-11-29',
    groupStart: true,
    typeLabel: 'Продукты',
    typeTone: 'neutral',
    note: null,
    description: null,
    walletText: 'Основная карта',
    amountText: '−64.20 USD',
    amountDirection: 'expense',
    amountCategory: 'расход',
    partsText: null,
    system: null,
    deleted: null,
    actionsLabel: 'Действия с операцией Продукты',
    canEdit: true,
    canDelete: true,
    canRestore: false,
    transferLink: null,
    historyLink: null,
  };
  const vm: OperationsJournalViewModel = { state: 'list', errorMessage: null, rows: [row], hasMore: true, loadingMore: false };

  it('keeps the row contract and emits actions, edit and load-more', () => {
    const { el, actions } = render(CyberpunkOperationsJournalComponent, vm);
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
    el.querySelector<HTMLButtonElement>('[aria-label^="Действия с операцией"]')!.click();
    el.querySelector<HTMLButtonElement>('[aria-label^="Изменить"]')!.click();
    el.querySelector<HTMLButtonElement>('.load-more button')!.click();
    expect(actions).toEqual([{ type: 'actions', operationId: 'o-1' }, { type: 'edit', operationId: 'o-1' }, { type: 'load-more' }]);
    expect(el.textContent).toContain('−64.20 USD');
  });

  it('marks deleted and system rows and offers restore', () => {
    const { el, actions } = render(CyberpunkOperationsJournalComponent, {
      ...vm,
      rows: [
        { ...row, deleted: { title: 'Удалена 30.11' }, canEdit: false, canDelete: false, canRestore: true, actionsLabel: null },
        { ...row, key: 'c', operationId: 'c', kind: 'correction', actionsLabel: null, canEdit: false, canDelete: false, system: { title: 'Система' } },
      ],
    });
    const rows = el.querySelectorAll('tbody tr');
    expect(rows[0].classList).toContain('is-deleted');
    expect(rows[1].classList).toContain('is-system');
    rows[0].querySelector<HTMLButtonElement>('td.actions button')!.click();
    expect(actions).toEqual([{ type: 'restore', operationId: 'o-1' }]);
  });

  it('renders error with retry and both empty states', () => {
    const failed = render(CyberpunkOperationsJournalComponent, { ...vm, state: 'error', rows: [], errorMessage: 'Нет связи' });
    expect(failed.el.textContent).toContain('Нет связи');
    failed.el.querySelector<HTMLButtonElement>('app-error-state button')!.click();
    expect(failed.actions).toEqual([{ type: 'retry' }]);
    expect(render(CyberpunkOperationsJournalComponent, { ...vm, state: 'empty', rows: [] }).el.textContent).toContain('Операций пока нет');
    expect(render(CyberpunkOperationsJournalComponent, { ...vm, state: 'empty-filtered', rows: [] }).el.textContent).toContain('ничего не найдено');
  });

  it('pulses a row only for a confirmed data change and never when motion is off', () => {
    const view = render(CyberpunkOperationsJournalComponent, vm);
    setMotion('off');
    TestBed.inject(MotionEventsService).publishDataChange({ kind: 'expense', entityId: 'o-1' });
    view.fixture.detectChanges();
    expect(view.el.querySelector('tbody tr')!.classList).not.toContain('is-pulse');
    setMotion('full');
    TestBed.inject(MotionEventsService).publishDataChange({ kind: 'expense', entityId: 'o-1' });
    view.fixture.detectChanges();
    expect(view.el.querySelector('tbody tr')!.classList).toContain('is-pulse');
  });
});

describe('CyberpunkTransfersListComponent (transfers.list)', () => {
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

  it('keeps is-deleted, emits restore and actions', () => {
    const { el, actions } = render(CyberpunkTransfersListComponent, vm);
    expect(el.querySelector('tbody tr')!.classList).toContain('is-deleted');
    el.querySelector<HTMLButtonElement>('[aria-label^="Восстановить перевод"]')!.click();
    el.querySelector<HTMLButtonElement>('[aria-label^="Действия с переводом"]')!.click();
    expect(actions).toEqual([{ type: 'restore', transferId: 't-1' }, { type: 'actions', transferId: 't-1' }]);
  });
});

describe('CpProjectionChartComponent', () => {
  it('says it is a plan, not a fact, and hides a start label that would overlap the minimum', () => {
    const fixture = TestBed.createComponent(CpProjectionChartComponent);
    const days = [
      { date: '2026-11-30', expectedBalance: { amount: '100.00' }, netChange: { amount: '0.00' }, isNegative: false },
      { date: '2026-12-01', expectedBalance: { amount: '50.00' }, netChange: { amount: '-50.00' }, isNegative: false },
      { date: '2027-02-28', expectedBalance: { amount: '300.00' }, netChange: { amount: '250.00' }, isNegative: false },
    ];
    fixture.componentRef.setInput('days', days);
    fixture.componentRef.setInput('from', '2026-11-30');
    fixture.componentRef.setInput('to', '2027-02-28');
    fixture.componentRef.setInput('currencyCode', 'USD');
    fixture.componentRef.setInput('marks', [
      { date: '2026-11-30', text: '100.00 USD', caption: 'сегодня', tone: 'start' },
      { date: '2026-12-01', text: '50.00 USD', caption: 'минимум', tone: 'min' },
      { date: '2027-02-28', text: '300.00 USD', caption: 'конец', tone: 'end' },
    ]);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent + (el.querySelector('[aria-label]')?.getAttribute('aria-label') ?? '')).toContain('Это план, не факт.');
    expect(el.querySelector('.pj__mark--min')).not.toBeNull();
    expect(el.querySelector('.pj__mark--end')).not.toBeNull();
    expect(el.querySelector('.pj__mark--start')).toBeNull();
    expect(el.querySelector('.pj__dot--start')).not.toBeNull();
  });
});
