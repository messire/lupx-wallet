import { TestBed } from '@angular/core/testing';
import { SegmentedChoiceComponent, SegmentedChoiceOption } from './segmented-choice.component';

describe('SegmentedChoiceComponent (#138)', () => {
  const options: SegmentedChoiceOption[] = [
    { value: 'USD', label: 'USD', selected: true },
    { value: 'EUR', label: 'EUR', selected: false, unavailableReason: 'Нет курса USD → EUR' },
    { value: 'RSD', label: 'RSD', selected: false, unavailableReason: null },
  ];

  function render() {
    const fixture = TestBed.createComponent(SegmentedChoiceComponent);
    fixture.componentRef.setInput('label', 'Валюта карточки');
    fixture.componentRef.setInput('options', options);
    const chosen: string[] = [];
    fixture.componentInstance.choose.subscribe((value) => chosen.push(value));
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    document.body.appendChild(el);
    const buttons = Array.from(el.querySelectorAll<HTMLButtonElement>('button'));
    return { fixture, el, buttons, chosen };
  }

  it('renders every option as an adjacent native button in a labelled group, the active one aria-pressed', () => {
    const { el, buttons } = render();
    expect(el.querySelector('[role="group"]')?.getAttribute('aria-label')).toBe('Валюта карточки');
    expect(buttons.map((button) => button.type)).toEqual(['button', 'button', 'button']);
    expect(buttons.map((button) => button.getAttribute('aria-pressed'))).toEqual(['true', 'false', 'false']);
  });

  it('marks an unavailable option and keeps it selectable; the reason is in the title and for screen readers', () => {
    const { buttons, chosen } = render();
    expect(buttons[1].classList).toContain('segmented-choice__item--unavailable');
    expect(buttons[1].title).toBe('Нет курса USD → EUR');
    expect(buttons[1].querySelector('.visually-hidden')?.textContent).toContain('недоступна: Нет курса USD → EUR');
    expect(buttons[2].hasAttribute('title')).toBe(false);
    buttons[1].click();
    expect(chosen).toEqual(['EUR']);
  });

  it('arrows, Home and End move the focus between the buttons (wrapping), Enter/Space stay native', () => {
    const { el, buttons } = render();
    const press = (key: string) => {
      const event = new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true });
      document.activeElement!.dispatchEvent(event);
      return event;
    };
    buttons[0].focus();
    expect(press('ArrowRight').defaultPrevented).toBe(true);
    expect(document.activeElement).toBe(buttons[1]);
    press('End');
    expect(document.activeElement).toBe(buttons[2]);
    press('ArrowRight');
    expect(document.activeElement).toBe(buttons[0]);
    press('ArrowLeft');
    expect(document.activeElement).toBe(buttons[2]);
    press('Home');
    expect(document.activeElement).toBe(buttons[0]);
    expect(press('Enter').defaultPrevented).toBe(false);
    el.remove();
  });
});
