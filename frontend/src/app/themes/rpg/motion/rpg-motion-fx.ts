import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { formatAmount } from '@shared/money/money';
import { MotionService } from '../../../core/motion/motion.service';
import { DataChange, DataChangeKind, MotionEventsService } from '../../../core/motion/motion-events.service';

/** A confirmed change shown on an element for a moment (rpg.md «Data animation»). */
export interface RpgFlash {
  readonly kind: DataChangeKind;
  /** «Подтверждено: +100.00 USD» — the server amount, never recomputed. */
  readonly label: string;
  /** Changes on every event, so a repeated change restarts the CSS animation (`@for … track`). */
  readonly seq: number;
}

const KIND_LABEL: Readonly<Record<DataChangeKind, string>> = {
  income: 'доход',
  expense: 'расход',
  transfer: 'перевод',
  reserve: 'в резерв',
  release: 'снято с резерва',
  'fund-spending': 'расход в счёт фонда',
  adjustment: 'корректировка',
};

const SIGN: Partial<Record<DataChangeKind, string>> = { income: '+', expense: '−', 'fund-spending': '−' };

/** Text of a confirmed change: kind (a transfer is never an expense, a reserve never a write-off) and server amount. */
export function flashLabel(change: DataChange): string {
  const amount = change.amount;
  if (!amount) {
    return `Подтверждено: ${KIND_LABEL[change.kind]}`;
  }
  const unsigned = amount.amount.startsWith('-') ? amount.amount.slice(1) : amount.amount;
  const code = amount.currencyCode ?? '';
  const text = `${SIGN[change.kind] ?? ''}${formatAmount(unsigned, code || null)}${code ? ' ' + code : ''}`;
  return `Подтверждено: ${KIND_LABEL[change.kind]} ${text}`;
}

/**
 * Per-renderer helper for data animations and milestones (ADR-0015 §5). Reacts ONLY to events of
 * {@link MotionEventsService} (published by the page after a confirmed write) — never infers a change from data.
 * Nothing is shown at motion level `off`; the CSS of the renderer decides what `min` and `full` look like.
 * Provide it in the renderer's `providers`; timers and subscriptions end with the renderer.
 */
@Injectable()
export class RpgMotionFx {
  private readonly motion = inject(MotionService);
  private readonly events = inject(MotionEventsService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly timers = new Set<ReturnType<typeof setTimeout>>();
  private seq = 0;

  /** Flashes by element key (wallet id, fund id, operation id…). */
  readonly flashes = signal<ReadonlyMap<string, RpgFlash>>(new Map());
  /** Fund ids whose goal was just reached (milestone `fund-goal-reached`), for the one-time seal stamp. */
  readonly milestones = signal<ReadonlySet<string>>(new Set());

  constructor() {
    this.destroyRef.onDestroy(() => {
      this.timers.forEach((timer) => clearTimeout(timer));
      this.timers.clear();
    });
  }

  /** Effective motion level now. */
  level(): 'off' | 'min' | 'full' {
    return this.motion.effective();
  }

  /** Flash the keys `keysOf(change)` returns for every confirmed data change. */
  watchChanges(keysOf: (change: DataChange) => readonly string[]): void {
    const subscription = this.events.dataChanges$.subscribe((change) => {
      if (this.motion.effective() === 'off') {
        return;
      }
      const keys = keysOf(change);
      if (keys.length === 0) {
        return;
      }
      const flash: RpgFlash = { kind: change.kind, label: flashLabel(change), seq: ++this.seq };
      this.flashes.update((current) => {
        const next = new Map(current);
        keys.forEach((key) => next.set(key, flash));
        return next;
      });
      this.later(this.motion.effective() === 'full' ? 2600 : 2200, () =>
        this.flashes.update((current) => {
          const next = new Map(current);
          keys.forEach((key) => {
            if (next.get(key)?.seq === flash.seq) {
              next.delete(key);
            }
          });
          return next;
        }),
      );
    });
    this.destroyRef.onDestroy(() => subscription.unsubscribe());
  }

  /** Mark funds whose goal was reached by a confirmed write; the stamp plays once (only at `full`). */
  watchMilestones(): void {
    const subscription = this.events.milestones$.subscribe((milestone) => {
      if (milestone.kind !== 'fund-goal-reached' || this.motion.effective() !== 'full') {
        return;
      }
      this.milestones.update((current) => new Set(current).add(milestone.fundId));
      this.later(1800, () =>
        this.milestones.update((current) => {
          const next = new Set(current);
          next.delete(milestone.fundId);
          return next;
        }),
      );
    });
    this.destroyRef.onDestroy(() => subscription.unsubscribe());
  }

  private later(ms: number, run: () => void): void {
    const timer = setTimeout(() => {
      this.timers.delete(timer);
      run();
    }, ms);
    this.timers.add(timer);
  }
}
