import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { parseSvgShapeTable } from '@shared/ui/svg-shapes/svg-shapes';
import { SvgShapesComponent } from '@shared/ui/svg-shapes/svg-shapes.component';

/** Original 24px line icons of the Solarpunk theme (docs/design/v3/themes/solarpunk.md «Материалы и иконография»). */
const PATHS = {
  home: '<path d="M4 11.2 12 5l8 6.2V19a1.2 1.2 0 0 1-1.2 1.2H15v-5.5H9v5.5H5.2A1.2 1.2 0 0 1 4 19z"/><path d="M12 5c.3-1.6 1.6-2.6 3.3-2.6-.2 1.6-1.4 2.6-3.3 2.6"/>',
  wallet: '<path d="M4 10h16l-1.7 9a1.6 1.6 0 0 1-1.6 1.3H7.3A1.6 1.6 0 0 1 5.7 19z"/><path d="M12 10V6.5"/><path d="M12 7.2c0-2.3 1.8-3.6 4.3-3.6 0 2.2-1.7 3.6-4.3 3.6zM12 8.2C12 6.3 10.4 5 8.2 5c0 1.9 1.5 3.2 3.8 3.2"/>',
  list: '<path d="M6.5 3.5h11a1 1 0 0 1 1 1v15a1 1 0 0 1-1 1h-11z"/><path d="M6.5 3.5v17M4.5 7h2M4.5 12h2M4.5 17h2M10 8h5.5M10 12h5.5M10 16h3.5"/>',
  calendar: '<rect x="3.5" y="5" width="17" height="15.5" rx="3"/><path d="M3.5 10h17M8 3v4M16 3v4"/><circle cx="12" cy="15.2" r="2.1"/>',
  bank: '<path d="M3.5 10 12 5l8.5 5M5.5 10.5v7M10 10.5v7M14 10.5v7M18.5 10.5v7M3.5 20h17"/>',
  sprout: '<path d="M12 21v-8.5"/><path d="M12 12.5c0-4.3 2.9-6.8 7.3-6.8 0 4.3-3 6.8-7.3 6.8zM12 15.5c0-3.4-2.4-5.6-6.2-5.6 0 3.3 2.5 5.6 6.2 5.6z"/><path d="M7.5 21h9"/>',
  chart: '<path d="M3 17.5 8 12l3.5 3 4.5-6.5 5 6"/><path d="M3 20.5h18"/><circle cx="17.8" cy="5" r="1.6"/>',
  gear: '<circle cx="12" cy="12" r="3.4"/><path d="M12 2.8v2.6M12 18.6v2.6M2.8 12h2.6M18.6 12h2.6M5.5 5.5l1.8 1.8M16.7 16.7l1.8 1.8M5.5 18.5l1.8-1.8M16.7 7.3l1.8-1.8"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  transfer: '<path d="M4 8h13l-3.5-3.5M20 16H7l3.5 3.5"/>',
  more: '<circle cx="5.5" cy="12" r="1.3"/><circle cx="12" cy="12" r="1.3"/><circle cx="18.5" cy="12" r="1.3"/>',
  chev: '<path d="m7 10 5 5 5-5"/>',
  chevR: '<path d="m10 7 5 5-5 5"/>',
  chevL: '<path d="m14 7-5 5 5 5"/>',
  close: '<path d="M6 6l12 12M18 6 6 18"/>',
  check: '<path d="m5 12.5 4.2 4.2L19 7"/>',
  alert: '<path d="M12 4 2.8 19.5h18.4z"/><path d="M12 10v4.2M12 17v.1"/>',
  info: '<circle cx="12" cy="12" r="8.5"/><path d="M12 11v5.2M12 7.8v.1"/>',
  refresh: '<path d="M19.5 12a7.5 7.5 0 1 1-2.2-5.3M19.5 4.5v3.8h-3.8"/>',
  up: '<path d="M12 19V6M6.5 11.5 12 6l5.5 5.5"/>',
  down: '<path d="M12 5v13M6.5 12.5 12 18l5.5-5.5"/>',
  adjust: '<circle cx="12" cy="12" r="8"/><path d="M12 12l4-3M12 4.5v1.8"/>',
  drop: '<path d="M12 3.5s6 6.4 6 10.6a6 6 0 0 1-12 0C6 9.9 12 3.5 12 3.5z"/>',
  flower: '<circle cx="12" cy="9" r="2"/><path d="M12 7c0-2.6 2.6-3.6 2.6-1.2 2.4-.6 2.8 2.4.6 3.2 2 1.4.2 3.8-1.6 2.6-.6 2.2-3.4 2.2-3.2 0-2 1.1-3.6-1.4-1.6-2.6-2.2-.9-1.6-3.8.8-3.2C9.6 3.4 12 4.4 12 7zM12 11v10M12 17c2.5 0 4-1.3 4.5-3.4"/>',
  sun: '<circle cx="12" cy="12" r="4"/><path d="M12 2.5v2.2M12 19.3v2.2M2.5 12h2.2M19.3 12h2.2M5.3 5.3l1.6 1.6M17.1 17.1l1.6 1.6M5.3 18.7l1.6-1.6M17.1 6.9l1.6-1.6"/>',
  leaf: '<path d="M5 19c0-8.5 5.3-14 15-14 0 9.6-5.6 15-15 14z"/><path d="M5 19 14 10"/>',
  palette: '<path d="M12 3.5a8.5 8.5 0 1 0 0 17c1.2 0 1.6-.9 1.2-1.8-.5-1.1.2-2.2 1.4-2.2h2.3a3.6 3.6 0 0 0 3.6-3.6C20.5 7.3 16.7 3.5 12 3.5z"/><circle cx="8" cy="11" r="1"/><circle cx="11" cy="7.6" r="1"/><circle cx="15.3" cy="8.4" r="1"/>',
  logout: '<path d="M14 4.5h3.5a1.5 1.5 0 0 1 1.5 1.5v12a1.5 1.5 0 0 1-1.5 1.5H14"/><path d="M10 8l-4 4 4 4M6 12h9.5"/>',
  collapse: '<path d="M4 5v14"/><path d="m14 7-5 5 5 5M9 12h11"/>',
  expand: '<path d="M4 5v14"/><path d="m14 7 5 5-5 5M19 12H8"/>',
  history: '<path d="M4.5 12a7.5 7.5 0 1 0 2.2-5.3M4.5 4.5v3.8h3.8"/><path d="M12 8v4.5l3 2"/>',
  link: '<path d="M10 14a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1 1M14 10a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1-1"/>',
} as const;

export type SpIconName = keyof typeof PATHS;

/** Parsed once; rendered by templates, not innerHTML (review MINOR-6). */
const SHAPES = parseSvgShapeTable(PATHS);

/** Decorative line icon (always `aria-hidden`); the accessible name lives on the control around it. */
@Component({
  selector: 'sp-icon',
  standalone: true,
  imports: [SvgShapesComponent],
  template: `<svg
    class="sp-ic"
    [attr.width]="size()"
    [attr.height]="size()"
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    stroke-width="1.8"
    stroke-linecap="round"
    stroke-linejoin="round"
    aria-hidden="true"
    focusable="false"
  ><g [lwSvgShapes]="shapes()"></g></svg>`,
  styles: [':host { display: inline-flex; flex: none; line-height: 0; } svg { display: block; }'],
  host: { 'aria-hidden': 'true' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SpIconComponent {
  readonly name = input.required<SpIconName>();
  readonly size = input(20);

  /** Unknown name → an empty icon (not `bypassSecurityTrustHtml(undefined)`). */
  protected readonly shapes = computed(() => SHAPES[this.name()] ?? []);
}
