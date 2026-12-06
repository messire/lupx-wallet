import { Signal } from '@angular/core';
import { MotionEvent } from '../../../core/motion/motion-events.service';
import { motionMarks } from '../../../core/motion/motion-marks';

/**
 * Data animation / milestone hook of the theme renderers (ADR-0015 §5) on the shared `core/motion/motion-marks`:
 * reacts ONLY to confirmed motion events (never infers changes from data). `select` maps an event to the ids it
 * concerns (or null to ignore it); the ids are «hot» for `durationMs`. Nothing happens at motion level `off`.
 * Call in an injection context (a field initializer of the renderer).
 */
export function pulseOnMotionEvents(select: (event: MotionEvent) => readonly string[] | null, durationMs = 1400): Signal<ReadonlySet<string>> {
  return motionMarks(select, { holdMs: durationMs });
}
