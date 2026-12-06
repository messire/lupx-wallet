import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { hexPoints } from './cs-hex';

/**
 * Project emblem of a fund (mockup .pemb): a hex whose perimeter fills with the server progress (0–100 — plot only),
 * the percent text inside; gold with a check when the goal is reached by expenses (`reached`), slate when closed.
 * Decorative (aria-hidden): the percent and status are always written next to it.
 */
@Component({
  selector: 'cs-emblem',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { 'aria-hidden': 'true', class: 'cs-emblem' },
  styles: `
    :host { position: relative; display: inline-grid; place-items: center; flex: none; line-height: 0; }
    .bg { fill: #0b1a1f; stroke: rgba(43, 85, 97, .9); stroke-width: 4; }
    .fg { fill: none; stroke: var(--cs-violet); stroke-width: 4; stroke-linecap: butt; }
    .is-reached .fg { stroke: var(--cs-gold); }
    .is-closed .fg { stroke: var(--cs-slate); }
    text { font: 700 12px var(--cs-disp); fill: var(--lw-text); }
    .ck { fill: none; stroke: var(--cs-gold); stroke-width: 3; stroke-linecap: round; stroke-linejoin: round; }
  `,
  template: `<svg [attr.width]="size()" [attr.height]="size()" viewBox="0 0 56 56" focusable="false" [class.is-reached]="reached()" [class.is-closed]="closed()">
    <svg:polygon class="bg" [attr.points]="hex" />
    <svg:polygon class="fg" [attr.points]="hex" pathLength="100" [attr.stroke-dasharray]="dash()" />
    @if (reached()) {
      <svg:path class="ck" d="M19 28.5l6 6 12-13" />
    } @else {
      <svg:text x="28" y="32" text-anchor="middle">{{ label() }}</svg:text>
    }
  </svg>`,
})
export class CsEmblemComponent {
  /** 0–100 (plot only). */
  readonly progress = input(0);
  readonly label = input('');
  readonly reached = input(false);
  readonly closed = input(false);
  readonly size = input(52);

  protected readonly hex = hexPoints(28, 28, 24);
  protected readonly dash = computed(() => {
    const value = Math.max(0, Math.min(100, this.progress()));
    return `${value} ${100 - value + 0.01}`;
  });
}
