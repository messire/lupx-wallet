import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  HostListener,
  Injector,
  afterNextRender,
  computed,
  forwardRef,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { THEME_PALETTES } from '../../../core/theme/theme-palettes';
import { ThemeService } from '../../../core/theme/theme.service';
import { AnchoredPanelDirective } from '../popover/anchored-panel.directive';
import { FieldComponent } from '../field/field.component';
import { Hsv, clamp01, hexToHsv, hsvToHex, parseHexColor } from './color-math';

export { parseHexColor } from './color-math';

let nextId = 0;

/** Which panel is open: the theme colours (from the text box) or the free colour picker (from the swatch). */
export type ColorInputPanel = 'palette' | 'picker';

/** Keyboard steps of the picker sliders. */
const SV_STEP = 0.02;
const SV_STEP_LARGE = 0.1;
const HUE_STEP = 2;
const HUE_STEP_LARGE = 20;

/**
 * Colour field (`#RRGGBB` text) with two ways to pick a colour (03 §3.1 «палитра доступных swatches + HEX»;
 * owner's request 2026-12-02):
 *
 * - a click (or ArrowDown) in the text box opens the ten colours of the current theme (`THEME_PALETTES`);
 *   choosing one writes its HEX and closes the panel;
 * - a click on the round swatch next to the text box opens a colour picker: a saturation/brightness square and
 *   a hue bar, drawn by the app in the theme style (ADR-0009 §6 — no browser-drawn pickers). The colour is written
 *   live as upper-case `#RRGGBB`; «Готово», Escape, a click outside close it.
 *
 * The value is the text as typed (`''` when empty) — the same contract the plain text input had, so a stored
 * free-text value from an older version stays as it is and the caller keeps its own hint for an invalid format.
 * The swatch shows the colour only when the text is a valid `#RRGGBB`; otherwise it shows an empty dashed ring.
 * Inside an `app-field` the text box takes id/aria-* from the field, like `FieldControlDirective`.
 */
@Component({
  selector: 'app-color-input',
  standalone: true,
  imports: [AnchoredPanelDirective],
  templateUrl: './color-input.component.html',
  styleUrl: './color-input.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => ColorInputComponent), multi: true }],
})
export class ColorInputComponent implements ControlValueAccessor {
  protected readonly field = inject(FieldComponent, { optional: true });
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly theme = inject(ThemeService);
  private readonly textInput = viewChild.required<ElementRef<HTMLInputElement>>('textInput');
  private readonly swatchButton = viewChild.required<ElementRef<HTMLButtonElement>>('swatchButton');
  private readonly wrapper = viewChild.required<ElementRef<HTMLElement>>('wrapper');
  private readonly paletteGrid = viewChild<ElementRef<HTMLElement>>('paletteGrid');
  private readonly svArea = viewChild<ElementRef<HTMLElement>>('svArea');

  readonly placeholder = input('#RRGGBB');
  /** Accessible name when no `app-field` label points at the text box. */
  readonly ariaLabel = input<string | null>(null);

  private readonly uid = nextId++;
  readonly paletteId = `app-color-input-palette-${this.uid}`;
  readonly pickerId = `app-color-input-picker-${this.uid}`;

  readonly value = signal('');
  readonly disabled = signal(false);
  readonly openPanel = signal<ColorInputPanel | null>(null);
  /** Picker state; kept as HSV so the hue is not lost while the colour is grey or black. */
  readonly hsv = signal<Hsv>({ h: 0, s: 0, v: 1 });

  /** Colours offered in the palette — those of the theme in use right now. */
  readonly palette = computed(() => THEME_PALETTES[this.theme.theme()]);
  /** The valid colour shown in the swatch, or `null` (empty ring). */
  readonly previewColor = computed(() => parseHexColor(this.value()));
  readonly pickerHex = computed(() => hsvToHex(this.hsv()));
  /** Pure hue behind the saturation/brightness square. */
  readonly hueColor = computed(() => hsvToHex({ h: this.hsv().h, s: 1, v: 1 }));
  readonly svLabel = computed(() => {
    const { s, v } = this.hsv();
    return `${this.pickerHex()}, насыщенность ${Math.round(s * 100)}%, яркость ${Math.round(v * 100)}%`;
  });
  /** A 2-D slider has no single number; the brightness is given, the full state is in `aria-valuetext`. */
  readonly svValueNow = computed(() => Math.round(this.hsv().v * 100));
  readonly hueValueNow = computed(() => Math.round(this.hsv().h));
  readonly wrapperElement = computed(() => this.wrapper().nativeElement);

  private onChange: (value: string) => void = () => {};
  private onTouched: () => void = () => {};

  // ---- ControlValueAccessor ----

  writeValue(value: string | null): void {
    this.value.set(value ?? '');
  }

  registerOnChange(fn: (value: string) => void): void {
    this.onChange = fn;
  }

  registerOnTouched(fn: () => void): void {
    this.onTouched = fn;
  }

  setDisabledState(isDisabled: boolean): void {
    this.disabled.set(isDisabled);
    if (isDisabled) {
      this.openPanel.set(null);
    }
  }

  // ---- Text box → theme palette ----

  onTextInput(text: string): void {
    this.setValue(text);
  }

  onTextClick(): void {
    this.open('palette');
  }

  onTextBlur(event: FocusEvent): void {
    if (!this.containsFocusTarget(event)) {
      this.openPanel.set(null);
      this.onTouched();
    }
  }

