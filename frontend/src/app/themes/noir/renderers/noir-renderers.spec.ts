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
import { NoirFundsListComponent } from './noir-funds-list.component';
import { NoirOperationsJournalComponent } from './noir-operations-journal.component';
import { NoirPositionComponent } from './noir-position.component';
import { NoirTransfersListComponent } from './noir-transfers-list.component';
import { NoirWalletsListComponent } from './noir-wallets-list.component';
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

describe('NoirPositionComponent (dashboard.position)', () => {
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

  it('shows the server amounts unchanged and the free funds line', () => {
    const { el } = render(NoirPositionComponent, base);
    expect(el.textContent).toContain('12 845.30');
    expect(el.textContent).toContain('7 645.30 USD');
    expect(el.textContent).toContain('5 200.00 USD');
    expect(el.querySelector('#dash-hero-title')?.textContent).toContain('Финансовое положение');
  });

  it('renders loading, no-primary and error states and emits retry', () => {
    expect(render(NoirPositionComponent, { ...base, status: 'loading', amounts: null }).el.querySelector('[role=status]')).not.toBeNull();
    expect(render(NoirPositionComponent, { ...base, status: 'no-primary', amounts: null, noWallets: true }).el.textContent).toContain('Создайте первый кошелёк');
    const failed = render(NoirPositionComponent, { ...base, status: 'error', amounts: null, error: 'Сбой сети' });
    expect(failed.el.textContent).toContain('Сбой сети');
    failed.el.querySelector<HTMLButtonElement>('.nr-err button')!.click();
    expect(failed.actions).toEqual([{ type: 'retry' }]);
  });

  it('keeps stale data with a retry note and shows the incomplete sum', () => {
    const view = render(NoirPositionComponent, {
      ...base,
      status: 'error',
      stale: true,
      amounts: { ...amounts, excluded: [{ id: 'w', name: 'Динары', reason: 'нет курса RSD' }] },
    });
    expect(view.el.textContent).toContain('Данные устарели');
    expect(view.el.textContent).toContain('Сумма неполная');
    expect(view.el.textContent).toContain('12 845.30');
  });
});

describe('NoirWalletsListComponent (wallets.list)', () => {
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
    const { el, actions } = render(NoirWalletsListComponent, { wallets: [wallet], dragging: false });
    expect(el.querySelector('[data-wallet-id="w-1"]')).not.toBeNull();
    const trigger = el.querySelector<HTMLButtonElement>('.wallet-card__menu [data-wallet-menu-trigger="w-1"]')!;
    expect(trigger.getAttribute('aria-label')).toBe('Действия: Основная карта');
    trigger.click();
    expect(actions).toContainEqual({ type: 'menu', walletId: 'w-1' });
  });

  it('shows the wallet colour only as a swatch, never as text colour', () => {
    const { el } = render(NoirWalletsListComponent, { wallets: [wallet], dragging: false });
    const swatch = el.querySelector<HTMLElement>('.nr-sw')!;
    expect(swatch.style.getPropertyValue('--c')).toBe('#3E6B8A');
    expect(walletColourAsTextViolations(el, '#3E6B8A')).toEqual([]);
  });

  it('forwards pointer gestures for drag-to-transfer', () => {
    const { el, actions } = render(NoirWalletsListComponent, { wallets: [wallet], dragging: false });
    el.querySelector('[data-wallet-id="w-1"]')!.dispatchEvent(new Event('pointerdown'));
    expect(actions[0]).toMatchObject({ type: 'pointer', phase: 'down', walletId: 'w-1' });
  });
});

