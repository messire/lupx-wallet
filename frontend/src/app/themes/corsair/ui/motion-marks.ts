import { Signal, computed } from '@angular/core';
import { DataChangeKind } from '../../../core/motion/motion-events.service';
import { motionMarkMap, motionMarks, onGoalReached } from '../../../core/motion/motion-marks';

/**
 * Ids of funds whose goal was just reached by a confirmed write (`Milestone 'fund-goal-reached'`, ADR-0015 §5), for
 * the one-time ring and stamp of the voyage (CSS, motion level `full`). Built on the shared `core/motion/motion-marks`;
 * the static circled X comes from `isReached` of the view model. Call in an injection context of a renderer.
 */
export function fundMilestones(): Signal<ReadonlySet<string>> {
  return motionMarks(onGoalReached, { holdMs: 1600 });
}

/**
 * The latest confirmed data change of the given kinds (entity id, wallet ids and a counter that changes on every
 * event), for a one-shot highlight or coin animation; `null` when none is shown. Shared `core/motion/motion-marks`.
 */
export function latestChange(kinds: readonly DataChangeKind[], holdMs = 1600): Signal<{ readonly entityId: string; readonly walletIds: readonly string[]; readonly seq: number } | null> {
  const marks = motionMarkMap(
    (event) =>
      event.type === 'data-change' && kinds.includes(event.kind)
        ? { ids: ['latest'], value: { entityId: event.entityId, walletIds: event.walletIds ?? [] } }
        : null,
    { holdMs },
  );
  return computed(() => {
    const mark = marks().get('latest');
    return mark ? { ...mark.value, seq: mark.seq } : null;
  });
}
