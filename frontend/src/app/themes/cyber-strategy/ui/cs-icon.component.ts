import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/** Line icons of the theme (24 px grid, hex and node motif; docs/design/v3/themes/cyber-strategy.md «Иконки»). */
export type CsIconName =
  | 'hq'
  | 'nodes'
  | 'log'
  | 'calendar'
  | 'bank'
  | 'project'
  | 'chart'
  | 'gear'
  | 'plus'
  | 'flow'
  | 'alert'
  | 'check'
  | 'close'
  | 'chevron'
  | 'chevron-left'
  | 'more'
  | 'grid'
  | 'in'
  | 'out'
  | 'adj'
  | 'repeat'
  | 'layers'
  | 'clock'
  | 'link'
  | 'signal'
  | 'logout'
  | 'palette';

/** Decorative icon (aria-hidden): every control that uses one has its own text or accessible name. */
@Component({
  selector: 'cs-icon',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cs-icon', 'aria-hidden': 'true' },
  styles: `:host { display: inline-flex; flex: none; line-height: 0; } svg { display: block; }`,
  template: `<svg
    viewBox="0 0 24 24"
    [attr.width]="size()"
    [attr.height]="size()"
    fill="none"
    stroke="currentColor"
    stroke-width="1.6"
    stroke-linecap="round"
    stroke-linejoin="round"
    focusable="false"
  >
    @switch (name()) {
      @case ('hq') {
        <svg:polygon points="12,2.8 20,7.4 20,16.6 12,21.2 4,16.6 4,7.4" /><svg:circle cx="12" cy="12" r="2.4" /><svg:path d="M12 9.6V6M14.1 13.2l3 1.8M9.9 13.2l-3 1.8" />
      }
      @case ('nodes') {
        <svg:circle cx="6" cy="7" r="2.4" /><svg:circle cx="18" cy="7" r="2.4" /><svg:circle cx="12" cy="17.6" r="2.4" /><svg:path d="M8.4 7h7.2M7.2 9.1l3.6 6.3M16.8 9.1l-3.6 6.3" />
      }
      @case ('log') {
        <svg:path d="M4 6h2M9 6h11M4 12h2M9 12h11M4 18h2M9 18h7" />
      }
      @case ('calendar') {
        <svg:rect x="3.5" y="5" width="17" height="15" rx="1" /><svg:path d="M3.5 10h17M8 3v4M16 3v4M9.5 10v10M14.5 10v10M3.5 15h17" />
      }
      @case ('bank') {
        <svg:path d="M4 9.5L12 4l8 5.5M5.5 10v8M10 10v8M14 10v8M18.5 10v8M3.5 20h17" />
      }
      @case ('project') {
        <svg:polygon points="12,2.8 20,7.4 20,16.6 12,21.2 4,16.6 4,7.4" /><svg:path d="M8 15.2l3-3.2 2 2 3-4.2" />
      }
      @case ('chart') {
        <svg:path d="M3.5 19.5h17M4 16l4.5-5 3.5 3 4-6 4 3" /><svg:path d="M16.5 8H20v3.5" />
      }
      @case ('gear') {
        <svg:circle cx="12" cy="12" r="3" /><svg:path d="M12 3v2.5M12 18.5V21M3 12h2.5M18.5 12H21M5.6 5.6l1.8 1.8M16.6 16.6l1.8 1.8M5.6 18.4l1.8-1.8M16.6 7.4l1.8-1.8" />
      }
      @case ('plus') {
        <svg:path d="M12 5v14M5 12h14" />
      }
      @case ('flow') {
        <svg:path d="M4 8h13l-3.5-3.5M20 16H7l3.5 3.5" />
      }
      @case ('alert') {
        <svg:path d="M12 3.8l8.8 15.7H3.2z" /><svg:path d="M12 10v4.2M12 16.9v.3" />
      }
      @case ('check') {
        <svg:path d="M5 12.5l4.5 4.5L19 7.5" />
      }
      @case ('close') {
        <svg:path d="M6 6l12 12M18 6L6 18" />
      }
      @case ('chevron') {
        <svg:path d="M9.5 6l6 6-6 6" />
      }
      @case ('chevron-left') {
        <svg:path d="M14.5 6l-6 6 6 6" />
      }
      @case ('more') {
        <svg:circle cx="5.5" cy="12" r="1.2" /><svg:circle cx="12" cy="12" r="1.2" /><svg:circle cx="18.5" cy="12" r="1.2" />
      }
      @case ('grid') {
        <svg:rect x="4" y="4" width="6.5" height="6.5" /><svg:rect x="13.5" y="4" width="6.5" height="6.5" /><svg:rect x="4" y="13.5" width="6.5" height="6.5" /><svg:rect x="13.5" y="13.5" width="6.5" height="6.5" />
      }
      @case ('in') {
        <svg:path d="M12 4v12M7 11l5 5 5-5M5 20h14" />
      }
      @case ('out') {
        <svg:path d="M12 20V8M7 13l5-5 5 5M5 4h14" />
      }
      @case ('adj') {
        <svg:path d="M4 8h10M18 8h2M4 16h3M11 16h9" /><svg:circle cx="16" cy="8" r="2" /><svg:circle cx="9" cy="16" r="2" />
      }
      @case ('repeat') {
        <svg:path d="M5 11a7 7 0 0 1 12.2-4.7M19 13a7 7 0 0 1-12.2 4.7" /><svg:path d="M17.5 3v3.6h-3.6M6.5 21v-3.6h3.6" />
      }
      @case ('layers') {
        <svg:path d="M12 4l9 4.5-9 4.5-9-4.5z" /><svg:path d="M3 13l9 4.5 9-4.5" />
      }
      @case ('clock') {
        <svg:circle cx="12" cy="12" r="8" /><svg:path d="M12 7.5V12l3 2" />
      }
      @case ('link') {
        <svg:path d="M10 14l4-4M8.5 11.5L6 14a3 3 0 0 0 4 4l2.5-2.5M15.5 12.5L18 10a3 3 0 0 0-4-4l-2.5 2.5" />
      }
      @case ('signal') {
        <svg:path d="M5 18v-2M10 18v-5M15 18v-8M20 18V6" /><svg:path d="M3 4l18 16" />
      }
      @case ('logout') {
        <svg:path d="M14 4h5v16h-5M10 8l-4 4 4 4M6 12h10" />
      }
      @case ('palette') {
        <svg:path d="M12 4l9 4.5-9 4.5-9-4.5z" /><svg:path d="M3 13l9 4.5 9-4.5M3 17l9 4.5 9-4.5" />
      }
    }
  </svg>`,
})
export class CsIconComponent {
  readonly name = input.required<CsIconName>();
  readonly size = input(18);
}
