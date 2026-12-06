import { Injectable, Injector, Signal, computed, inject, signal } from '@angular/core';
import { formatAmount } from '@shared/money/money';
import { MotionService } from '../../../core/motion/motion.service';
import { DataChange, DataChangeKind } from '../../../core/motion/motion-events.service';
import { MotionMark, motionMarkMap, motionMarks, onGoalReached } from '../../../core/motion/motion-marks';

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
 * Per-renderer helper for data animations and milestones (ADR-0015 §5) on the shared `core/motion/motion-marks`.
 * Reacts ONLY to events of MotionEventsService (published by the page after a confirmed write) — never infers a
 * change from data. Nothing is shown at motion level `off`; the CSS of the renderer decides what `min` and `full`
 * look like. Provide it in the renderer's `providers`; timers and subscriptions end with the renderer.
 */
@Injectable()
export class RpgMotionFx {
  private readonly motion = inject(MotionService);
  private readonly injector = inject(Injector);
  private readonly changeSource = signal<Signal<ReadonlyMap<string, MotionMark<RpgFlash>>> | null>(null);
  private readonly milestoneSource = signal<Signal<ReadonlySet<string>> | null>(null);

  /** Flashes by element key (wallet id, fund id, operation id…). */
  readonly flashes = computed<ReadonlyMap<string, RpgFlash>>(() => {
    const marks = this.changeSource()?.() ?? new Map<string, MotionMark<RpgFlash>>();
    return new Map([...marks].map(([key, mark]) => [key, { ...mark.value, seq: mark.seq }]));
  });
  /** Fund ids whose goal was just reached (milestone `fund-goal-reached`), for the one-time seal stamp. */
  readonly milestones = computed<ReadonlySet<string>>(() => this.milestoneSource()?.() ?? new Set<string>());

  /** Effective motion level now. */
  level(): 'off' | 'min' | 'full' {
    return this.motion.effective();
  }

  /** Flash the keys `keysOf(change)` returns for every confirmed data change. */
  watchChanges(keysOf: (change: DataChange) => readonly string[]): void {
    this.changeSource.set(
      motionMarkMap<RpgFlash>(
        (event) => (event.type === 'data-change' ? { ids: keysOf(event), value: { kind: event.kind, label: flashLabel(event), seq: 0 } } : null),
        { holdMs: { min: 2200, full: 2600 }, injector: this.injector },
      ),
    );
  }

  /** Mark funds whose goal was reached by a confirmed write; the stamp plays once (only at `full`). */
  watchMilestones(): void {
    this.milestoneSource.set(motionMarks(onGoalReached, { holdMs: 1800, levels: ['full'], injector: this.injector }));
  }
}
