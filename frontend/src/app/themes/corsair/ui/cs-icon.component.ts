import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { parseSvgShapeTable } from '@shared/ui/svg-shapes/svg-shapes';
import { SvgShapesComponent } from '@shared/ui/svg-shapes/svg-shapes.component';

/**
 * Corsair line icons (own drawings of the mockup, 24×24, 1.7 px stroke, `currentColor`). Decorative: always
 * `aria-hidden` — the accessible name is the text next to the icon.
 */
export const CS_ICONS = {
  compass: '<circle cx="12" cy="12" r="9"/><path d="M12 4.5l2 7.5-2 7.5-2-7.5z" fill="currentColor" fill-opacity=".25"/><path d="M4.5 12l7.5-2 7.5 2-7.5 2z"/>',
  chest: '<path d="M3.5 10.5c0-4 3-6 8.5-6s8.5 2 8.5 6"/><rect x="3.5" y="10.5" width="17" height="9" rx="1"/><path d="M8 4.9v14.6M16 4.9v14.6"/><rect x="10.3" y="9" width="3.4" height="4" rx=".6" fill="currentColor" fill-opacity=".3"/>',
  log: '<path d="M5 4.5h11a2 2 0 0 1 2 2v13H7a2 2 0 0 1-2-2z"/><path d="M5 17.5a2 2 0 0 1 2-2h11M9 8h6M9 11h4"/><path d="M20.5 3.5l-6 7" stroke-width="1.4"/>',
  calendar: '<rect x="3.5" y="5.5" width="17" height="14" rx="1.5"/><path d="M3.5 10h17M8 3.5v4M16 3.5v4"/><path d="M6.5 15c1.2-1 2.3-1 3.5 0s2.3 1 3.5 0 2.3-1 3.5 0" stroke-width="1.3"/>',
  anchor: '<circle cx="12" cy="5.5" r="2"/><path d="M12 7.5v13M8 11h8M4.5 13.5c.5 4 3.5 7 7.5 7s7-3 7.5-7"/><path d="M3 15l1.5-1.8L6.3 15M17.7 15l1.8-1.8L21 15"/>',
  xmap: '<path d="M3.5 6.5l5-2 7 2 5-2v13l-5 2-7-2-5 2z"/><path d="M8.5 4.5v13M15.5 6.5v13" stroke-opacity=".5"/><path d="M10.5 9.5l3.5 3.5M14 9.5L10.5 13" stroke-width="2"/>',
  spyglass: '<path d="M3 15.5l12.5-7 2 3.5-12.5 7z"/><path d="M15.5 8.5l3-1.7 2 3.5-3 1.7"/><path d="M8 18.5l-1.5 3M10 17.5l1.5 3.5"/>',
  wheel: '<circle cx="12" cy="12" r="6"/><circle cx="12" cy="12" r="1.8"/><path d="M12 2.5v19M2.5 12h19M5.3 5.3l13.4 13.4M18.7 5.3L5.3 18.7"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  close: '<path d="M6 6l12 12M18 6L6 18"/>',
  chevron: '<path d="M9 6l6 6-6 6"/>',
  back: '<path d="M15 6l-6 6 6 6"/>',
  more: '<circle cx="5.5" cy="12" r="1.4" fill="currentColor"/><circle cx="12" cy="12" r="1.4" fill="currentColor"/><circle cx="18.5" cy="12" r="1.4" fill="currentColor"/>',
  transfer: '<path d="M4 8h14l-3.5-3.5M20 16H6l3.5 3.5"/>',
  flag: '<path d="M6 21V4M6 4.5h11l-2.5 3.5L17 11.5H6"/>',
  warn: '<path d="M12 3.5l9.5 16.5h-19z"/><path d="M12 10v4.5M12 17.3v.2" stroke-width="2.2"/>',
  check: '<path d="M5 12.5l4.5 4.5L19 7.5"/>',
  coin: '<circle cx="12" cy="12" r="8"/><circle cx="12" cy="12" r="5.5" stroke-opacity=".5"/><path d="M12 9v6"/>',
  palette: '<path d="M12 3.5a8.5 8.5 0 1 0 0 17c1.4 0 1.8-1 1.3-2-.6-1.2.2-2.5 1.6-2.5H17a3.5 3.5 0 0 0 3.5-3.5c0-5-3.8-9-8.5-9z"/><circle cx="7.5" cy="11" r="1.2" fill="currentColor"/><circle cx="11" cy="7.5" r="1.2" fill="currentColor"/><circle cx="15.5" cy="8.5" r="1.2" fill="currentColor"/>',
  exit: '<path d="M14 4.5h4.5v15H14M10 8l-4 4 4 4M6 12h9"/>',
  scroll: '<path d="M7 4.5h11v12a3 3 0 0 1-3 3H6a2.5 2.5 0 0 1 0-5h1z"/><path d="M7 14.5V4.5a2 2 0 0 0-4 0v2h4M10.5 8.5h4.5M10.5 11.5h4.5"/>',
  seal: '<circle cx="12" cy="12" r="7"/><path d="M12 7.5l1.3 2.9 3.1.3-2.4 2 .8 3.1-2.8-1.7-2.8 1.7.8-3.1-2.4-2 3.1-.3z" fill="currentColor"/>',
  tide: '<path d="M3 18c2-2 4-2 6 0s4 2 6 0 4-2 6 0"/><path d="M12 3v10M8.5 9.5L12 13l3.5-3.5"/>',
  wave: '<path d="M3 9c2-2 4-2 6 0s4 2 6 0 4-2 6 0M3 15c2-2 4-2 6 0s4 2 6 0 4-2 6 0"/>',
  history: '<path d="M3 12a9 9 0 1 0 3-6.7L3 8"/><path d="M3 3v5h5M12 7v5l3 2"/>',
  'rail-in': '<path d="M15 6l-6 6 6 6"/><path d="M20 4v16" stroke-opacity=".5"/>',
  'rail-out': '<path d="M9 6l6 6-6 6"/><path d="M4 4v16" stroke-opacity=".5"/>',
} as const;

export type CsIconName = keyof typeof CS_ICONS;

/** Parsed once; rendered by templates, not innerHTML (review MINOR-6). */
const CS_ICON_SHAPES = parseSvgShapeTable(CS_ICONS);

@Component({
  selector: 'crs-icon',
  standalone: true,
  imports: [SvgShapesComponent],
  template: `<svg
    viewBox="0 0 24 24"
    [attr.width]="size()"
    [attr.height]="size()"
    fill="none"
    stroke="currentColor"
    stroke-width="1.7"
    stroke-linecap="round"
    stroke-linejoin="round"
    aria-hidden="true"
    focusable="false"
  ><g [lwSvgShapes]="shapes()"></g></svg>`,
  styles: `
    :host {
      display: inline-flex;
      flex: none;
      line-height: 0;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsIconComponent {
  readonly name = input.required<CsIconName>();
  readonly size = input(20);

  protected readonly shapes = computed(() => CS_ICON_SHAPES[this.name()] ?? []);
}
