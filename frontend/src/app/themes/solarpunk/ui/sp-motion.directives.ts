import { DestroyRef, Directive, ElementRef, inject, input } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { DataChange, DataChangeKind, MotionEventsService } from '../../../core/motion/motion-events.service';
import { MotionService } from '../../../core/motion/motion.service';

/**
 * What a data animation of the Solarpunk theme listens to: an entity id (fund/operation/transfer), wallet ids whose
 * balance changed, or any change of the given kinds (e.g. the dashboard totals react to every confirmed write).
 */
export interface SpPulseMatch {
  readonly entityId?: string | null;
  readonly walletId?: string | null;
  readonly kinds?: readonly DataChangeKind[];
}

function matches(change: DataChange, match: SpPulseMatch | null): boolean {
  if (!match) return false;
  if (match.entityId && change.entityId === match.entityId) return true;
  if (match.walletId && change.walletIds?.includes(match.walletId)) return true;
  return !!match.kinds && match.kinds.includes(change.kind);
}

/**
 * Data animation (ADR-0015 §5): reacts ONLY to a confirmed `DataChange` of MotionEventsService — never to data
 * appearing or changing on screen. `min`: a short honey highlight (`sp-pulse--min`, 600 ms); `full`: a sunlight glint
 * along the stem bar plus the highlight (`sp-pulse--full`, 1.1 s); `off`: nothing. Styles live in the renderers.
 */
@Directive({ selector: '[spPulse]', standalone: true })
export class SpPulseDirective {
  private readonly el = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly motion = inject(MotionService);
  private timer: ReturnType<typeof setTimeout> | null = null;

  readonly spPulse = input<SpPulseMatch | null>(null);

  constructor() {
    inject(MotionEventsService)
      .dataChanges$.pipe(takeUntilDestroyed())
      .subscribe((change) => {
        const level = this.motion.effective();
        if (level === 'off' || !matches(change, this.spPulse())) return;
        this.play(level === 'full' ? 'sp-pulse--full' : 'sp-pulse--min', level === 'full' ? 1100 : 600);
      });
    inject(DestroyRef).onDestroy(() => this.clear());
  }

  private play(cls: string, ms: number): void {
    const node = this.el.nativeElement;
    this.clear();
    node.classList.remove('sp-pulse--full', 'sp-pulse--min');
    void node.offsetWidth; // restart the animation
    node.classList.add(cls);
    this.timer = setTimeout(() => {
      node.classList.remove(cls);
      this.timer = null;
    }, ms);
  }

  private clear(): void {
    if (this.timer) clearTimeout(this.timer);
    this.timer = null;
  }
}

/**
 * Milestone (ADR-0015 §5): the fund plant blooms ONLY on `Milestone 'fund-goal-reached'` for this fund — a confirmed
 * `isReached` false → true of this session. `full`: petals open one by one with a halo (`sp-bloom-play`, once, 1.6 s);
 * `min`: a short highlight of the card (`sp-bloom-flash`, 700 ms); `off`: the static «Цель достигнута» status only.
 */
@Directive({ selector: '[spBloom]', standalone: true })
export class SpBloomDirective {
  private readonly el = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly motion = inject(MotionService);
  private timer: ReturnType<typeof setTimeout> | null = null;

  /** Fund id of the card. */
  readonly spBloom = input<string | null>(null);

  constructor() {
    inject(MotionEventsService)
      .milestones$.pipe(takeUntilDestroyed())
      .subscribe((milestone) => {
        const level = this.motion.effective();
        if (level === 'off' || milestone.kind !== 'fund-goal-reached' || milestone.fundId !== this.spBloom()) return;
        const cls = level === 'full' ? 'sp-bloom-play' : 'sp-bloom-flash';
        const node = this.el.nativeElement;
        if (this.timer) clearTimeout(this.timer);
        node.classList.add(cls);
        this.timer = setTimeout(() => {
          node.classList.remove(cls);
          this.timer = null;
        }, level === 'full' ? 1800 : 700);
      });
    inject(DestroyRef).onDestroy(() => {
      if (this.timer) clearTimeout(this.timer);
    });
  }
}
