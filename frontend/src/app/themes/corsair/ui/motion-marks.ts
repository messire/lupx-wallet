import { DestroyRef, Signal, inject, signal } from '@angular/core';
import { DataChangeKind, MotionEventsService } from '../../../core/motion/motion-events.service';
import { MotionService } from '../../../core/motion/motion.service';

/**
 * Ids of funds whose goal was reached by a confirmed write in this session (`Milestone 'fund-goal-reached'`, ADR-0015
 * §5). Only reacts to published events — never inferred from data. Call in an injection context of a renderer.
 * The mark is kept (a static circled X stays anyway); the animation itself runs only at motion level `full` (CSS).
 */
export function fundMilestones(): Signal<ReadonlySet<string>> {
  const events = inject(MotionEventsService);
  const motion = inject(MotionService);
  const reached = signal<ReadonlySet<string>>(new Set());
  const subscription = events.milestones$.subscribe((milestone) => {
    if (milestone.kind !== 'fund-goal-reached' || motion.effective() === 'off') return;
    reached.update((ids) => new Set([...ids, milestone.fundId]));
  });
  inject(DestroyRef).onDestroy(() => subscription.unsubscribe());
  return reached;
}

/**
 * The latest confirmed data change of the given kinds (entity id + a counter that changes on every event), for a
 * one-shot highlight or coin animation. `null` until an event arrives; cleared after `holdMs`. Ignores events while
 * motion is `off`.
 */
export function latestChange(kinds: readonly DataChangeKind[], holdMs = 1600): Signal<{ readonly entityId: string; readonly walletIds: readonly string[]; readonly seq: number } | null> {
  const events = inject(MotionEventsService);
  const motion = inject(MotionService);
  const latest = signal<{ readonly entityId: string; readonly walletIds: readonly string[]; readonly seq: number } | null>(null);
  let seq = 0;
  let timer: ReturnType<typeof setTimeout> | null = null;
  const subscription = events.dataChanges$.subscribe((change) => {
    if (!kinds.includes(change.kind) || motion.effective() === 'off') return;
    latest.set({ entityId: change.entityId, walletIds: change.walletIds ?? [], seq: ++seq });
    if (timer) clearTimeout(timer);
    timer = setTimeout(() => latest.set(null), holdMs);
  });
  inject(DestroyRef).onDestroy(() => {
    subscription.unsubscribe();
    if (timer) clearTimeout(timer);
  });
  return latest;
}
