import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { TEST_DUSK, TEST_DUSK_ID, TEST_THEME_REGISTRY, provideTestThemes } from '../../../core/theme/theme.testing';
import { ThemeService } from '../../../core/theme/theme.service';
import { FieldComponent } from '../field/field.component';
import { ColorInputComponent } from './color-input.component';
import { hexToHsv, hsvToHex, parseHexColor } from './color-math';

@Component({
  standalone: true,
  imports: [ColorInputComponent, FieldComponent, ReactiveFormsModule],
  template: `
    <app-field label="Цвет">
      <app-color-input [formControl]="control" />
    </app-field>
  `,
})
class HostComponent {
  readonly control = new FormControl<string>('', { nonNullable: true });
}

const INDIGO_GLASS_PALETTE = TEST_THEME_REGISTRY.themes[0].palette;

describe('ColorInputComponent', () => {
  let fixture: ComponentFixture<HostComponent>;
  let host: HostComponent;
  let theme: ThemeService;

  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({ imports: [HostComponent], providers: [provideTestThemes()] }).compileComponents();
    theme = TestBed.inject(ThemeService);
    theme.setTheme('indigo-glass');
    fixture = TestBed.createComponent(HostComponent);
    host = fixture.componentInstance;
    fixture.detectChanges();
  });

  afterEach(() => localStorage.clear());

  const root = () => fixture.nativeElement as HTMLElement;
  const text = () => root().querySelector('.app-color-input__text') as HTMLInputElement;
  const swatch = () => root().querySelector('.app-color-input__swatch') as HTMLButtonElement;
  const panel = () => root().querySelector('[role="dialog"]') as HTMLElement | null;
  const options = () => Array.from(root().querySelectorAll<HTMLButtonElement>('.app-color-input__option'));
  const hexes = () => options().map((button) => button.getAttribute('aria-label')?.split(', ')[1]);

  function type(value: string): void {
    text().value = value;
    text().dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  function openPalette(): void {
    text().click();
    fixture.detectChanges();
  }

  it('is labelled by the field and shows the typed text as the value', () => {
    expect((root().querySelector('label') as HTMLLabelElement).htmlFor).toBe(text().id);
    type('#4f46e5');
    expect(host.control.value).toBe('#4f46e5');
    expect(swatch().classList).not.toContain('is-empty');
  });

  it('keeps a non-HEX value as typed and shows an empty swatch', () => {
    host.control.setValue('red');
    fixture.detectChanges();
    expect(text().value).toBe('red');
    expect(host.control.value).toBe('red');
    expect(swatch().classList).toContain('is-empty');
  });

  it('opens the ten colours of the current theme on a click in the text box', () => {
    expect(panel()).toBeNull();
    openPalette();
    expect(panel()).not.toBeNull();
    expect(text().getAttribute('aria-expanded')).toBe('true');
    expect(hexes()).toEqual(INDIGO_GLASS_PALETTE.map((color) => color.hex));
    expect(options().length).toBe(10);
  });

  it('offers the other theme palette after a theme switch', () => {
    theme.setTheme(TEST_DUSK_ID);
    openPalette();
    expect(hexes()).toEqual(TEST_DUSK.palette.map((color) => color.hex));
  });

  it('writes the chosen palette colour and closes the panel', () => {
    openPalette();
    const second = INDIGO_GLASS_PALETTE[1];
    options()[1].click();
    fixture.detectChanges();
    expect(host.control.value).toBe(second.hex);
    expect(text().value).toBe(second.hex);
    expect(panel()).toBeNull();
  });

  it('marks the current colour in the panel regardless of letter case', () => {
    const first = INDIGO_GLASS_PALETTE[0];
    host.control.setValue(first.hex.toLowerCase());
    fixture.detectChanges();
    openPalette();
    expect(options()[0].getAttribute('aria-pressed')).toBe('true');
    expect(options()[1].getAttribute('aria-pressed')).toBe('false');
  });

  it('closes the panel on Escape', () => {
    openPalette();
    panel()!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    fixture.detectChanges();
    expect(panel()).toBeNull();
  });

  it('closes the panel on a mousedown outside', () => {
    openPalette();
    document.body.dispatchEvent(new MouseEvent('mousedown', { bubbles: true }));
    fixture.detectChanges();
    expect(panel()).toBeNull();
  });

  describe('colour picker (swatch)', () => {
    const svArea = () => root().querySelector('.app-color-input__sv') as HTMLElement;
    const hueBar = () => root().querySelector('.app-color-input__hue') as HTMLElement;
    const picker = () => root().querySelector('[role="dialog"][aria-label="Выбор цвета"]') as HTMLElement | null;

    function openPicker(): void {
      swatch().click();
      fixture.detectChanges();
    }

    function key(target: HTMLElement, name: string, shiftKey = false): void {
      target.dispatchEvent(new KeyboardEvent('keydown', { key: name, shiftKey, bubbles: true }));
      fixture.detectChanges();
    }

    function pointer(target: HTMLElement, clientX: number, clientY: number): void {
      target.getBoundingClientRect = () => ({ left: 0, top: 0, width: 200, height: 100, right: 200, bottom: 100, x: 0, y: 0, toJSON: () => ({}) });
      const event = new MouseEvent('pointerdown', { clientX, clientY, bubbles: true }) as PointerEvent;
      Object.defineProperty(event, 'pointerId', { value: 1 });
      target.dispatchEvent(event);
      fixture.detectChanges();
    }

    it('opens the app-drawn picker on a click on the swatch, not the theme palette', () => {
      openPicker();
      expect(picker()).not.toBeNull();
      expect(swatch().getAttribute('aria-expanded')).toBe('true');
      expect(options().length).toBe(0);
      expect(root().querySelector('input[type="color"]')).toBeNull();
    });

    it('starts at the current colour, else at the first theme colour, without changing the value', () => {
      openPicker();
      expect(root().querySelector('.app-color-input__hex')?.textContent?.trim()).toBe(INDIGO_GLASS_PALETTE[0].hex);
      expect(host.control.value).toBe('');
      swatch().click();
      fixture.detectChanges();
      type('#3366cc');
      openPicker();
      expect(root().querySelector('.app-color-input__hex')?.textContent?.trim()).toBe('#3366CC');
    });

    it('writes an upper-case #RRGGBB from a point in the saturation/brightness square', () => {
      type('#FF0000');
      openPicker();
      pointer(svArea(), 200, 0); // full saturation, full brightness, red hue
      expect(host.control.value).toBe('#FF0000');
      pointer(svArea(), 0, 0); // no saturation → white
      expect(host.control.value).toBe('#FFFFFF');
      pointer(svArea(), 0, 100); // no brightness → black
      expect(host.control.value).toBe('#000000');
    });

    it('changes the hue from the hue bar and keeps it while the colour is grey', () => {
      type('#FF0000');
      openPicker();
      pointer(hueBar(), 0, 0);
      expect(host.control.value).toBe('#FF0000');
      key(hueBar(), 'End');
      expect(hueBar().getAttribute('aria-valuenow')).toBe('359');
      pointer(svArea(), 0, 50); // grey
      pointer(svArea(), 200, 0); // back to full saturation — hue 359 is kept
      expect(host.control.value).toBe('#FF0004');
    });

    it('moves by keyboard: arrows in the square and on the hue bar', () => {
      type('#FF0000');
      openPicker();
      key(svArea(), 'ArrowDown', true); // brightness −10%
      expect(host.control.value).toBe('#E60000');
      key(hueBar(), 'Home');
      key(hueBar(), 'ArrowRight', true); // hue 20°
      expect(hueBar().getAttribute('aria-valuenow')).toBe('20');
      expect(host.control.value).toBe('#E64D00');
    });

    it('closes on «Готово» and on Escape', () => {
      openPicker();
      (root().querySelector('.app-color-input__done') as HTMLButtonElement).click();
      fixture.detectChanges();
      expect(picker()).toBeNull();
      openPicker();
      key(svArea(), 'Escape');
      expect(picker()).toBeNull();
    });

    it('closes the theme palette when the picker is opened', () => {
      openPalette();
      openPicker();
      expect(options().length).toBe(0);
      expect(picker()).not.toBeNull();
    });
  });

  it('disables the text box and the swatch and does not open when disabled', () => {
    host.control.disable();
    fixture.detectChanges();
    expect(text().disabled).toBe(true);
    expect(swatch().disabled).toBe(true);
    text().dispatchEvent(new MouseEvent('click'));
    fixture.detectChanges();
    expect(panel()).toBeNull();
  });
});

