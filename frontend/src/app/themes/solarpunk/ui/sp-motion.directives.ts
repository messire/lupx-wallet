import { Directive, ElementRef, computed, inject, input } from '@angular/core';
import { DataChange, DataChangeKind } from '../../../core/motion/motion-events.service';
import { motionMarkMap, onGoalReached } from '../../../core/motion/motion-marks';
import { replayMarkClasses } from '../../../core/motion/motion-mark.directive';

/**
 * What a data animation of the Solarpunk theme listens to: an entity id (fund/operation/transfer), wallet ids whose
 * balance changed, or any change of the given kinds (e.g. the dashboard totals react to every confirmed write).
 */
export interface SpPulseMatch {
  readonly entityId?: string | null;
  readonly walletId?: string | null;
  readonly kinds?: readonly DataChangeKind[];
}

function matches(change: DataChange, match: SpPulseMatch | null): boolean {
  if (!match) return false;
  if (match.entityId && change.entityId === match.entityId) return true;
  if (match.walletId && change.walletIds?.includes(match.walletId)) return true;
  return !!match.kinds && match.kinds.includes(change.kind);
}

/**
 * Data animation (ADR-0015 §5): reacts ONLY to a confirmed `DataChange` of MotionEventsService — never to data
 * appearing or changing on screen (shared `core/motion/motion-marks`). `min`: a short honey highlight
 * (`sp-pulse--min`, 600 ms); `full`: a sunlight glint along the stem bar plus the highlight (`sp-pulse--full`, 1.1 s);
 * `off`: nothing. Styles live in the renderers.
 */
@Directive({ selector: '[spPulse]', standalone: true })
export class SpPulseDirective {
  readonly spPulse = input<SpPulseMatch | null>(null);

  private readonly marks = motionMarkMap<true>(
    (event) => (event.type === 'data-change' && matches(event, this.spPulse()) ? { ids: ['self'], value: true } : null),
    { holdMs: { min: 600, full: 1100 } },
  );

  constructor() {
    replayMarkClasses(
      inject<ElementRef<HTMLElement>>(ElementRef).nativeElement,
      computed(() => this.marks().get('self')),
      (level) => [level === 'full' ? 'sp-pulse--full' : 'sp-pulse--min'],
    );
  }
}

/**
 * Milestone (ADR-0015 §5): the fund plant blooms ONLY on `Milestone 'fund-goal-reached'` for this fund — a confirmed
 * `isReached` false → true of this session. `full`: petals open one by one with a halo (`sp-bloom-play`, once, 1.6 s);
 * `min`: a short highlight of the card (`sp-bloom-flash`, 700 ms); `off`: the static «Цель достигнута» status only.
 */
@Directive({ selector: '[spBloom]', standalone: true })
export class SpBloomDirective {
  /** Fund id of the card. */
  readonly spBloom = input<string | null>(null);

  private readonly marks = motionMarkMap<true>(
    (event) => (onGoalReached(event)?.[0] === this.spBloom() && this.spBloom() ? { ids: ['self'], value: true } : null),
    { holdMs: { min: 700, full: 1800 } },
  );

  constructor() {
    replayMarkClasses(
      inject<ElementRef<HTMLElement>>(ElementRef).nativeElement,
      computed(() => this.marks().get('self')),
      (level) => [level === 'full' ? 'sp-bloom-play' : 'sp-bloom-flash'],
    );
  }
}
