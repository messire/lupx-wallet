import { Signal } from '@angular/core';
import { DataChange } from '../../../core/motion/motion-events.service';
import { motionMarks, onDataChange, onGoalReached } from '../../../core/motion/motion-marks';

/** How long a confirmed change keeps its «inking» mark (the CSS animations are shorter). */
const INK_MS = 900;

/**
 * Ids touched by a confirmed data change (ADR-0015 §5), for a short ink re-draw — shared `core/motion/motion-marks`.
 * Only reacts to MotionEventsService events — never infers a change from data. Empty at motion `off`.
 * Call in an injection context (a renderer field).
 */
export function confirmedChanges(idsOf: (change: DataChange) => readonly string[]): Signal<ReadonlySet<string>> {
  return motionMarks(onDataChange(idsOf), { holdMs: INK_MS });
}

/**
 * Funds whose goal was just reached by a confirmed write (`Milestone 'fund-goal-reached'`): the seal is lowered at
 * motion `full` only; at `min`/`off` the static seal (from `isReached`) is all there is.
 */
export function goalMilestones(): Signal<ReadonlySet<string>> {
  return motionMarks(onGoalReached, { holdMs: INK_MS, levels: ['full'] });
}
