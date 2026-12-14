import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { ICON_RECENTS_KEY } from '../icon-catalog/operation-type-icon-recents';
import { operationTypeIconsOfGroup } from '../operation-type-icons';
import { ICON_PICKER_COLUMNS, OperationTypeIconPickerComponent } from './operation-type-icon-picker.component';

@Component({
  standalone: true,
  imports: [OperationTypeIconPickerComponent, ReactiveFormsModule],
  template: `<app-operation-type-icon-picker [formControl]="control" ariaLabel="Иконка" />`,
})
class HostComponent {
  readonly control = new FormControl<string | null>(null);
}

describe('OperationTypeIconPickerComponent (issue #108)', () => {
  let fixture: ComponentFixture<HostComponent>;
  let control: FormControl<string | null>;

  async function setup(value: string | null = null): Promise<void> {
    await TestBed.configureTestingModule({ imports: [HostComponent] }).compileComponents();
    fixture = TestBed.createComponent(HostComponent);
    control = fixture.componentInstance.control;
    control.setValue(value);
    fixture.detectChanges();
  }

  beforeEach(() => localStorage.clear());
  afterEach(() => fixture?.destroy());

  const root = () => fixture.nativeElement as HTMLElement;
  const trigger = () => root().querySelector('.oip__trigger') as HTMLButtonElement;
  const search = () => root().querySelector('.oip__search') as HTMLInputElement;
  const options = () => Array.from(root().querySelectorAll<HTMLButtonElement>('.oip__option'));
  const option = (label: string) => options().find((button) => button.getAttribute('aria-label') === label)!;
  const none = () => root().querySelector('.oip__none') as HTMLButtonElement;
  const headings = () => Array.from(root().querySelectorAll('.oip__heading')).map((el) => el.textContent?.trim());
  const open = () => {
    trigger().click();
    fixture.detectChanges();
  };
  const type = (text: string) => {
    search().value = text;
    search().dispatchEvent(new Event('input'));
    fixture.detectChanges();
  };
  const key = (target: Element, name: string) => {
    target.dispatchEvent(new KeyboardEvent('keydown', { key: name, bubbles: true, cancelable: true }));
    fixture.detectChanges();
  };

  it('shows the current value on the button; the panel is not in the DOM until opened', async () => {
    await setup('beer');
    expect(trigger().textContent).toContain('Пиво');
    expect(trigger().getAttribute('aria-label')).toBe('Иконка: Пиво');
    expect(trigger().getAttribute('aria-expanded')).toBe('false');
    expect(root().querySelector('.oip__panel')).toBeNull();
    open();
    expect(trigger().getAttribute('aria-expanded')).toBe('true');
    expect(option('Пиво').getAttribute('aria-selected')).toBe('true');
    expect(option('Пиво').tabIndex).toBe(0);
  });

  it('opens on the group of the current icon and renders only that group', async () => {
    await setup('chicken');
    open();
    expect(headings()).toEqual(['Продукты']);
    expect(options()).toHaveLength(operationTypeIconsOfGroup('groceries').length);
    const transport = Array.from(root().querySelectorAll<HTMLButtonElement>('.oip__group')).find(
      (button) => button.textContent?.trim() === 'Транспорт',
    )!;
    transport.click();
    fixture.detectChanges();
    expect(headings()).toEqual(['Транспорт']);
    expect(transport.getAttribute('aria-pressed')).toBe('true');
  });

  it('search covers every group by Russian and English words; groups are hidden while searching', async () => {
    await setup();
    open();
    type('пиво');
    expect(options()[0].getAttribute('aria-label')).toBe('Пиво');
    expect(root().querySelector('.oip__groups')).toBeNull();
    type('taxi');
    expect(options()[0].getAttribute('aria-label')).toBe('Такси');
    type('zzzqqq');
    expect(options()).toHaveLength(0);
    expect(root().textContent).toContain('Ничего не найдено');
  });

  it('a click chooses the icon, closes the panel and remembers it in «Недавние» without repeats', async () => {
    await setup();
    open();
    type('курица');
    option('Курица и птица').click();
    fixture.detectChanges();
    expect(control.value).toBe('chicken');
    expect(control.dirty).toBe(true);
    expect(root().querySelector('.oip__panel')).toBeNull();
    expect(trigger().textContent).toContain('Курица и птица');
    open();
    type('такси');
    option('Такси').click();
    fixture.detectChanges();
    open();
    option('Такси').click();
    fixture.detectChanges();
    open();
    expect(headings()[0]).toBe('Недавние');
    const recent = Array.from(root().querySelectorAll('.oip__section')[0].querySelectorAll('.oip__option')).map((el) =>
      el.getAttribute('aria-label'),
    );
    expect(recent).toEqual(['Такси', 'Курица и птица']);
    expect(JSON.parse(localStorage.getItem(ICON_RECENTS_KEY)!)).toEqual(['taxi', 'chicken']);
  });

  it('«Без иконки» sets null and is the selected option for an empty value', async () => {
    await setup('beer');
    open();
    none().click();
    fixture.detectChanges();
    expect(control.value).toBeNull();
    expect(trigger().textContent).toContain('Без иконки');
    open();
    expect(none().getAttribute('aria-selected')).toBe('true');
  });

  it('Escape and a second click on the button close without changing the value', async () => {
    await setup('beer');
    open();
    type('такси');
    key(search(), 'Escape');
    expect(search().value).toBe('');
    key(search(), 'Escape');
    expect(root().querySelector('.oip__panel')).toBeNull();
    expect(control.value).toBe('beer');
    expect(control.dirty).toBe(false);
    open();
    key(option('Пиво'), 'Escape');
    expect(root().querySelector('.oip__panel')).toBeNull();
    open();
    trigger().click();
    fixture.detectChanges();
    expect(root().querySelector('.oip__panel')).toBeNull();
    expect(control.value).toBe('beer');
  });

  it('arrow keys move the roving focus over the grid by cells and rows; Enter in the search takes the first hit', async () => {
    await setup('food');
    open();
    const icons = operationTypeIconsOfGroup('groceries');
    const grid = root().querySelector('[role="listbox"]') as HTMLElement;
    expect(document.activeElement).toBe(search());
    key(search(), 'ArrowDown');
    expect(document.activeElement?.getAttribute('aria-label')).toBe(icons[0].label);
    key(grid, 'ArrowRight');
    expect(document.activeElement?.getAttribute('aria-label')).toBe(icons[1].label);
    key(grid, 'ArrowDown');
    expect(document.activeElement?.getAttribute('aria-label')).toBe(icons[1 + ICON_PICKER_COLUMNS].label);
    key(grid, 'ArrowUp');
    key(grid, 'ArrowUp');
    expect(document.activeElement).toBe(none());
    key(grid, 'End');
    expect(document.activeElement?.getAttribute('aria-label')).toBe(icons.at(-1)!.label);
    key(grid, 'Home');
    expect(document.activeElement).toBe(none());
    expect(Array.from(root().querySelectorAll('[role="option"][tabindex="0"]'))).toEqual([none()]);
    type('пиво');
    key(search(), 'Enter');
    expect(control.value).toBe('beer');
  });

  it('keeps an unknown stored key until another icon is chosen', async () => {
    await setup('zz-from-the-future');
    expect(trigger().textContent).toContain('Неизвестная иконка');
    open();
    trigger().click();
    fixture.detectChanges();
    expect(control.value).toBe('zz-from-the-future');
  });

  it('works when the storage is unavailable', async () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('denied');
    });
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('denied');
    });
    await setup();
    open();
    type('пиво');
    option('Пиво').click();
    fixture.detectChanges();
    expect(control.value).toBe('beer');
    vi.restoreAllMocks();
  });

  it('is disabled with the control', async () => {
    await setup('beer');
    control.disable();
    fixture.detectChanges();
    expect(trigger().disabled).toBe(true);
  });
});
