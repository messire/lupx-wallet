import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { parseSvgShapeTable } from '@shared/ui/svg-shapes/svg-shapes';
import { SvgShapesComponent } from '@shared/ui/svg-shapes/svg-shapes.component';

/**
 * The RPG theme's own line icons (rpg.md «Иконки — собственный линейный набор 24 px / 1.6 px», drawn for the
 * approved mockup). Decorative only: every icon sits next to a visible term or inside a named control.
 */
const RPG_ICON_PATHS = {
  camp: '<path d="M3 20h18"/><path d="M12 5 4.5 20"/><path d="M12 5l7.5 15"/><path d="M12 12.5 9.5 20"/><path d="M12 12.5l2.5 7.5"/><path d="M12 5V2.5l3 1.2-3 1.2"/>',
  pouch:
    '<path d="M9 7.5 7.5 4.5c1.5-.8 3-1 4.5-1s3 .2 4.5 1L15 7.5"/><path d="M9 7.5h6"/><path d="M9.2 7.5C6 10 4.5 13 4.5 16c0 2.6 2.8 4 7.5 4s7.5-1.4 7.5-4c0-3-1.5-6-4.7-8.5"/><path d="M12 12v4"/><path d="M10.5 13.2c0-.7.7-1.2 1.5-1.2s1.5.5 1.5 1.2"/>',
  book: '<path d="M3.5 5.5C6.5 4 9.5 4 12 5.8V20c-2.5-1.6-5.5-1.6-8.5 0z"/><path d="M20.5 5.5C17.5 4 14.5 4 12 5.8V20c2.5-1.6 5.5-1.6 8.5 0z"/><path d="M6 9h3.5M6 12h3.5M14.5 9H18M14.5 12H18"/>',
  scroll:
    '<path d="M7 4h11a2 2 0 0 1 2 2v1h-3"/><path d="M17 6v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2v-1h11"/><path d="M7 4a2 2 0 0 0-2 2v11"/><path d="M8.5 8.5h5M8.5 11.5h5M8.5 14.5h3"/>',
  oath: '<path d="M12 3l7 2.8V11c0 4.6-3 7.8-7 10-4-2.2-7-5.4-7-10V5.8z"/><path d="M12 7.5v8M8.8 10.5h6.4"/>',
  banner: '<path d="M6 21V3.5"/><path d="M6 4.5h11.5l-2.5 4 2.5 4H6"/><circle cx="6" cy="3" r="1"/>',
  orb: '<circle cx="12" cy="10" r="6.5"/><path d="M8.5 21h7M9.5 16.2 8.5 21M14.5 16.2l1 4.8"/><path d="M9 9.2a3.2 3.2 0 0 1 3-2.6"/>',
  anvil:
    '<path d="M3 7.5h12.5c.4 2.4 2.4 3.6 5.5 3.6v1.4h-5.6c-1 0-1.8.8-1.8 1.8V16h2.4v3.5H7.5V16h2.4v-1.7c0-1-.8-1.8-1.8-1.8H6.2C4.4 12.5 3 11 3 9.3z"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  chevron: '<path d="M9 6l6 6-6 6"/>',
  'chevron-left': '<path d="M15 6l-6 6 6 6"/>',
  down: '<path d="M6 9l6 6 6-6"/>',
  arrow: '<path d="M4 12h15M14 7l5 5-5 5"/>',
  swap: '<path d="M4 8h14l-3.5-3.5"/><path d="M20 16H6l3.5 3.5"/>',
  alert: '<path d="M12 3.5 21.5 20h-19z"/><path d="M12 10v4.5"/><circle cx="12" cy="17.2" r=".6" fill="currentColor"/>',
  check: '<path d="M5 12.5l4.5 4.5L19 7.5"/>',
  seal: '<circle cx="12" cy="10" r="6"/><path d="M8.5 15l-1.8 6 5.3-2.6 5.3 2.6-1.8-6"/><path d="M9.5 10l1.8 1.8 3.2-3.4"/>',
  hourglass: '<path d="M6.5 3.5h11M6.5 20.5h11"/><path d="M7.5 3.5c0 4.5 4.5 5.5 4.5 8.5s-4.5 4-4.5 8.5M16.5 3.5c0 4.5-4.5 5.5-4.5 8.5s4.5 4 4.5 8.5"/>',
  repeat: '<path d="M5 11V9a3 3 0 0 1 3-3h11l-3-3"/><path d="M19 13v2a3 3 0 0 1-3 3H5l3 3"/>',
  card: '<rect x="3" y="5.5" width="18" height="13" rx="2"/><path d="M3 9.5h18"/><path d="M7 14.5h4"/><path d="M15.5 13.2l1.3 1.3 1.3-1.3-1.3-1.3z"/>',
  chest: '<path d="M4 11a8 5.5 0 0 1 16 0v8.5H4z"/><path d="M4 12.5h16"/><path d="M10.8 12.5v3h2.4v-3"/><path d="M8 6.6V12.5M16 6.6V12.5"/>',
  coins:
    '<ellipse cx="9" cy="7" rx="5" ry="2.2"/><path d="M4 7v3.5c0 1.2 2.2 2.2 5 2.2s5-1 5-2.2V7"/><path d="M10 14.5c0 1.2 2.2 2.2 5 2.2s5-1 5-2.2v-3.4"/><path d="M14 10.6c.3 0 .7-.1 1-.1 2.8 0 5 1 5 2.2"/><path d="M10 14.5v3.3c0 1.2 2.2 2.2 5 2.2s5-1 5-2.2v-3.3"/>',
  lockchest: '<path d="M4 11a8 5.5 0 0 1 16 0v8.5H4z"/><path d="M4 12.5h16"/><rect x="10" y="13.5" width="4" height="3.5" rx=".6"/><path d="M10.8 13.5v-1.2a1.2 1.2 0 0 1 2.4 0v1.2"/>',
  quill: '<path d="M20 4c-6 .5-10.5 4.5-12 11.5L6.5 20"/><path d="M20 4c-.5 6-4.5 10-10.5 11"/><path d="M11 10.5l3 .5"/>',
  more: '<circle cx="6" cy="12" r="1.3" fill="currentColor"/><circle cx="12" cy="12" r="1.3" fill="currentColor"/><circle cx="18" cy="12" r="1.3" fill="currentColor"/>',
  satchel: '<path d="M5 9h14v10.5H5z"/><path d="M5 9c0-3 3-5 7-5s7 2 7 5"/><path d="M5 12.5h14"/><path d="M11 12.5v3h2v-3"/>',
  gem: '<path d="M7 4h10l4 5-9 11L3 9z"/><path d="M3 9h18M9 4l3 16M15 4l-3 16"/>',
  flame: '<path d="M12 21c-3.6 0-6-2.3-6-5.6 0-3.4 2.6-5 3.6-8.4 2.2 1.4 2.7 3.4 2.6 5 1-.6 1.6-1.8 1.7-3.1 2 1.6 4.1 4 4.1 6.5 0 3.3-2.4 5.6-6 5.6z"/>',
  retry: '<path d="M19 12a7 7 0 1 1-2.1-5"/><path d="M19 4.5v4h-4"/>',
  close: '<path d="M6 6l12 12M18 6 6 18"/>',
  calendar: '<rect x="3.5" y="5" width="17" height="15" rx="1.5"/><path d="M3.5 9.5h17M8 3v4M16 3v4"/>',
  archive: '<rect x="3.5" y="4.5" width="17" height="4" rx="1"/><path d="M5 8.5v11h14v-11"/><path d="M10 12.5h4"/>',
  palette:
    '<path d="M12 3a9 9 0 1 0 0 18h1a2 2 0 0 0 1-4c-1-1 0-2 2-2h2a3 3 0 0 0 3-3 9 9 0 0 0-9-9z"/><circle cx="7.5" cy="10" r=".8" fill="currentColor"/><circle cx="11" cy="6.5" r=".8" fill="currentColor"/><circle cx="16" cy="8" r=".8" fill="currentColor"/>',
  door: '<path d="M14 4h4a1 1 0 0 1 1 1v14a1 1 0 0 1-1 1h-4"/><path d="M5 20V5.5L13 3v18z"/><path d="M10 12h.01"/>',
  rail: '<rect x="3.5" y="4.5" width="17" height="15" rx="1.5"/><path d="M9 4.5v15"/>',
  sigil: '<path d="M12 2.5 20 7v10l-8 4.5L4 17V7z"/><path d="M9 8v8h6"/><path d="M12 8v5"/>',
} as const;

export type RpgIconName = keyof typeof RPG_ICON_PATHS;

/** Parsed once; rendered by templates, not innerHTML (review MINOR-6). */
const RPG_ICON_SHAPES = parseSvgShapeTable(RPG_ICON_PATHS);

@Component({
  selector: 'rpg-icon',
  standalone: true,
  imports: [SvgShapesComponent],
  template: `<svg viewBox="0 0 24 24" [attr.width]="size()" [attr.height]="size()" aria-hidden="true" focusable="false"><g [lwSvgShapes]="shapes()"></g></svg>`,
  styles: `
    :host {
      display: inline-flex;
      flex: none;
      line-height: 0;
    }
    svg {
      fill: none;
      stroke: currentColor;
      stroke-width: 1.6;
      stroke-linecap: round;
      stroke-linejoin: round;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgIconComponent {
  readonly name = input.required<RpgIconName>();
  readonly size = input<number>(20);

  protected readonly shapes = computed(() => RPG_ICON_SHAPES[this.name()] ?? []);
}
