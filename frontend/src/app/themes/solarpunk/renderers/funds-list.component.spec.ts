import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import {
  FundCardViewModel,
  FundsListIntent,
  FundsListViewModel,
} from '../../../features/funds/view-models/funds-list.view-model';
import { SpFundsListComponent } from './funds-list.component';

const fund = (over: Partial<FundCardViewModel> = {}): FundCardViewModel => ({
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
  ...over,
});

function render(model: FundsListViewModel) {
  TestBed.configureTestingModule({ providers: [provideRouter([])] });
  const fixture = TestBed.createComponent(SpFundsListComponent);
  fixture.componentRef.setInput('vm', model);
  const intents: FundsListIntent[] = [];
  fixture.componentInstance.action.subscribe((i) => intents.push(i));
  fixture.detectChanges();
  return { el: fixture.nativeElement as HTMLElement, intents };
}

describe('SpFundsListComponent (solarpunk funds.list)', () => {
  it('shows the amounts as the VM gives them and emits every card intent', () => {
    const { el, intents } = render({ funds: [fund()] });
    expect(el.textContent).toContain('1 800.00 EUR');
    expect(el.textContent).toContain('3 000.00 EUR');
    expect(el.textContent).toContain('60%');
    el.querySelector<HTMLButtonElement>('.title-button')!.click();
    el.querySelector<HTMLButtonElement>('button[aria-label="Зарезервировать в фонде: Отпуск летом"]')!.click();
    el.querySelector<HTMLButtonElement>('button[aria-label="Расход в счёт фонда: Отпуск летом"]')!.click();
    el.querySelector<HTMLButtonElement>('button[aria-label="Действия с фондом: Отпуск летом"]')!.click();
    expect(intents.map((i) => i.type)).toEqual(['details', 'reserve', 'spend', 'more']);
    expect(intents.every((i) => i.fundId === 'f-1')).toBe(true);
  });

  it('marks «Цель достигнута» only for a goal reached by expenses', () => {
    const covered = render({ funds: [fund({ progress: 100, percentText: '100%' })] });
    expect(covered.el.textContent).not.toContain('Цель достигнута');
    TestBed.resetTestingModule();
    const reached = render({ funds: [fund({ reached: true, progress: 100, percentText: '100%' })] });
    expect(reached.el.textContent).toContain('Цель достигнута');
  });

  it('offers only «Действия» on a closed fund', () => {
    const { el } = render({ funds: [fund({ active: false, canSpend: false, canReserve: false })] });
    expect(el.querySelector('button[aria-label^="Зарезервировать"]')).toBeNull();
    expect(el.querySelector('button[aria-label^="Расход"]')).toBeNull();
    expect(el.querySelector('button[aria-label="Действия с фондом: Отпуск летом"]')).not.toBeNull();
  });
});
