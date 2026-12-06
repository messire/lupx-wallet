import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { AmbientViewModel } from '../../../core/theme/theme-definition';

/**
 * Corsair ambient layer (rendered by `<lw-ambient>` only at motion level `full`): two slow swells of the wave texture
 * drifting over the sea, and a faint passing cloud shadow. Pure CSS animation, so nothing to tear down on destroy;
 * it stops (`animation-play-state: paused`) while `vm.paused` (the tab is hidden). Decorative: fixed,
 * `pointer-events: none`, `aria-hidden`, behind the page.
 */
@Component({
  selector: 'crs-ambient',
  standalone: true,
  template: `
    <div class="sea" aria-hidden="true" [class.is-paused]="vm().paused">
      <span class="swell swell--a"></span>
      <span class="swell swell--b"></span>
      <span class="cloud"></span>
    </div>
  `,
  styles: `
    :host {
      position: fixed;
      inset: 0;
      z-index: -1;
      contain: strict;
      pointer-events: none;
    }

    .sea {
      position: absolute;
      inset: 0;
      overflow: hidden;
    }

    .swell {
      position: absolute;
      inset: -60px -200px;
      background: url('/themes/corsair/waves.svg') 0 0 / 160px 56px;
      will-change: transform;
    }

    .swell--a {
      opacity: 0.35;
      animation: crs-drift-a 38s linear infinite;
    }

    .swell--b {
      opacity: 0.22;
      background-size: 240px 84px;
      animation: crs-drift-b 56s linear infinite;
    }

    .cloud {
      position: absolute;
      top: 10%;
      left: -40%;
      width: 40%;
      height: 45%;
      border-radius: 50%;
      background: radial-gradient(closest-side, rgba(5, 16, 18, 0.35), transparent);
      animation: crs-cloud 90s linear infinite;
    }

    .is-paused * {
      animation-play-state: paused;
    }

    @keyframes crs-drift-a {
      to {
        transform: translate3d(160px, 0, 0);
      }
    }

    @keyframes crs-drift-b {
      to {
        transform: translate3d(-240px, 28px, 0);
      }
    }

    @keyframes crs-cloud {
      to {
        transform: translate3d(350%, 40%, 0);
      }
    }

    @media (prefers-reduced-motion: reduce) {
      .sea * {
        animation: none;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CorsairAmbientComponent {
  readonly vm = input.required<AmbientViewModel>();
}
