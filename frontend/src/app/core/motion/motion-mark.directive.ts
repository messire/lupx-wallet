import { Directive, ElementRef, Signal, computed, effect, inject, input } from '@angular/core';
import { DataChangeKind } from './motion-events.service';
import { ActiveMotionLevel, MotionMark, changedIds, motionMarkMap, onGoalReached } from './motion-marks';

/**
 * Restarts one-shot CSS classes on `el` for every new mark (`seq`) and removes them when the mark ends — a repeated
 * confirmed change replays the animation. For directives of the default renderers and of themes.
 * Call in an injection context (creates an `effect`).
 */
export function replayMarkClasses(el: HTMLElement, mark: Signal<MotionMark<unknown> | undefined>, classesOf: (level: ActiveMotionLevel) => readonly string[]): void {
  let shown = 0;
  let applied: readonly string[] = [];
  effect(() => {
    const current = mark();
    if (!current) {
      el.classList.remove(...applied);
      applied = [];
      shown = 0;
      return;
    }
    if (current.seq === shown) {
      return;
    }
    shown = current.seq;
    el.classList.remove(...applied);
    void el.offsetWidth; // restart the CSS animation
    applied = classesOf(current.level);
    el.classList.add(...applied);
  });
}

/**
 * Data animation of the default renderers (Indigo Glass, and every theme for the slots it does not override;
 * ADR-0015 §5, indigo-glass.md «Motion»): the host — a row or a card of the entity `lwMotionChange` (an operation,
 * transfer, fund or wallet id) — gets `lw-confirmed` (motion `min`: a short frame) or `lw-confirmed lw-confirmed--full`
 * (`full`: a light sweep across it) ONLY when a confirmed `DataChange` of MotionEventsService names it (the entity or
 * one of its wallets). Loading, refetch and theme switch never animate; nothing at `off`. Styles: src/styles.scss.
 */
@Directive({ selector: '[lwMotionChange]', standalone: true, host: { class: 'lw-motion-mark' } })
export class MotionChangeDirective {
  /** Id of the shown entity. */
  readonly lwMotionChange = input<string | null | undefined>(null);
  /** Only these change kinds (all when omitted), e.g. fund kinds for a fund card. */
  readonly lwMotionChangeKinds = input<readonly DataChangeKind[] | null>(null);

  private readonly marks = motionMarkMap<true>(
    (event) => {
      const id = this.lwMotionChange();
      const kinds = this.lwMotionChangeKinds();
      if (!id || event.type !== 'data-change' || (kinds && !kinds.includes(event.kind))) {
        return null;
      }
      return changedIds(event).includes(id) ? { ids: ['host'], value: true } : null;
    },
    { holdMs: { min: 1200, full: 1400 } },
  );

  constructor() {
    replayMarkClasses(
      inject<ElementRef<HTMLElement>>(ElementRef).nativeElement,
      computed(() => this.marks().get('host')),
      (level) => (level === 'full' ? ['lw-confirmed', 'lw-confirmed--full'] : ['lw-confirmed']),
    );
  }
}

/**
 * Milestone of the default renderers: two soft light pulses around the fund card (`lw-goal-pulse`) ONLY on
 * `Milestone 'fund-goal-reached'` for `lwMotionGoal` and ONLY at motion `full`. At `min`/`off` the static
 * «Достигнут» badge from `isReached` is all there is (03-theme-system.md «Motion»). Styles: src/styles.scss.
 */
@Directive({ selector: '[lwMotionGoal]', standalone: true, host: { class: 'lw-motion-mark' } })
export class MotionGoalDirective {
  /** Fund id of the card. */
  readonly lwMotionGoal = input<string | null | undefined>(null);

  private readonly marks = motionMarkMap<true>(
    (event) => {
      const id = this.lwMotionGoal();
      return id && onGoalReached(event)?.includes(id) ? { ids: ['host'], value: true } : null;
    },
    { holdMs: 2000, levels: ['full'] },
  );

  constructor() {
    replayMarkClasses(
      inject<ElementRef<HTMLElement>>(ElementRef).nativeElement,
      computed(() => this.marks().get('host')),
      () => ['lw-goal-pulse'],
    );
  }
}
