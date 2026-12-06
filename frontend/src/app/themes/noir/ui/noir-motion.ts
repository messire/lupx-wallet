import { Signal } from '@angular/core';
import { DataChange } from '../../../core/motion/motion-events.service';
import { motionMarks, onDataChange, onGoalReached } from '../../../core/motion/motion-marks';

/** How long a confirmed change stays marked (covers the longest Noir data animation). */
const MARK_MS = 1400;

/**
 * Ids marked by confirmed motion events (ADR-0015 §5), on the shared `core/motion/motion-marks`: the renderer only
 * reacts to MotionEventsService — it never infers a change from its data. Nothing is marked at motion `off`.
 * Call in an injection context (a renderer constructor/field).
 */
export function noirMotionMarks(select: (event: DataChange) => readonly string[]): Signal<ReadonlySet<string>> {
  return motionMarks(onDataChange(select), { holdMs: MARK_MS });
}

/**
 * Funds whose goal was just reached by a confirmed write (`fund-goal-reached` milestone only — reserve coverage,
 * closing or a reload never stamp). Empty while motion is `off`: the static «Достигнут» stamp is shown anyway.
 */
export function noirMilestoneMarks(): Signal<ReadonlySet<string>> {
  return motionMarks(onGoalReached, { holdMs: MARK_MS });
}
