import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { AmbientViewModel, ThemeAmbient } from '../../../core/theme/theme-definition';

/**
 * Ambient layer of Solarpunk (ADR-0015 §5, motion level `full` only): a warm sun glow in the corner and a few leaves
 * drifting across the screen. Pure CSS animations — no timers, no listeners, nothing to clean up; `vm.paused` (hidden
 * tab) pauses them. Decorative: `position: fixed`, `pointer-events: none`, `aria-hidden`. Weak devices: seven small
 * SVGs on transform/opacity only, no blur or backdrop filters.
 */
@Component({
  selector: 'sp-ambient',
  standalone: true,
  template: `
    <div class="amb" [class.is-paused]="vm().paused" aria-hidden="true">
      <span class="glow"></span>
      @for (leaf of leaves; track leaf.cls) {
        <svg [class]="'fly ' + leaf.cls" viewBox="0 0 24 24" focusable="false">
          <path d="M4 20C4 10 10 4 21 4c0 11-6 16-17 16z" [attr.fill]="leaf.fill" />
          <path d="M4 20 14 10" stroke="#2e7a4b" stroke-opacity=".35" stroke-width="1" fill="none" />
        </svg>
      }
    </div>
  `,
  styles: [
    `
      :host { display: contents; }
      .amb { position: fixed; inset: 0; z-index: 0; overflow: hidden; pointer-events: none; }
      .glow { position: absolute; right: -140px; top: -160px; width: 520px; height: 520px; border-radius: 50%;
        background: radial-gradient(circle, rgba(255, 226, 140, .4), rgba(255, 226, 140, 0) 65%);
        animation: sp-amb-breathe 12s ease-in-out infinite; }
      .fly { position: absolute; width: 18px; height: 18px; opacity: 0; will-change: transform, opacity;
        animation: sp-amb-drift linear infinite; }
      .f0 { left: 78%; top: -4%; animation-duration: 26s; }
      .f1 { left: 92%; top: 20%; animation-duration: 31s; animation-delay: -8s; width: 14px; }
      .f2 { left: 60%; top: -6%; animation-duration: 36s; animation-delay: -15s; width: 12px; }
      .f3 { left: 100%; top: 45%; animation-duration: 29s; animation-delay: -4s; }
      .f4 { left: 40%; top: -5%; animation-duration: 40s; animation-delay: -22s; width: 10px; }
      .f5 { left: 85%; top: 60%; animation-duration: 34s; animation-delay: -12s; width: 13px; }
      .f6 { left: 70%; top: 10%; animation-duration: 44s; animation-delay: -30s; width: 9px; }
      .is-paused .glow, .is-paused .fly { animation-play-state: paused; }
      @keyframes sp-amb-drift {
        0% { opacity: 0; transform: translate(0, 0) rotate(0); }
        10% { opacity: .7; }
        90% { opacity: .6; }
        100% { opacity: 0; transform: translate(-60vw, 40vh) rotate(320deg); }
      }
      @keyframes sp-amb-breathe { 0%, 100% { opacity: .85; } 50% { opacity: 1; } }
      @media (prefers-reduced-motion: reduce) { .amb { display: none; } }
    `,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SolarpunkAmbientComponent implements ThemeAmbient {
  readonly vm = input.required<AmbientViewModel>();

  protected readonly leaves = Array.from({ length: 7 }, (_, i) => ({ cls: `f${i}`, fill: i % 3 ? '#8cc785' : '#f2c75c' }));
}
