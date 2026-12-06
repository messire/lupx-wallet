import { Injectable } from '@angular/core';
import { DataChangeKind } from '../../../core/motion/motion-events.service';
import { changedIds, motionMarkMap, onGoalReached } from '../../../core/motion/motion-marks';

/** Kind of a shown mark: a data change kind or the fund milestone. */
export type CyberpunkPulseKind = DataChangeKind | 'fund-goal-reached';

/** Highlight lengths: the CSS animations of the renderers fit into them. */
const DURATION_MS = { min: 900, full: 1400 } as const;

/**
 * Data animation and milestones of the Cyberpunk renderers (ADR-0015 §5) on the shared `core/motion/motion-marks`.
 * Provided per renderer component; it only reacts to MotionEventsService events (published by the owner after a
 * confirmed write) and never infers changes from the view model. Nothing happens at motion level `off`. A data change
 * and a milestone of the same fund are separate marks and do not overwrite each other.
 */
@Injectable()
export class CyberpunkPulse {
  private readonly changes = motionMarkMap<DataChangeKind>(
    (event) => (event.type === 'data-change' ? { ids: changedIds(event), value: event.kind } : null),
    { holdMs: DURATION_MS },
  );
  private readonly milestones = motionMarkMap<'fund-goal-reached'>(
    (event) => {
      const ids = onGoalReached(event);
      return ids ? { ids, value: 'fund-goal-reached' } : null;
    },
    { holdMs: DURATION_MS },
  );

  /** The id is part of a change being shown (optionally of one of the kinds). */
  has(id: string, kinds?: readonly CyberpunkPulseKind[]): boolean {
    const change = this.changes().get(id);
    const milestone = this.milestones().get(id);
    return [change, milestone].some((mark) => !!mark && (!kinds || kinds.includes(mark.value)));
  }

  /** The fund's goal was just reached (milestone, once per event). */
  milestone(fundId: string): boolean {
    return this.milestones().has(fundId);
  }

  /** Current level of a shown change for the id, for a CSS modifier. */
  levelFor(id: string): 'min' | 'full' | null {
    return (this.milestones().get(id) ?? this.changes().get(id))?.level ?? null;
  }
}
