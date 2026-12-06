import { DestroyRef, Signal, inject, signal } from '@angular/core';
import { MotionEvent, MotionEventsService } from '../../../core/motion/motion-events.service';
import { MotionService } from '../../../core/motion/motion.service';

/**
 * Data animation / milestone hook of the theme renderers (ADR-0015 §5): reacts ONLY to confirmed motion events
 * (never infers changes from data). `select` maps an event to the ids it concerns (or null to ignore it); the ids are
 * «hot» for `durationMs`, then cleared. Nothing happens at motion level `off`; timers are cleared on destroy.
 * Call in an injection context (a field initializer of the renderer).
 */
export function pulseOnMotionEvents(select: (event: MotionEvent) => readonly string[] | null, durationMs = 1400): Signal<ReadonlySet<string>> {
  const events = inject(MotionEventsService);
  const motion = inject(MotionService);
  const hot = signal<ReadonlySet<string>>(new Set());
  const timers = new Set<ReturnType<typeof setTimeout>>();

  const subscription = events.events$.subscribe((event) => {
    if (motion.effective() === 'off') {
      return;
    }
    const ids = select(event);
    if (!ids || ids.length === 0) {
      return;
    }
    hot.update((current) => new Set([...current, ...ids]));
    const timer = setTimeout(() => {
      timers.delete(timer);
      hot.update((current) => {
        const next = new Set(current);
        ids.forEach((id) => next.delete(id));
        return next;
      });
    }, durationMs);
    timers.add(timer);
  });

  inject(DestroyRef).onDestroy(() => {
    subscription.unsubscribe();
    timers.forEach((timer) => clearTimeout(timer));
    timers.clear();
  });
  return hot.asReadonly();
}
