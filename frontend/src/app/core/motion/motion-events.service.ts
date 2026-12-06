import { Injectable } from '@angular/core';
import { Observable, Subject, filter } from 'rxjs';
import { Money } from '@shared/money/money';

/**
 * Kind of a confirmed money change (ADR-0015 §5 «Data animation»). A transfer is never an expense, a reserve never a
 * write-off, an adjustment never income/expense — themes animate each kind as what it is.
 */
export type DataChangeKind = 'income' | 'expense' | 'transfer' | 'reserve' | 'release' | 'fund-spending' | 'adjustment';

/** A user's write confirmed by the server in this session. Amounts are the server's, never recomputed. */
export interface DataChange {
  readonly type: 'data-change';
  readonly kind: DataChangeKind;
  /** The written entity: operation id (income/expense/adjustment), transfer id, fund id (reserve/release/fund-spending). */
  readonly entityId: string;
  /** Amount of the change as the server returned it, if the response carries one. */
  readonly amount?: Money;
  /** Wallets whose balance changed, if known (e.g. source and target of a transfer). */
  readonly walletIds?: readonly string[];
}

/** A confirmed state transition caused by the user in this session (ADR-0015 §5 «Milestones»). */
export interface Milestone {
  readonly type: 'milestone';
  /** `Fund.isReached` false → true (goal reached by expenses). Covering the reserve or closing a fund is NOT this. */
  readonly kind: 'fund-goal-reached';
  readonly fundId: string;
}

export type MotionEvent = DataChange | Milestone;

/**
 * True only for a transition seen in this session: the value on screen before the write was `false` and the
 * server's answer to that write is `true`. Unknown before-state (nothing on screen) gives no milestone.
 */
export function isGoalReachedTransition(before: { isReached: boolean } | null | undefined, after: { isReached: boolean } | null | undefined): boolean {
  return before?.isReached === false && after?.isReached === true;
}

/**
 * Bus of motion events for theme renderers (data animation, milestones).
 *
 * Publishing rule (ADR-0015 §5): call `publish*` ONLY in the success callback of a write the user started in this
 * session — never on initial load, refetch, retry of a read, theme switch, error or rollback. Pages/facades publish;
 * renderers and ambient layers only subscribe and must check `MotionService.effective()` before animating.
 */
@Injectable({ providedIn: 'root' })
export class MotionEventsService {
  private readonly subject = new Subject<MotionEvent>();

  readonly events$: Observable<MotionEvent> = this.subject.asObservable();
  readonly dataChanges$: Observable<DataChange> = this.events$.pipe(filter((event): event is DataChange => event.type === 'data-change'));
  readonly milestones$: Observable<Milestone> = this.events$.pipe(filter((event): event is Milestone => event.type === 'milestone'));

  publishDataChange(change: Omit<DataChange, 'type'>): void {
    this.subject.next({ type: 'data-change', ...change });
  }

  publishMilestone(milestone: Omit<Milestone, 'type'>): void {
    this.subject.next({ type: 'milestone', ...milestone });
  }
}

/**
 * The motion kind of a saved operation by its `kind` (ADR-0014 §2): only `Expense` is an expense, only `Income` an
 * income; both corrections are adjustments, a transfer is a transfer.
 */
export function operationChangeKind(kind: 'Income' | 'Expense' | 'Transfer' | 'DeltaAdjustment' | 'StatedBalanceCorrection'): DataChangeKind {
  switch (kind) {
    case 'Income':
      return 'income';
    case 'Expense':
      return 'expense';
    case 'Transfer':
      return 'transfer';
    default:
      return 'adjustment';
  }
}
