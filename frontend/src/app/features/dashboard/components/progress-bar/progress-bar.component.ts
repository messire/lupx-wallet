import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/**
 * Dashboard progress bar (04-design-system.md "ProgressBar"): the fill is visually clamped to 0…100 % by the caller
 * (`width`), while `valueText` carries the exact text (e.g. "120% лимита: …") for assistive technologies.
 */
@Component({
  selector: 'app-dashboard-progress',
  standalone: true,
  template: `<div
    class="progress"
    [class.progress--over]="over()"
    role="progressbar"
    aria-valuemin="0"
    aria-valuemax="100"
    [attr.aria-valuenow]="width()"
    [attr.aria-valuetext]="valueText()"
    [attr.aria-label]="label()"
  >
    <span class="progress__fill" [style.width.%]="width()"></span>
  </div>`,
  styles: `
    :host {
      display: block;
    }
    .progress {
      height: 6px;
      overflow: hidden;
      border-radius: 999px;
      background: var(--lw-chart-grid);
    }
    .progress__fill {
      display: block;
      height: 100%;
      border-radius: inherit;
      background: var(--lw-chart);
    }
    .progress--over .progress__fill {
      background: var(--lw-negative);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardProgressComponent {
  /** Visual fill, already clamped to 0…100. */
  readonly width = input.required<number>();
  readonly valueText = input.required<string>();
  readonly label = input.required<string>();
  readonly over = input(false);
}
