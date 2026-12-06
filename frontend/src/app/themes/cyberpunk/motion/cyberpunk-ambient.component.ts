import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { AmbientViewModel, ThemeAmbient } from '../../../core/theme/theme-definition';

/** Packets on the 48 px grid: line index, duration and delay (s); deterministic, no timers. */
const PACKETS: readonly { readonly axis: 'x' | 'y'; readonly line: number; readonly duration: number; readonly delay: number; readonly mobile: boolean }[] = [
  { axis: 'x', line: 3, duration: 9, delay: 0, mobile: true },
  { axis: 'x', line: 8, duration: 11, delay: 3.5, mobile: true },
  { axis: 'x', line: 14, duration: 8, delay: 6, mobile: false },
  { axis: 'x', line: 19, duration: 10, delay: 1.8, mobile: true },
  { axis: 'y', line: 7, duration: 7, delay: 2.4, mobile: true },
  { axis: 'y', line: 16, duration: 9, delay: 5.2, mobile: false },
  { axis: 'y', line: 24, duration: 8, delay: 0.8, mobile: true },
  { axis: 'y', line: 29, duration: 10, delay: 4.1, mobile: false },
];

/**
 * Cyberpunk ambient layer (motion level `full` only, ADR-0015 §5): data packets running along the lines of the
 * background grid — 8 CSS-animated 1 px strokes on desktop, 5 on phones, transform-only (compositor), no timers or
 * listeners. Fixed, behind the content, `pointer-events: none`, decorative; `vm.paused` (hidden tab) pauses it.
 */
@Component({
  selector: 'lw-cp-ambient',
  standalone: true,
  template: `@for (packet of packets; track $index) {
    <span
      class="pk"
      [class.pk--v]="packet.axis === 'y'"
      [class.pk--desktop]="!packet.mobile"
      [style.--line]="packet.line"
      [style.--d]="packet.duration + 's'"
      [style.--delay]="packet.delay + 's'"
    ></span>
  }`,
  styles: `
    :host {
      position: fixed;
      inset: 0;
      z-index: -1;
      overflow: hidden;
      pointer-events: none;
      contain: strict;
    }
    .pk {
      position: absolute;
      top: calc(var(--line) * 48px);
      left: 0;
      width: 140px;
      height: 1px;
      background: linear-gradient(90deg, transparent, rgba(45, 226, 240, .85));
      opacity: .55;
      animation: cp-pk-x var(--d) linear var(--delay) infinite;
      will-change: transform;
    }
    .pk--v {
      top: 0;
      left: calc(var(--line) * 48px);
      width: 1px;
      height: 140px;
      background: linear-gradient(transparent, rgba(243, 230, 0, .7));
      animation-name: cp-pk-y;
    }
    :host(.is-paused) .pk {
      animation-play-state: paused;
    }
    @media (max-width: 767px) {
      .pk--desktop {
        display: none;
      }
    }
    @keyframes cp-pk-x {
      from { transform: translateX(-160px); }
      to { transform: translateX(calc(100vw + 20px)); }
    }
    @keyframes cp-pk-y {
      from { transform: translateY(-160px); }
      to { transform: translateY(calc(100vh + 20px)); }
    }
  `,
  host: { 'aria-hidden': 'true', '[class.is-paused]': 'vm().paused' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CyberpunkAmbientComponent implements ThemeAmbient {
  readonly vm = input.required<AmbientViewModel>();
  readonly packets = PACKETS;
}
