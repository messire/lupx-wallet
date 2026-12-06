import { DestroyRef, Injector, Signal, assertInInjectionContext, computed, inject, runInInjectionContext, signal } from '@angular/core';
import { DataChange, DataChangeKind, MotionEvent, MotionEventsService } from './motion-events.service';
import { MotionService } from './motion.service';

/** A motion level at which something moves (`off` never marks anything). */
export type ActiveMotionLevel = 'min' | 'full';

export interface MotionMarkOptions {
  /** How long an id stays marked: one value, or per level (the CSS animations of the theme fit into it). */
  readonly holdMs: number | Readonly<Record<ActiveMotionLevel, number>>;
  /**
   * Levels at which an event marks (default: both). A milestone celebration is usually `['full']`: at `min` the
   * static «Цель достигнута» status from the view model is all there is (03-theme-system.md «Motion»).
   */
  readonly levels?: readonly ActiveMotionLevel[];
  /** Injector for a call outside an injection context (e.g. a helper service method). */
  readonly injector?: Injector;
}

/** What an event marks: the ids, and a value kept per id (e.g. a label or the kind of the change). */
export interface MotionMarkSelection<T> {
  readonly ids: readonly string[];
  readonly value: T;
}

/** A mark with the level it was made at and a sequence number that changes on every event (restarts a CSS animation). */
export interface MotionMark<T> {
  readonly value: T;
  readonly level: ActiveMotionLevel;
  readonly seq: number;
}

/**
 * The one implementation of «marks from motion events» for every renderer (ADR-0015 §5, review RECOMMENDED-1).
 *
 * Reacts ONLY to {@link MotionEventsService} events — published by the owner of a write after a confirmed answer —
 * and never infers a change from data, so loading, refetch and theme switch mark nothing. Nothing is marked while the
 * effective motion level is `off` or not in `levels`. Every id has its own timer: a repeated event for an id restarts
 * it (new `seq`), a milestone and a data change of one entity do not overwrite each other when the renderer keeps them
 * in two marks. Subscription and timers end with the injection context (`DestroyRef`).
 */
export function motionMarkMap<T>(
  select: (event: MotionEvent, level: ActiveMotionLevel) => MotionMarkSelection<T> | null | undefined,
  options: MotionMarkOptions,
): Signal<ReadonlyMap<string, MotionMark<T>>> {
  if (!options.injector) {
    assertInInjectionContext(motionMarkMap);
  }
  const run = <R>(fn: () => R): R => (options.injector ? runInInjectionContext(options.injector, fn) : fn());
  return run(() => {
    const events = inject(MotionEventsService);
    const motion = inject(MotionService);
    const destroyRef = inject(DestroyRef);
    const levels = options.levels ?? ['min', 'full'];
    const marks = signal<ReadonlyMap<string, MotionMark<T>>>(new Map());
    const timers = new Map<string, ReturnType<typeof setTimeout>>();
    let seq = 0;

    const subscription = events.events$.subscribe((event) => {
      const level = motion.effective();
      if (level === 'off' || !levels.includes(level)) {
        return;
      }
      const selection = select(event, level);
      if (!selection || selection.ids.length === 0) {
        return;
      }
      const mark: MotionMark<T> = { value: selection.value, level, seq: ++seq };
      const holdMs = typeof options.holdMs === 'number' ? options.holdMs : options.holdMs[level];
      marks.update((current) => {
        const next = new Map(current);
        selection.ids.forEach((id) => next.set(id, mark));
        return next;
      });
      for (const id of new Set(selection.ids)) {
        const previous = timers.get(id);
        if (previous !== undefined) {
          clearTimeout(previous);
        }
        timers.set(
          id,
          setTimeout(() => {
            timers.delete(id);
            marks.update((current) => {
              if (current.get(id)?.seq !== mark.seq) {
                return current;
              }
              const next = new Map(current);
              next.delete(id);
              return next;
            });
          }, holdMs),
        );
      }
    });

    destroyRef.onDestroy(() => {
      subscription.unsubscribe();
      timers.forEach((timer) => clearTimeout(timer));
      timers.clear();
    });
    return marks.asReadonly();
  });
}

/** {@link motionMarkMap} when only «is this id marked now» matters. */
export function motionMarks(select: (event: MotionEvent) => readonly string[] | null | undefined, options: MotionMarkOptions): Signal<ReadonlySet<string>> {
  const map = motionMarkMap<true>((event) => {
    const ids = select(event);
    return ids && ids.length > 0 ? { ids, value: true } : null;
  }, options);
  return computed(() => new Set(map().keys()));
}

/** Selector: a confirmed data change of the given kinds (all kinds when omitted) → ids from `idsOf`. */
export function onDataChange(idsOf: (change: DataChange) => readonly string[], kinds?: readonly DataChangeKind[]): (event: MotionEvent) => readonly string[] | null {
  return (event) => (event.type === 'data-change' && (!kinds || kinds.includes(event.kind)) ? idsOf(event) : null);
}

/** Selector: the changed entity and the wallets whose balance changed. */
export function changedIds(change: DataChange): readonly string[] {
  return [change.entityId, ...(change.walletIds ?? [])];
}

/** Selector: `Milestone 'fund-goal-reached'` → the fund id. Never inferred from `progress` or `toReserve`. */
export function onGoalReached(event: MotionEvent): readonly string[] | null {
  return event.type === 'milestone' && event.kind === 'fund-goal-reached' ? [event.fundId] : null;
}