describe('NoirFundsListComponent (funds.list)', () => {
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
    const { el, actions } = render(NoirFundsListComponent, { funds: [fund] });
    el.querySelector<HTMLButtonElement>('.title-button')!.click();
    el.querySelector<HTMLButtonElement>('[aria-label="Зарезервировать в фонде: Отпуск"]')!.click();
    el.querySelector<HTMLButtonElement>('[aria-label="Расход в счёт фонда: Отпуск"]')!.click();
    el.querySelector<HTMLButtonElement>('[aria-label="Действия с фондом: Отпуск"]')!.click();
    expect(actions.map((a) => (a as { type: string }).type)).toEqual(['details', 'reserve', 'spend', 'more']);
  });

  it('stamps «Цель достигнута» only for a reached fund and a grey stamp for a closed one', () => {
    const { el } = render(NoirFundsListComponent, {
      funds: [{ ...fund, reached: true }, { ...fund, id: 'f-2', active: false, canSpend: false, canReserve: false }],
    });
    const cards = el.querySelectorAll('.cfile');
    expect(cards[0].textContent).toContain('Цель достигнута');
    expect(cards[1].textContent).not.toContain('Цель достигнута');
    expect(cards[1].textContent).toContain('Фонд закрыт');
  });

  it('animates the stamp only on a confirmed fund-goal-reached milestone and never when motion is off', () => {
    const view = render(NoirFundsListComponent, { funds: [{ ...fund, reached: true }] });
    setMotion('full');
    TestBed.inject(MotionEventsService).publishMilestone({ kind: 'fund-goal-reached', fundId: 'f-1' });
    view.fixture.detectChanges();
    expect(view.el.querySelector('.cfile')!.classList).toContain('is-stamping');

    const quiet = render(NoirFundsListComponent, { funds: [{ ...fund, id: 'f-9', reached: true }] });
    setMotion('off');
    TestBed.inject(MotionEventsService).publishMilestone({ kind: 'fund-goal-reached', fundId: 'f-9' });
    quiet.fixture.detectChanges();
    expect(quiet.el.querySelector('.cfile')!.classList).not.toContain('is-stamping');
  });
});

describe('NoirOperationsJournalComponent (operations.journal)', () => {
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
    const { el, actions } = render(NoirOperationsJournalComponent, vm);
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
    el.querySelector<HTMLButtonElement>('[aria-label^="Действия с операцией"]')!.click();
    el.querySelector<HTMLButtonElement>('[aria-label^="Изменить"]')!.click();
    el.querySelector<HTMLButtonElement>('.load-more button')!.click();
    expect(actions).toEqual([{ type: 'actions', operationId: 'o-1' }, { type: 'edit', operationId: 'o-1' }, { type: 'load-more' }]);
    expect(el.textContent).toContain('−64.20 USD');
  });

  it('marks deleted and system rows and offers restore', () => {
    const { el, actions } = render(NoirOperationsJournalComponent, {
      ...vm,
      rows: [
        { ...row, deleted: { title: 'Удалена 30.11' }, canEdit: false, canRestore: true },
        { ...row, key: 'c', operationId: 'c', kind: 'correction', actionsLabel: null, canEdit: false, system: { title: 'Система' } },
      ],
    });
    const rows = el.querySelectorAll('tbody tr');
    expect(rows[0].classList).toContain('is-deleted');
    expect(rows[1].classList).toContain('is-system');
    rows[0].querySelector<HTMLButtonElement>('td.actions button')!.click();
    expect(actions).toEqual([{ type: 'restore', operationId: 'o-1' }]);
  });

  it('renders error with retry and both empty states', () => {
    const failed = render(NoirOperationsJournalComponent, { ...vm, state: 'error', rows: [], errorMessage: 'Нет связи' });
    failed.el.querySelector<HTMLButtonElement>('.nr-err button')!.click();
    expect(failed.actions).toEqual([{ type: 'retry' }]);
    expect(render(NoirOperationsJournalComponent, { ...vm, state: 'empty', rows: [] }).el.textContent).toContain('Операций пока нет');
    expect(render(NoirOperationsJournalComponent, { ...vm, state: 'empty-filtered', rows: [] }).el.textContent).toContain('ничего не найдено');
  });

  it('types in a row only for a confirmed data change of that operation', () => {
    const view = render(NoirOperationsJournalComponent, vm);
    setMotion('full');
    TestBed.inject(MotionEventsService).publishDataChange({ kind: 'transfer', entityId: 'o-1' });
    view.fixture.detectChanges();
    expect(view.el.querySelector('tbody tr')!.classList).not.toContain('is-entered');
    TestBed.inject(MotionEventsService).publishDataChange({ kind: 'expense', entityId: 'o-1' });
    view.fixture.detectChanges();
    expect(view.el.querySelector('tbody tr')!.classList).toContain('is-entered');
  });
});

describe('NoirTransfersListComponent (transfers.list)', () => {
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
    const { el, actions } = render(NoirTransfersListComponent, vm);
    expect(el.querySelector('tbody tr')!.classList).toContain('is-deleted');
    el.querySelector<HTMLButtonElement>('td.actions .nr-btn--ghost')!.click();
    el.querySelector<HTMLButtonElement>('[aria-label^="Действия с переводом"]')!.click();
    expect(actions).toEqual([{ type: 'restore', transferId: 't-1' }, { type: 'actions', transferId: 't-1' }]);
  });
});

