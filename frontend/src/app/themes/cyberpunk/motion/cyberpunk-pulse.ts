import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { DataChangeKind, MotionEventsService } from '../../../core/motion/motion-events.service';
import { MotionService } from '../../../core/motion/motion.service';

/** A confirmed change the renderer is showing right now. */
export interface CyberpunkPulseState {
  /** Entity ids touched by the change: the entity itself and the wallets whose balance changed. */
  readonly ids: ReadonlySet<string>;
  readonly kind: DataChangeKind | 'fund-goal-reached';
  /** `min` — a short highlight; `full` — the theme visualisation (scan, wire pulse, ring). */
  readonly level: 'min' | 'full';
}

/** Highlight lengths: the CSS animations of the renderers fit into them. */
const DURATION_MS = { min: 900, full: 1400 } as const;

/**
 * Data animation and milestones of the Cyberpunk renderers (ADR-0015 §5). Provided per renderer component; it only
 * reacts to MotionEventsService events (published by the owner after a confirmed write) and never infers changes from
 * the view model. Nothing happens at motion level `off`; the timer is cleared on destroy.
 */
@Injectable()
export class CyberpunkPulse {
  private readonly motion = inject(MotionService);
  private timer: ReturnType<typeof setTimeout> | null = null;

  /** The change being shown, or null. */
  readonly state = signal<CyberpunkPulseState | null>(null);

  constructor() {
    const destroyRef = inject(DestroyRef);
    inject(MotionEventsService)
      .events$.pipe(takeUntilDestroyed(destroyRef))
      .subscribe((event) => {
        const level = this.motion.effective();
        if (level === 'off') {
          return;
        }
        if (event.type === 'milestone') {
          this.show({ ids: new Set([event.fundId]), kind: 'fund-goal-reached', level });
        } else {
          this.show({ ids: new Set([event.entityId, ...(event.walletIds ?? [])]), kind: event.kind, level });
        }
      });
    destroyRef.onDestroy(() => this.clearTimer());
  }

  /** The id is part of the change being shown (optionally of one of the kinds). */
  has(id: string, kinds?: readonly CyberpunkPulseState['kind'][]): boolean {
    const state = this.state();
    return !!state && state.ids.has(id) && (!kinds || kinds.includes(state.kind));
  }

  /** The fund's goal was just reached (milestone, once per event). */
  milestone(fundId: string): boolean {
    return this.has(fundId, ['fund-goal-reached']);
  }

  /** Current level of a shown change for the id, for a CSS modifier. */
  levelFor(id: string): 'min' | 'full' | null {
    return this.has(id) ? (this.state()?.level ?? null) : null;
  }

  private show(state: CyberpunkPulseState): void {
    this.clearTimer();
    this.state.set(state);
    this.timer = setTimeout(() => {
      this.timer = null;
      this.state.set(null);
    }, DURATION_MS[state.level]);
  }

  private clearTimer(): void {
    if (this.timer !== null) {
      clearTimeout(this.timer);
      this.timer = null;
    }
  }
}