describe('parseHexColor', () => {
  it('accepts #RRGGBB in any case, trimmed, and rejects other forms', () => {
    expect(parseHexColor(' #A1b2C3 ')).toBe('#A1b2C3');
    expect(parseHexColor('#abc')).toBeNull();
    expect(parseHexColor('red')).toBeNull();
    expect(parseHexColor('')).toBeNull();
    expect(parseHexColor(null)).toBeNull();
  });
});

describe('hsvToHex / hexToHsv', () => {
  it('converts the primary colours and back', () => {
    expect(hsvToHex({ h: 0, s: 1, v: 1 })).toBe('#FF0000');
    expect(hsvToHex({ h: 120, s: 1, v: 1 })).toBe('#00FF00');
    expect(hsvToHex({ h: 240, s: 1, v: 1 })).toBe('#0000FF');
    expect(hexToHsv('#0000FF')).toEqual({ h: 240, s: 1, v: 1 });
  });

  it('round-trips every theme colour', () => {
    for (const palette of TEST_THEME_REGISTRY.themes.map((definition) => definition.palette)) {
      for (const color of palette) {
        expect(hsvToHex(hexToHsv(color.hex))).toBe(color.hex);
      }
    }
  });

  it('gives hue 0 for grey and saturation 0 for black', () => {
    expect(hexToHsv('#808080').h).toBe(0);
    expect(hexToHsv('#000000')).toEqual({ h: 0, s: 0, v: 0 });
  });
});
