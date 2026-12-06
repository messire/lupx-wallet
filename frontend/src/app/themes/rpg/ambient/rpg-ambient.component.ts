import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { AmbientViewModel, ThemeAmbient } from '../../../core/theme/theme-definition';

/** 14 motes of «magic dust»: horizontal position, size, duration and delay (fixed, no randomness per render). */
const MOTES = Array.from({ length: 14 }, (_, index) => ({
  x: `${(index * 53 + 7) % 100}%`,
  size: `${3 + (index % 3)}px`,
  duration: `${14 + ((index * 7) % 9)}s`,
  delay: `${-((index * 3.3) % 16).toFixed(1)}s`,
  drift: `${((index % 5) - 2) * 14}px`,
}));

/**
 * Ambient layer of the RPG theme (rpg.md «Motion-профиль»: мягкое мерцание свечей + 14 частиц магии). Created by
 * `<lw-ambient>` only at motion level `full`; pure CSS animations (no timers, no listeners) on a fixed, decorative,
 * `pointer-events: none` layer behind the content; `vm.paused` (hidden tab) pauses them.
 */
@Component({
  selector: 'rpg-ambient',
  standalone: true,
  template: `
    <div class="amb" [class.is-paused]="vm().paused" aria-hidden="true">
      <span class="candle candle--l"></span>
      <span class="candle candle--r"></span>
      @for (mote of motes; track $index) {
        <i class="mote" [style.--x]="mote.x" [style.--s]="mote.size" [style.--t]="mote.duration" [style.--d]="mote.delay" [style.--dx]="mote.drift"></i>
      }
    </div>
  `,
  styles: `
    :host {
      display: contents;
    }
    .amb {
      position: fixed;
      inset: 0;
      z-index: 0;
      overflow: hidden;
      pointer-events: none;
      contain: strict;
    }
    .candle {
      position: absolute;
      width: 520px;
      height: 520px;
      border-radius: 50%;
      background: radial-gradient(circle, rgba(255, 190, 100, 0.12), rgba(255, 170, 80, 0.035) 45%, transparent 70%);
      animation: flicker 3.6s ease-in-out infinite alternate;
      will-change: opacity;
    }
    .candle--l {
      left: -200px;
      bottom: -240px;
    }
    .candle--r {
      right: -220px;
      top: -220px;
      background: radial-gradient(circle, rgba(170, 140, 255, 0.09), transparent 65%);
      animation-duration: 5.2s;
      animation-delay: -1.7s;
    }
    .mote {
      position: absolute;
      bottom: -12px;
      left: var(--x);
      width: var(--s);
      height: var(--s);
      border-radius: 50%;
      background: radial-gradient(circle, #ffe6a8, rgba(255, 200, 110, 0) 70%);
      box-shadow: 0 0 6px rgba(255, 210, 130, 0.6);
      opacity: 0;
      animation: rise var(--t) linear var(--d) infinite;
      will-change: transform, opacity;
    }
    .is-paused .candle,
    .is-paused .mote {
      animation-play-state: paused;
    }
    @keyframes flicker {
      0% {
        opacity: 0.75;
      }
      35% {
        opacity: 1;
      }
      60% {
        opacity: 0.82;
      }
      100% {
        opacity: 0.95;
      }
    }
    @keyframes rise {
      0% {
        opacity: 0;
        transform: translate3d(0, 0, 0);
      }
      12% {
        opacity: 0.7;
      }
      85% {
        opacity: 0.5;
      }
      100% {
        opacity: 0;
        transform: translate3d(var(--dx), -105vh, 0);
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RpgAmbientComponent implements ThemeAmbient {
  readonly vm = input.required<AmbientViewModel>();

  protected readonly motes = MOTES;
}
