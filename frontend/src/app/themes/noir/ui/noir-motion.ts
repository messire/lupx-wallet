import { DestroyRef, Signal, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { DataChange, Milestone, MotionEventsService } from '../../../core/motion/motion-events.service';
import { MotionService } from '../../../core/motion/motion.service';

/** How long a confirmed change stays marked (covers the longest Noir data animation). */
const MARK_MS = 1400;

/**
 * Ids marked by confirmed motion events (ADR-0015 §5): the renderer only reacts to MotionEventsService — it never
 * infers a change from its data. Nothing is marked while the effective motion level is `off`. Timers are cleared on
 * destroy. Call in an injection context (a renderer constructor/field).
 */
export function noirMotionMarks(select: (event: DataChange) => readonly string[]): Signal<ReadonlySet<string>> {
  const events = inject(MotionEventsService);
  const motion = inject(MotionService);
  const destroyRef = inject(DestroyRef);
  const marks = signal<ReadonlySet<string>>(new Set());
  const timers = new Set<ReturnType<typeof setTimeout>>();

  events.dataChanges$.pipe(takeUntilDestroyed(destroyRef)).subscribe((event) => {
    if (motion.effective() === 'off') {
      return;
    }
    const ids = select(event);
    if (ids.length === 0) {
      return;
    }
    marks.update((current) => new Set([...current, ...ids]));
    const timer = setTimeout(() => {
      timers.delete(timer);
      marks.update((current) => new Set([...current].filter((id) => !ids.includes(id))));
    }, MARK_MS);
    timers.add(timer);
  });
  destroyRef.onDestroy(() => timers.forEach((timer) => clearTimeout(timer)));
  return marks.asReadonly();
}

/**
 * Funds whose goal was just reached by a confirmed write (`fund-goal-reached` milestone only — reserve coverage,
 * closing or a reload never stamp). Empty while motion is `off`: the static «Достигнут» stamp is shown anyway.
 */
export function noirMilestoneMarks(): Signal<ReadonlySet<string>> {
  const events = inject(MotionEventsService);
  const motion = inject(MotionService);
  const destroyRef = inject(DestroyRef);
  const marks = signal<ReadonlySet<string>>(new Set());
  const timers = new Set<ReturnType<typeof setTimeout>>();

  events.milestones$.pipe(takeUntilDestroyed(destroyRef)).subscribe((milestone: Milestone) => {
    if (milestone.kind !== 'fund-goal-reached' || motion.effective() === 'off') {
      return;
    }
    marks.update((current) => new Set([...current, milestone.fundId]));
    const timer = setTimeout(() => {
      timers.delete(timer);
      marks.update((current) => new Set([...current].filter((id) => id !== milestone.fundId)));
    }, MARK_MS);
    timers.add(timer);
  });
  destroyRef.onDestroy(() => timers.forEach((timer) => clearTimeout(timer)));
  return marks.asReadonly();
}
