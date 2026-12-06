import { DestroyRef, Signal, inject, signal } from '@angular/core';
import { MotionService } from '../../../core/motion/motion.service';
import { DataChange, MotionEventsService } from '../../../core/motion/motion-events.service';

/** How long a confirmed change keeps its «inking» mark (the CSS animations are shorter). */
const INK_MS = 900;

/**
 * Ids touched by a confirmed data change (ADR-0015 §5), for a short ink re-draw. Only reacts to MotionEventsService
 * events — never infers a change from data. Empty at motion `off`. Call in an injection context (a renderer field).
 */
export function confirmedChanges(idsOf: (change: DataChange) => readonly string[]): Signal<ReadonlySet<string>> {
  const motion = inject(MotionService);
  const events = inject(MotionEventsService);
  const marked = signal<ReadonlySet<string>>(new Set());
  const timers = new Set<ReturnType<typeof setTimeout>>();
  const subscription = events.dataChanges$.subscribe((change) => {
    if (motion.effective() === 'off') {
      return;
    }
    const ids = idsOf(change);
    if (ids.length === 0) {
      return;
    }
    marked.update((current) => new Set([...current, ...ids]));
    const timer = setTimeout(() => {
      timers.delete(timer);
      marked.update((current) => new Set([...current].filter((id) => !ids.includes(id))));
    }, INK_MS);
    timers.add(timer);
  });
  inject(DestroyRef).onDestroy(() => {
    subscription.unsubscribe();
    timers.forEach(clearTimeout);
  });
  return marked.asReadonly();
}

/**
 * Funds whose goal was just reached by a confirmed write (`Milestone 'fund-goal-reached'`): the seal is lowered at
 * motion `full` only; at `min`/`off` the static seal (from `isReached`) is all there is.
 */
export function goalMilestones(): Signal<ReadonlySet<string>> {
  const motion = inject(MotionService);
  const events = inject(MotionEventsService);
  const stamped = signal<ReadonlySet<string>>(new Set());
  const timers = new Set<ReturnType<typeof setTimeout>>();
  const subscription = events.milestones$.subscribe((milestone) => {
    if (milestone.kind !== 'fund-goal-reached' || motion.effective() !== 'full') {
      return;
    }
    stamped.update((current) => new Set([...current, milestone.fundId]));
    const timer = setTimeout(() => {
      timers.delete(timer);
      stamped.update((current) => new Set([...current].filter((id) => id !== milestone.fundId)));
    }, INK_MS);
    timers.add(timer);
  });
  inject(DestroyRef).onDestroy(() => {
    subscription.unsubscribe();
    timers.forEach(clearTimeout);
  });
  return stamped.asReadonly();
}