  onTextKeydown(event: KeyboardEvent): void {
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      this.open('palette');
      afterNextRender(() => this.focusPaletteOption(), { injector: this.injector });
    } else if (event.key === 'Escape' && this.openPanel()) {
      event.preventDefault();
      event.stopPropagation(); // inside a dialog: close the panel, not the dialog
      this.close(false);
    }
  }

  choose(hex: string): void {
    this.setValue(hex);
    this.close(true);
  }

  isSelected(hex: string): boolean {
    return this.previewColor()?.toUpperCase() === hex;
  }

  onPaletteKeydown(event: KeyboardEvent): void {
    const step = { ArrowLeft: -1, ArrowUp: -5, ArrowRight: 1, ArrowDown: 5 }[event.key];
    if (step) {
      event.preventDefault();
      this.movePaletteFocus(step);
    }
  }

  // ---- Swatch → colour picker ----

  togglePicker(): void {
    if (this.openPanel() === 'picker') {
      this.close(false);
      return;
    }
    this.hsv.set(hexToHsv(this.previewColor() ?? this.palette()[0].hex));
    this.open('picker');
    afterNextRender(() => this.svArea()?.nativeElement.focus(), { injector: this.injector });
  }

  onSvPointer(event: PointerEvent): void {
    const area = event.currentTarget as HTMLElement;
    if (event.type === 'pointerdown') {
      area.setPointerCapture?.(event.pointerId);
      area.focus();
    } else if (!area.hasPointerCapture?.(event.pointerId)) {
      return;
    }
    event.preventDefault();
    const rect = area.getBoundingClientRect();
    if (!rect.width || !rect.height) {
      return;
    }
    this.setHsv({
      ...this.hsv(),
      s: clamp01((event.clientX - rect.left) / rect.width),
      v: clamp01(1 - (event.clientY - rect.top) / rect.height),
    });
  }

  onHuePointer(event: PointerEvent): void {
    const bar = event.currentTarget as HTMLElement;
    if (event.type === 'pointerdown') {
      bar.setPointerCapture?.(event.pointerId);
      bar.focus();
    } else if (!bar.hasPointerCapture?.(event.pointerId)) {
      return;
    }
    event.preventDefault();
    const rect = bar.getBoundingClientRect();
    if (!rect.width) {
      return;
    }
    this.setHsv({ ...this.hsv(), h: Math.min(clamp01((event.clientX - rect.left) / rect.width) * 360, 359) });
  }

  onSvKeydown(event: KeyboardEvent): void {
    const step = event.shiftKey ? SV_STEP_LARGE : SV_STEP;
    const { s, v } = this.hsv();
    const next = {
      ArrowLeft: { s: s - step, v },
      ArrowRight: { s: s + step, v },
      ArrowDown: { s, v: v - step },
      ArrowUp: { s, v: v + step },
    }[event.key];
    if (next) {
      event.preventDefault();
      this.setHsv({ ...this.hsv(), s: clamp01(next.s), v: clamp01(next.v) });
    }
  }

  onHueKeydown(event: KeyboardEvent): void {
    const step = event.shiftKey ? HUE_STEP_LARGE : HUE_STEP;
    const h = this.hsv().h;
    const next = { ArrowLeft: h - step, ArrowDown: h - step, ArrowRight: h + step, ArrowUp: h + step, Home: 0, End: 359 }[event.key];
    if (next !== undefined) {
      event.preventDefault();
      this.setHsv({ ...this.hsv(), h: Math.min(Math.max(next, 0), 359) });
    }
  }

  donePicker(): void {
    this.close(false);
    this.swatchButton().nativeElement.focus();
  }

  // ---- Both panels ----

  onPanelKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape') {
      event.preventDefault();
      event.stopPropagation(); // inside a dialog: close the panel, not the dialog
      const wasPicker = this.openPanel() === 'picker';
      this.close(!wasPicker);
      if (wasPicker) {
        this.swatchButton().nativeElement.focus();
      }
    }
  }

  onPanelFocusout(event: FocusEvent): void {
    if (!this.containsFocusTarget(event)) {
      this.close(false);
      this.onTouched();
    }
  }

  @HostListener('document:mousedown', ['$event'])
  onDocumentMousedown(event: MouseEvent): void {
    if (this.openPanel() && !this.host.nativeElement.contains(event.target as Node)) {
      this.close(false);
    }
  }

  private open(panel: ColorInputPanel): void {
    if (!this.disabled()) {
      this.openPanel.set(panel);
    }
  }

  private close(returnFocusToText: boolean): void {
    this.openPanel.set(null);
    if (returnFocusToText) {
      this.textInput().nativeElement.focus();
    }
  }

  private setHsv(hsv: Hsv): void {
    this.hsv.set(hsv);
    this.setValue(hsvToHex(hsv));
  }

  private setValue(value: string): void {
    if (value !== this.value()) {
      this.value.set(value);
      this.onChange(value);
    }
  }

  private paletteOptions(): HTMLButtonElement[] {
    return Array.from(this.paletteGrid()?.nativeElement.querySelectorAll<HTMLButtonElement>('button') ?? []);
  }

  private focusPaletteOption(): void {
    const buttons = this.paletteOptions();
    (buttons.find((button) => button.getAttribute('aria-pressed') === 'true') ?? buttons[0])?.focus();
  }

  private movePaletteFocus(step: number): void {
    const buttons = this.paletteOptions();
    const current = buttons.indexOf(document.activeElement as HTMLButtonElement);
    const next = Math.min(Math.max((current < 0 ? 0 : current) + step, 0), buttons.length - 1);
    buttons[next]?.focus();
  }

  private containsFocusTarget(event: FocusEvent): boolean {
    const next = event.relatedTarget as Node | null;
    return !!next && this.host.nativeElement.contains(next);
  }
}
