import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/** The course of a treasure map: port at the start, the X at the end (`viewBox` 320×64). */
const ROUTE = 'M18 40 C80 12 140 52 200 30 S270 18 296 30';

/** Point on {@link ROUTE} at a share of its length — sampled cubic segments (geometry only). */
function pointAt(share: number): { x: number; y: number } {
  const segments: [number, number][][] = [
    [[18, 40], [80, 12], [140, 52], [200, 30]],
    [[200, 30], [260, 8], [270, 18], [296, 30]],
  ];
  const samples: { x: number; y: number }[] = [];
  for (const [p0, p1, p2, p3] of segments) {
    for (let i = 0; i <= 40; i++) {
      const t = i / 40;
      const u = 1 - t;
      samples.push({
        x: u * u * u * p0[0] + 3 * u * u * t * p1[0] + 3 * u * t * t * p2[0] + t * t * t * p3[0],
        y: u * u * u * p0[1] + 3 * u * u * t * p1[1] + 3 * u * t * t * p2[1] + t * t * t * p3[1],
      });
    }
  }
  const lengths = [0];
  for (let i = 1; i < samples.length; i++) {
    lengths.push(lengths[i - 1] + Math.hypot(samples[i].x - samples[i - 1].x, samples[i].y - samples[i - 1].y));
  }
  const target = lengths[lengths.length - 1] * Math.min(1, Math.max(0, share));
  const index = Math.max(0, lengths.findIndex((length) => length >= target));
  return samples[index];
}

/**
 * Fund progress of Corsair: a treasure map «порт → курс → X» (docs/design/v3/themes/corsair.md). `progress` is the
 * server coverage of the goal (spent + reserved, 0–100) drawn as the gold course; a goal reached by expenses
 * (`reached`, server `isReached`) is the whole course in ink with the X circled and the «Достигнуто» stamp. `milestone`
 * replays the ring and the stamp once (only after a confirmed `fund-goal-reached` event, motion level full).
 * Decorative (`aria-hidden`): the percent and the status are written next to it.
 */
@Component({
  selector: 'crs-voyage',
  standalone: true,
  template: `<div class="voyage" [class.is-closed]="closed()" [class.has-milestone]="milestone()" aria-hidden="true">
    <svg viewBox="0 0 320 64" preserveAspectRatio="none" focusable="false">
      <path class="v-sea" d="M0 52 q10 -5 20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0 t20 0" />
      <path class="v-route" [attr.d]="route" />
      @if (reached()) {
        <path class="v-done" [attr.d]="route" />
      } @else if (share() > 0) {
        <path class="v-res" pathLength="100" [attr.stroke-dasharray]="share() + ' 100'" [attr.d]="route" />
      }
      <g class="port" transform="translate(18 40)"><circle r="4.5" /></g>
      <g class="xmark" transform="translate(296 30)">
        <path d="M-6 -6 L6 6 M6 -6 L-6 6" />
        @if (reached()) {
          <circle r="12" class="ring" pathLength="100" />
        }
      </g>
      @if (!reached()) {
        <g class="vship" [attr.transform]="'translate(' + ship().x + ' ' + (ship().y - 3) + ')'">
          <g class="bob"><path d="M-7 1 h14 l-3 4 h-8z" /><path d="M0 1 V-11 M0 -10 l6 7 h-6" /></g>
        </g>
      }
    </svg>
    @if (reached()) {
      <span class="stamp">Достигнуто</span>
    }
  </div>`,
  styleUrl: './voyage.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CsVoyageComponent {
  readonly progress = input(0);
  readonly reached = input(false);
  readonly closed = input(false);
  readonly milestone = input(false);

  readonly route = ROUTE;
  readonly share = computed(() => Math.min(100, Math.max(0, Math.round(this.progress()))));
  readonly ship = computed(() => {
    const point = pointAt(Math.min(this.share(), 96) / 100);
    return { x: Math.round(point.x * 10) / 10, y: Math.round(point.y * 10) / 10 };
  });
}
