import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { InkSegment, ensoArcs, ensoTrack } from './ink';

let nextFilterId = 0;

/**
 * Ensō — an ink-brush ring (Ronin progress / share). Decorative (`aria-hidden`): the caller always prints the value
 * as text next to it or in the centre (projected content). Segments are plot widths from the view model.
 */
@Component({
  selector: 'rn-enso',
  standalone: true,
  template: `
    <svg [attr.viewBox]="'0 0 ' + size() + ' ' + size()" aria-hidden="true" focusable="false">
      <defs>
        <filter [attr.id]="filterId" x="-5%" y="-5%" width="110%" height="110%">
          <feTurbulence type="fractalNoise" baseFrequency=".9" numOctaves="2" seed="3" />
          <feDisplacementMap in="SourceGraphic" scale="1.8" />
        </filter>
      </defs>
      <path class="enso__track" [attr.d]="track()" />
      <g [attr.filter]="'url(#' + filterId + ')'">
        @for (arc of arcs(); track $index) {
          <path [attr.class]="'enso__arc enso__arc--' + arc.tone" [attr.d]="arc.d" />
        }
      </g>
    </svg>
    <div class="enso__centre"><ng-content /></div>
  `,
  styles: `
    :host {
      position: relative;
      display: block;
      width: var(--rn-enso-size, 128px);
      height: var(--rn-enso-size, 128px);
      flex: none;
    }
    svg {
      display: block;
      width: 100%;
      height: 100%;
    }
    .enso__track {
      fill: rgba(28, 26, 23, 0.08);
    }
    .enso__arc--ink {
      fill: var(--rn-ink, #1c1a17);
    }
    .enso__arc--usu {
      fill: var(--rn-usu, #8f8676);
    }
    .enso__arc--shu {
      fill: var(--rn-shu, #a82c1c);
    }
    .enso__arc--pine {
      fill: var(--rn-pine, #2b5a3a);
    }
    .enso__centre {
      position: absolute;
      inset: 0;
      display: flex;
      flex-direction: column;
      align-items: center;
      justify-content: center;
      text-align: center;
    }
    .enso__centre:empty {
      display: none;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninEnsoComponent {
  readonly segments = input.required<readonly InkSegment[]>();
  readonly seed = input(3);
  /** viewBox size; the rendered size is `--rn-enso-size`. */
  readonly size = input(120);

  protected readonly filterId = `rn-rough-${++nextFilterId}`;
  protected readonly arcs = computed(() => ensoArcs(this.segments(), this.size(), this.seed()));
  protected readonly track = computed(() => ensoTrack(this.size(), this.seed()));
}
