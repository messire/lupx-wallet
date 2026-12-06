import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { AmbientViewModel, ThemeAmbient } from '../../../core/theme/theme-definition';

/**
 * Indigo Glass ambient (indigo-glass.md «Motion», motion `full` only — `<lw-ambient>` creates it): three soft light
 * spots drifting slowly (38–54 s) over the indigo workspace; on phones only one drifts. Pure CSS (`transform` and
 * `opacity` only, no timers or listeners), a fixed `pointer-events: none` `aria-hidden` layer; `vm.paused` (hidden
 * tab) pauses every animation.
 */
@Component({
  selector: 'ig-ambient',
  standalone: true,
  template: `
    <div class="ig-ambient" [class.is-paused]="vm().paused" aria-hidden="true">
      <span class="spot spot--a"></span>
      <span class="spot spot--b"></span>
      <span class="spot spot--c"></span>
    </div>
  `,
  styles: `
    .ig-ambient {
      position: fixed;
      inset: 0;
      z-index: 0;
      overflow: hidden;
      pointer-events: none;
      contain: strict;
    }
    .spot {
      position: absolute;
      border-radius: 50%;
      opacity: 0.55;
      will-change: transform, opacity;
      animation-timing-function: ease-in-out;
      animation-iteration-count: infinite;
      animation-direction: alternate;
    }
    .spot--a {
      left: -10%;
      top: -15%;
      width: 640px;
      height: 640px;
      background: radial-gradient(closest-side, rgba(159, 180, 255, 0.18), transparent);
      animation-name: ig-drift-a;
      animation-duration: 46s;
    }
    .spot--b {
      right: -12%;
      top: 20%;
      width: 560px;
      height: 560px;
      background: radial-gradient(closest-side, rgba(211, 198, 255, 0.14), transparent);
      animation-name: ig-drift-b;
      animation-duration: 54s;
    }
    .spot--c {
      left: 25%;
      bottom: -20%;
      width: 520px;
      height: 520px;
      background: radial-gradient(closest-side, rgba(143, 211, 244, 0.12), transparent);
      animation-name: ig-drift-c;
      animation-duration: 38s;
    }
    .is-paused .spot {
      animation-play-state: paused;
    }
    @keyframes ig-drift-a {
      from {
        transform: translate3d(0, 0, 0);
        opacity: 0.45;
      }
      to {
        transform: translate3d(14vw, 10vh, 0);
        opacity: 0.7;
      }
    }
    @keyframes ig-drift-b {
      from {
        transform: translate3d(0, 0, 0);
        opacity: 0.6;
      }
      to {
        transform: translate3d(-12vw, 14vh, 0);
        opacity: 0.4;
      }
    }
    @keyframes ig-drift-c {
      from {
        transform: translate3d(0, 0, 0);
        opacity: 0.4;
      }
      to {
        transform: translate3d(10vw, -12vh, 0);
        opacity: 0.65;
      }
    }
    @media (max-width: 767px) {
      .spot--b,
      .spot--c {
        display: none;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class IndigoAmbientComponent implements ThemeAmbient {
  readonly vm = input.required<AmbientViewModel>();
}
