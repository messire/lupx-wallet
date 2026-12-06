import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { AmbientViewModel, ThemeAmbient } from '../../../core/theme/theme-definition';
import { seededRandom } from '../ui/ink';

interface Petal {
  readonly left: number;
  readonly dx: number;
  readonly rotate: number;
  readonly duration: number;
  readonly delay: number;
  readonly shu: boolean;
}

/** Same petals on every load (seeded), fewer on phones and weak devices (ronin.md «Mobile / слабые устройства»). */
function petals(): readonly Petal[] {
  const narrow = typeof window !== 'undefined' && window.innerWidth < 768;
  const weak = typeof navigator !== 'undefined' && (navigator.hardwareConcurrency ?? 8) <= 2;
  const count = narrow || weak ? 5 : 11;
  const random = seededRandom(42);
  return Array.from({ length: count }, (_, index) => ({
    left: Math.round(random() * 100),
    dx: Math.round(-60 - random() * 160),
    rotate: Math.round(200 + random() * 260),
    duration: Math.round(16 + random() * 14),
    delay: -Math.round(random() * 30),
    shu: index % 3 === 0,
  }));
}

/**
 * Ronin ambient (motion `full` only, created by `<lw-ambient>`): a few falling petals and two slow ink clouds over
 * the paper. Pure CSS animation in a fixed, `pointer-events: none`, `aria-hidden` layer — no timers or listeners to
 * clean up; `vm.paused` (hidden tab) pauses every animation.
 */
@Component({
  selector: 'rn-ambient',
  standalone: true,
  template: `
    <div class="rn-ambient" [class.is-paused]="vm().paused" aria-hidden="true">
      <div class="inkcloud inkcloud--a"></div>
      <div class="inkcloud inkcloud--b"></div>
      @for (petal of petals; track $index) {
        <span
          class="petal"
          [style.left.%]="petal.left"
          [style.--dx]="petal.dx + 'px'"
          [style.--rot]="petal.rotate + 'deg'"
          [style.animation-duration.s]="petal.duration"
          [style.animation-delay.s]="petal.delay"
        >
          <svg viewBox="0 0 14 10" focusable="false"><path d="M1 6C3 1 9 0 13 3 10 7 6 10 1 6z" [attr.fill]="petal.shu ? 'rgba(168,44,28,.55)' : 'rgba(226,170,160,.7)'" /></svg>
        </span>
      }
    </div>
  `,
  styles: `
    .rn-ambient {
      position: fixed;
      inset: 0;
      z-index: 0;
      overflow: hidden;
      pointer-events: none;
      contain: strict;
    }
    .inkcloud {
      position: absolute;
      border-radius: 50%;
      background: radial-gradient(closest-side, rgba(28, 26, 23, 0.07), transparent);
      animation: rn-drift 38s ease-in-out infinite alternate;
      will-change: transform;
    }
    .inkcloud--a {
      left: -8%;
      top: 30%;
      width: 520px;
      height: 520px;
    }
    .inkcloud--b {
      right: -10%;
      top: -10%;
      width: 640px;
      height: 640px;
      animation-delay: -12s;
    }
    .petal {
      position: absolute;
      top: -20px;
      width: 14px;
      height: 10px;
      animation-name: rn-fall;
      animation-timing-function: linear;
      animation-iteration-count: infinite;
      will-change: transform;
    }
    .petal svg {
      display: block;
      width: 100%;
      height: 100%;
    }
    .is-paused .inkcloud,
    .is-paused .petal {
      animation-play-state: paused;
    }
    @keyframes rn-drift {
      from {
        transform: translate(0, 0) scale(1);
      }
      to {
        transform: translate(80px, 40px) scale(1.25);
      }
    }
    @keyframes rn-fall {
      0% {
        transform: translate(0, -20px) rotate(0);
        opacity: 0;
      }
      10% {
        opacity: 0.8;
      }
      100% {
        transform: translate(var(--dx, -120px), 105vh) rotate(var(--rot, 300deg));
        opacity: 0.5;
      }
    }
    @media (max-width: 767px) {
      .inkcloud {
        display: none;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninAmbientComponent implements ThemeAmbient {
  readonly vm = input.required<AmbientViewModel>();

  protected readonly petals = petals();
}
