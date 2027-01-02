import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { MotionEventsService } from '../../../core/motion/motion-events.service';
import { MotionService } from '../../../core/motion/motion.service';
import { FundCardViewModel, FundsListIntent, FundsListViewModel } from '../../../features/funds/view-models/funds-list.view-model';
import { RpgFundsListComponent } from './rpg-funds-list.component';

function fund(overrides: Partial<FundCardViewModel> = {}): FundCardViewModel {
  return {
    id: 'f-1',
    name: 'Отпуск летом',
    kind: 'Goal',
    kindLabel: 'Накопление',
    overdue: false,
    active: true,
    reached: false,
    creditorName: null,
    link: null,
    reservedText: '1 800.00 EUR',
    toReserveText: '1 200.00 EUR',
    percentText: '60%',
    progress: 60,
    targetText: '3 000.00 EUR',
    spending: null,
    deficitText: null,
    ratesNote: null,
    positions: [{ id: 'a-1', label: 'Карта · весь кошелёк', nominalText: '300.00 EUR', equivalentText: null, coveredText: '340.00 USD (295.65 EUR)', deficitText: '4.35 EUR', missingRates: [{ pairText: 'EUR → RUB', amountText: '300.00 EUR' }] }],
    canSpend: true,
    canReserve: true,
    loanPayment: null,
    ...overrides,
  };
}

describe('RpgFundsListComponent', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  function render(vm: FundsListViewModel) {
    const fixture = TestBed.createComponent(RpgFundsListComponent);
    fixture.componentRef.setInput('vm', vm);
    fixture.detectChanges();
    const intents: FundsListIntent[] = [];
    fixture.componentInstance.action.subscribe((intent) => intents.push(intent));
    return { fixture, host: fixture.nativeElement as HTMLElement, intents };
  }

  it('shows the server amounts exactly as given in the view model', () => {
    const { host } = render({ funds: [fund()] });
    const text = host.textContent ?? '';
    expect(text).toContain('Отпуск летом');
    expect(text).toContain('3 000.00 EUR');
    expect(text).toContain('1 800.00 EUR');
    expect(text).toContain('1 200.00 EUR');
    expect(text).toContain('60%');
  });

  it('emits details, reserve, spend and more intents for the fund', () => {
    const { host, intents } = render({ funds: [fund()] });
    (host.querySelector('.title-button') as HTMLButtonElement).click();
    (host.querySelector('[aria-label="Зарезервировать в фонде: Отпуск летом"]') as HTMLButtonElement).click();
    (host.querySelector('[aria-label="Расход в счёт фонда: Отпуск летом"]') as HTMLButtonElement).click();
    (host.querySelector('[aria-label="Действия с фондом: Отпуск летом"]') as HTMLButtonElement).click();
    expect(intents).toEqual([
      { type: 'details', fundId: 'f-1' },
      { type: 'reserve', fundId: 'f-1' },
      { type: 'spend', fundId: 'f-1' },
      { type: 'more', fundId: 'f-1' },
    ]);
  });

  it('offers only «Действия» on a closed fund', () => {
    const { host } = render({ funds: [fund({ active: false, canSpend: false, canReserve: false })] });
    expect(host.querySelector('[aria-label^="Зарезервировать"]')).toBeNull();
    expect(host.querySelector('[aria-label^="Расход"]')).toBeNull();
    expect(host.querySelector('[aria-label="Действия с фондом: Отпуск летом"]')).not.toBeNull();
    expect(host.textContent).toContain('Закрыт');
  });

  it('marks a goal reached by expenses with the seal', () => {
    const { host } = render({ funds: [fund({ reached: true })] });
    expect(host.querySelector('.quest--reached')).not.toBeNull();
    expect(host.textContent).toContain('Цель достигнута');
  });

  it('stamps the seal only on a fund-goal-reached milestone at motion «full»', () => {
    vi.useFakeTimers();
    const motion = TestBed.inject(MotionService);
    const events = TestBed.inject(MotionEventsService);
    motion.level.set('full');
    motion.systemReduced.set(false);
    const { fixture, host } = render({ funds: [fund({ reached: true })] });

    events.publishMilestone({ kind: 'fund-goal-reached', fundId: 'f-1' });
    fixture.detectChanges();
    expect(host.querySelector('.quest--stamp')).not.toBeNull();

    vi.advanceTimersByTime(2000);
    fixture.detectChanges();
    expect(host.querySelector('.quest--stamp')).toBeNull();
  });

  it('shows nothing animated when motion is off', () => {
    const motion = TestBed.inject(MotionService);
    const events = TestBed.inject(MotionEventsService);
    motion.level.set('off');
    const { fixture, host } = render({ funds: [fund({ reached: true })] });

    events.publishMilestone({ kind: 'fund-goal-reached', fundId: 'f-1' });
    events.publishDataChange({ kind: 'reserve', entityId: 'f-1', amount: { amount: '100.00', currencyId: 'c-eur', currencyCode: 'EUR' } });
    fixture.detectChanges();
    expect(host.querySelector('.quest--stamp')).toBeNull();
    expect(host.querySelector('.is-flashing')).toBeNull();
  });

  it('flashes a confirmed reserve with the server amount', () => {
    const motion = TestBed.inject(MotionService);
    const events = TestBed.inject(MotionEventsService);
    motion.level.set('full');
    motion.systemReduced.set(false);
    const { fixture, host } = render({ funds: [fund()] });

    events.publishDataChange({ kind: 'reserve', entityId: 'f-1', amount: { amount: '100.00', currencyId: 'c-eur', currencyCode: 'EUR' } });
    fixture.detectChanges();
    expect(host.querySelector('.is-flashing')).not.toBeNull();
    expect(host.querySelector('.rpg-flash__tag')?.textContent).toContain('в резерв');
  });
});
