import { TestBed } from '@angular/core/testing';
import { ReservePositionViewModel, ReservePositionsComponent } from './reserve-positions.component';

const covered: ReservePositionViewModel = {
  id: 'a-1',
  label: 'Карта · весь кошелёк',
  nominalText: '300.00 EUR',
  equivalentText: null,
  coveredText: '340.00 USD (295.65 EUR)',
  deficitText: '4.35 EUR',
  missingRates: [],
};

describe('ReservePositionsComponent', () => {
  function render(positions: readonly ReservePositionViewModel[], label?: string) {
    TestBed.configureTestingModule({ imports: [ReservePositionsComponent] });
    const fixture = TestBed.createComponent(ReservePositionsComponent);
    fixture.componentRef.setInput('positions', positions);
    if (label) {
      fixture.componentRef.setInput('label', label);
    }
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  /** «dt dd» of a value: the term and the amount are separate cells. */
  const text = (node: Element | null) =>
    node ? Array.from(node.querySelectorAll('dt, dd')).map((cell) => (cell.textContent ?? '').replace(/\s+/g, ' ').trim()).join(' ') : '';
  const value = (el: HTMLElement, id: string, label: string) => text(el.querySelector(`li[data-allocation-id="${id}"] [data-label="${label}"]`));

  it('shows the nominal, the covered part and the shortfall of a position, each with its currency', () => {
    const el = render([covered], 'Позиции резерва: Отпуск');
    expect(el.querySelector('ul')?.getAttribute('aria-label')).toBe('Позиции резерва: Отпуск');
    expect(el.querySelector('.reserve-position__label')?.textContent?.trim()).toBe('Карта · весь кошелёк');
    expect(value(el, 'a-1', 'Номинал')).toBe('Номинал 300.00 EUR');
    expect(value(el, 'a-1', 'Покрыто')).toBe('Покрыто 340.00 USD (295.65 EUR)');
    expect(value(el, 'a-1', 'Не хватает')).toBe('Не хватает 4.35 EUR');
    expect(el.querySelector('[data-label="Эквивалент"]')).toBeNull();
    expect(el.querySelector('[data-label="Нет курса"]')).toBeNull();
  });

  it('shows the equivalent in the fund currency and no shortfall row for a covered position', () => {
    const el = render([{ ...covered, id: 'a-2', equivalentText: '100.00 EUR', coveredText: '110.00 USD', deficitText: null, nominalText: '110.00 USD' }]);
    expect(value(el, 'a-2', 'Эквивалент')).toBe('Эквивалент 100.00 EUR');
    expect(value(el, 'a-2', 'Покрыто')).toBe('Покрыто 110.00 USD');
    expect(el.querySelector('[data-label="Не хватает"]')).toBeNull();
    expect(el.querySelector('ul')?.getAttribute('aria-label')).toBe('Позиции резерва');
  });

  it('names every missing pair with the affected amount instead of a zero equivalent', () => {
    const el = render([
      {
        ...covered,
        id: 'a-3',
        coveredText: null,
        deficitText: null,
        missingRates: [
          { pairText: 'EUR → USD', amountText: '300.00 EUR' },
          { pairText: 'EUR → RUB', amountText: '300.00 EUR' },
        ],
      },
    ]);
    const missing = Array.from(el.querySelectorAll('[data-label="Нет курса"]')).map((node) => text(node));
    expect(missing).toEqual(['Нет курса EUR → USD 300.00 EUR', 'Нет курса EUR → RUB 300.00 EUR']);
    expect(el.querySelector('[data-label="Покрыто"]')).toBeNull();
    expect(el.textContent).not.toMatch(/\b0(\.00)? (USD|RUB)\b/);
  });

  it('renders nothing for a fund without positions', () => {
    expect(render([]).querySelector('ul')).toBeNull();
  });

  it('has no explanatory paragraph', () => {
    expect(render([covered]).querySelectorAll('p').length).toBe(0);
  });
});
