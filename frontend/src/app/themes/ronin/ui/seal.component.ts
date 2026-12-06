import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/**
 * Original hanko-like seals of Ronin (own SVG): `brand` — the LW mark of the band; `goal` — «Цель достигнута»
 * (shown only for a fund whose goal is reached by expenses, `isReached`). The goal seal carries the plain text as its
 * accessible name; `stamping` (set only on a confirmed `fund-goal-reached` milestone) lowers it at motion `full`.
 */
@Component({
  selector: 'rn-seal',
  standalone: true,
  template: `
    @if (kind() === 'brand') {
      <svg viewBox="0 0 40 40" aria-hidden="true" focusable="false">
        <rect x="2" y="2" width="36" height="36" rx="5" fill="#a82c1c" />
        <rect x="5.5" y="5.5" width="29" height="29" rx="3" fill="none" stroke="#f3eee3" stroke-width="1.4" />
        <path d="M11 11v16h7" fill="none" stroke="#f3eee3" stroke-width="3" stroke-linecap="square" />
        <path d="M19 12l2.6 15 3.4-10 3.4 10L31 12" fill="none" stroke="#f3eee3" stroke-width="2.4" />
      </svg>
    } @else {
      <svg viewBox="0 0 100 100" role="img" aria-label="Печать: цель достигнута" focusable="false" [class.is-stamping]="stamping()">
        <rect x="4" y="4" width="92" height="92" rx="9" fill="#a82c1c" />
        <rect x="10" y="10" width="80" height="80" rx="5" fill="none" stroke="#faf7f0" stroke-width="2.4" />
        <text x="50" y="50" text-anchor="middle" fill="#faf7f0" class="seal__big">ЦЕЛЬ</text>
        <path d="M20 59h60" stroke="#faf7f0" stroke-width="1.6" />
        <text x="50" y="76" text-anchor="middle" fill="#faf7f0" class="seal__small">ДОСТИГНУТА</text>
      </svg>
    }
  `,
  styles: `
    :host {
      display: block;
    }
    svg {
      display: block;
      width: 100%;
      height: 100%;
    }
    .seal__big {
      font: 600 25px var(--rn-font-display, serif);
    }
    .seal__small {
      font: 600 10.5px var(--lw-font, sans-serif);
      letter-spacing: 0.2px;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninSealComponent {
  readonly kind = input<'brand' | 'goal'>('goal');
  readonly stamping = input(false);
}
