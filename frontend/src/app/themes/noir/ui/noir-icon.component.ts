import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/** Names of the Noir line icons (own drawings, docs/design/v3/mockups/noir). */
export type NoirIconName =
  | 'home'
  | 'wallet'
  | 'list'
  | 'calendar'
  | 'bank'
  | 'target'
  | 'chart'
  | 'gear'
  | 'more'
  | 'plus'
  | 'transfer'
  | 'edit'
  | 'alert'
  | 'retry'
  | 'logout'
  | 'theme'
  | 'folder';

/** Maps the shell's shared icon names (`IconName` of a NavItem) to Noir drawings. */
export function noirIconFor(name: string): NoirIconName {
  switch (name) {
    case 'dashboard':
      return 'home';
    case 'wallet':
      return 'wallet';
    case 'arrows':
      return 'list';
    case 'calendar':
      return 'calendar';
    case 'card':
      return 'bank';
    case 'fund':
      return 'target';
    case 'chart':
      return 'chart';
    case 'settings':
      return 'gear';
    case 'logout':
      return 'logout';
    case 'up':
    case 'cash':
      return 'edit';
    default:
      return 'folder';
  }
}

/** Decorative Noir line icon (aria-hidden); the accessible name is always the visible text next to it. */
@Component({
  selector: 'nr-icon',
  standalone: true,
  template: `<svg viewBox="0 0 24 24" [attr.width]="size()" [attr.height]="size()" aria-hidden="true" focusable="false">
    @switch (name()) {
      @case ('home') {
        <path d="M4 20h9M8.5 20v-3.2M8.5 16.8 5.6 10.6M5.6 10.6l4.8-4.6" />
        <path d="m10 4.6 6.6 2.1-2.8 5.6z" />
        <path d="m15.8 12.6 1.8 2.6M18.2 10.8l2.6.8M13.5 13.6l.2 2.6" opacity=".7" />
      }
      @case ('wallet') {
        <path d="M3 6.5h6l2 2h10V19H3z" /><path d="M3 9.5h18" /><path d="M7 13h5" opacity=".7" />
      }
      @case ('folder') {
        <path d="M3 6.5h6l2 2h10V19H3z" /><path d="M3 9.5h18" />
      }
      @case ('list') {
        <path d="M6 3h12v18H6z" /><path d="M9 7.5h6M9 11h6M9 14.5h6M9 18h3.5" />
      }
      @case ('calendar') {
        <path d="M4 5.5h16V20H4zM4 9.5h16M8 3v4.5M16 3v4.5" /><path d="M8 13h2M12 13h2M16 13h.5M8 16.5h2M12 16.5h2" />
      }
      @case ('bank') {
        <path d="M3 9.5 12 4l9 5.5zM5 9.5V18M9.7 9.5V18M14.3 9.5V18M19 9.5V18M3 20h18" />
      }
      @case ('target') {
        <path d="M4 4.5h16V19H4z" /><circle cx="12" cy="11.7" r="3.6" />
        <path d="M12 8.1v1.2M12 14.1v1.2M8.4 11.7h1.2M14.4 11.7h1.2M6.5 19v2M17.5 19v2" />
      }
      @case ('chart') {
        <circle cx="10.5" cy="10.5" r="6.5" /><path d="m15.3 15.3 5.2 5.2" /><path d="m7.2 12 2-2.4 2 1.6 2.2-3" />
      }
      @case ('gear') {
        <circle cx="12" cy="12" r="3" />
        <path d="M12 3v3M12 18v3M3 12h3M18 12h3M5.6 5.6l2.1 2.1M16.3 16.3l2.1 2.1M5.6 18.4l2.1-2.1M16.3 7.7l2.1-2.1" />
      }
      @case ('more') {
        <path d="M5 12h.01M12 12h.01M19 12h.01" stroke-width="3" />
      }
      @case ('plus') {
        <path d="M12 5v14M5 12h14" />
      }
      @case ('transfer') {
        <path d="M4 8h14l-3.5-3.5M20 16H6l3.5 3.5" />
      }
      @case ('edit') {
        <path d="M4 20h4L19 9l-4-4L4 16z" /><path d="m13.5 6.5 4 4" />
      }
      @case ('alert') {
        <path d="M12 4 2.8 19.5h18.4z" /><path d="M12 10v4.5M12 17h.01" />
      }
      @case ('retry') {
        <path d="M4.5 12a7.5 7.5 0 1 0 2.2-5.3L4.5 9" /><path d="M4.5 4.5V9H9" />
      }
      @case ('logout') {
        <path d="M10 4H5v16h5M14.5 8l4 4-4 4M18.5 12H9" />
      }
      @case ('theme') {
        <circle cx="12" cy="12" r="7.5" /><path d="M12 4.5v15" /><path d="M12 4.5a7.5 7.5 0 0 1 0 15z" fill="currentColor" />
      }
    }
  </svg>`,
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
export class NoirIconComponent {
  readonly name = input.required<NoirIconName>();
  readonly size = input(18);
}
