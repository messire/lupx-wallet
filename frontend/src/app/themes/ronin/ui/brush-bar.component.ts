import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { InkSegment, brushStrokes } from './ink';

/**
 * A progress bar drawn as an ink brush stroke (Ronin). Segments are plot widths given by the view model. With
 * `label` it is a `progressbar` whose `valueText` carries the exact text; without it the bar is decorative and the
 * caller prints the value next to it. `inking` (set by the renderer only after a confirmed data change) re-draws the
 * stroke: a scaleX brush at motion `full`, a short density flash at `min`, nothing at `off` (theme.scss).
 */
@Component({
  selector: 'rn-brush-bar',
  standalone: true,
  template: `
    <svg
      viewBox="0 0 200 12"
      preserveAspectRatio="none"
      [class.is-inking]="inking()"
      [attr.role]="label() ? 'progressbar' : null"
      [attr.aria-hidden]="label() ? null : 'true'"
      [attr.aria-label]="label()"
      [attr.aria-valuetext]="label() ? valueText() : null"
      [attr.aria-valuemin]="label() ? 0 : null"
      [attr.aria-valuemax]="label() ? 100 : null"
      [attr.aria-valuenow]="label() ? now() : null"
      focusable="false"
    >
      <path class="bar__track" d="M1 4.2Q100 3.4 199 4.4L199 8.2Q100 9 1 8Z" />
      @for (stroke of strokes(); track $index) {
        <path [attr.class]="'bar__fill bar__fill--' + stroke.tone" [attr.d]="stroke.d" />
      }
    </svg>
  `,
  styles: `
    :host {
      display: block;
      width: 100%;
      min-width: 48px;
    }
    svg {
      display: block;
      width: 100%;
      height: var(--rn-bar-height, 12px);
      overflow: visible;
    }
    .bar__track {
      fill: rgba(28, 26, 23, 0.1);
    }
    .bar__fill--ink {
      fill: var(--rn-ink, #1c1a17);
    }
    .bar__fill--usu {
      fill: var(--rn-usu, #8f8676);
    }
    .bar__fill--shu {
      fill: var(--rn-shu, #a82c1c);
    }
    .bar__fill--pine {
      fill: var(--rn-pine, #2b5a3a);
    }
    .bar__fill {
      transform-box: fill-box;
      transform-origin: left center;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoninBrushBarComponent {
  readonly segments = input.required<readonly InkSegment[]>();
  readonly seed = input(7);
  readonly label = input<string | null>(null);
  readonly valueText = input<string | null>(null);
  readonly inking = input(false);

  protected readonly strokes = computed(() => brushStrokes(this.segments(), this.seed()));
  protected readonly now = computed(() => Math.round(this.segments().reduce((sum, segment) => sum + segment.percent, 0)));
}
