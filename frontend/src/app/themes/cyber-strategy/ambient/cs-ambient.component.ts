import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { AmbientViewModel, ThemeAmbient } from '../../../core/theme/theme-definition';

/**
 * Ambient layer of Cyberpunk × Strategy at motion level `full` (themes/cyber-strategy.md «Motion»): dashed links of
 * a background node network run, node halos pulse, the hub ring turns slowly, a faint scan line sweeps the screen.
 * Pure CSS animations of one inline SVG — no timers, listeners or animation frames, so nothing to clean up besides
 * the element; `vm.paused` (hidden tab) pauses every animation. Fixed, `pointer-events: none`, decorative, below the
 * content (z-index -1 in the root stacking context, see the shell layout).
 */
@Component({
  selector: 'cs-ambient',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { 'aria-hidden': 'true', '[class.is-paused]': 'vm().paused' },
  styles: `
    :host {
      position: fixed;
      inset: 0;
      z-index: -1;
      pointer-events: none;
      overflow: hidden;
      contain: strict;
    }
    svg { position: absolute; inset: 0; width: 100%; height: 100%; }
    .link { fill: none; stroke: #2b5561; stroke-width: 1.2; stroke-dasharray: 3 6; animation: cs-amb-dash 2.8s linear infinite; }
    .halo { fill: rgba(53, 224, 200, .04); stroke: rgba(53, 224, 200, .22); animation: cs-amb-pulse 4s ease-in-out infinite; }
    .halo:nth-of-type(2n) { animation-delay: -1.3s; }
    .halo:nth-of-type(3n) { animation-delay: -2.6s; }
    .node { fill: #0b1a1f; stroke: #35e0c8; stroke-width: 1.2; opacity: .55; }
    .ring { fill: none; stroke: rgba(246, 169, 53, .35); stroke-dasharray: 2 5; transform-box: fill-box; transform-origin: center; animation: cs-amb-spin 60s linear infinite; }
    .scan { position: absolute; top: 0; bottom: 0; left: -200px; width: 160px; background: linear-gradient(90deg, transparent, rgba(53, 224, 200, .045), transparent); animation: cs-amb-scan 14s linear infinite; will-change: transform; }
    :host(.is-paused) *, :host(.is-paused) { animation-play-state: paused !important; }
    @keyframes cs-amb-dash { to { stroke-dashoffset: -36; } }
    @keyframes cs-amb-pulse { 0%, 100% { opacity: .35; } 50% { opacity: 1; } }
    @keyframes cs-amb-spin { to { transform: rotate(360deg); } }
    @keyframes cs-amb-scan { from { transform: translateX(0); } to { transform: translateX(calc(100vw + 400px)); } }
    @media (max-width: 767px) { .net { display: none; } }
  `,
  template: `
    <svg class="net" viewBox="0 0 1440 900" preserveAspectRatio="xMidYMid slice" focusable="false">
      <path class="link" d="M90 780 L250 690 L400 760 M250 690 L230 560" />
      <path class="link" d="M1180 140 L1320 220 L1390 120 M1320 220 L1300 360" />
      <path class="link" d="M1240 820 L1360 740" />
      <circle class="halo" cx="250" cy="690" r="26" />
      <circle class="halo" cx="1320" cy="220" r="26" />
      <circle class="halo" cx="230" cy="560" r="18" />
      <circle class="halo" cx="1300" cy="360" r="18" />
      <circle class="halo" cx="1360" cy="740" r="20" />
      <polygon class="node" points="250,678 260.4,684 260.4,696 250,702 239.6,696 239.6,684" />
      <polygon class="node" points="1320,208 1330.4,214 1330.4,226 1320,232 1309.6,226 1309.6,214" />
      <polygon class="node" points="230,551 237.8,555.5 237.8,564.5 230,569 222.2,564.5 222.2,555.5" />
      <polygon class="node" points="1300,351 1307.8,355.5 1307.8,364.5 1300,369 1292.2,364.5 1292.2,355.5" />
      <circle class="ring" cx="1320" cy="220" r="48" />
    </svg>
    <div class="scan"></div>
  `,
})
export class CsAmbientComponent implements ThemeAmbient {
  readonly vm = input.required<AmbientViewModel>();
}
