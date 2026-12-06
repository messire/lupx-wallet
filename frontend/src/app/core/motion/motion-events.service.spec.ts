import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { MotionEvent, MotionEventsService, isGoalReachedTransition, operationChangeKind } from './motion-events.service';

describe('MotionEventsService', () => {
  it('publishes typed data changes and milestones on their own streams', () => {
    const events = TestBed.inject(MotionEventsService);
    const all: MotionEvent[] = [];
    const changes: string[] = [];
    const milestones: string[] = [];
    events.events$.subscribe((event) => all.push(event));
    events.dataChanges$.subscribe((change) => changes.push(`${change.kind}:${change.entityId}`));
    events.milestones$.subscribe((milestone) => milestones.push(`${milestone.kind}:${milestone.fundId}`));

    events.publishDataChange({ kind: 'transfer', entityId: 't1' });
    events.publishMilestone({ kind: 'fund-goal-reached', fundId: 'f1' });

    expect(all.map((event) => event.type)).toEqual(['data-change', 'milestone']);
    expect(changes).toEqual(['transfer:t1']);
    expect(milestones).toEqual(['fund-goal-reached:f1']);
  });

  it('a goal milestone needs a seen transition false → true', () => {
    expect(isGoalReachedTransition({ isReached: false }, { isReached: true })).toBe(true);
    expect(isGoalReachedTransition({ isReached: true }, { isReached: true })).toBe(false);
    expect(isGoalReachedTransition(null, { isReached: true })).toBe(false);
    expect(isGoalReachedTransition(undefined, { isReached: true })).toBe(false);
    expect(isGoalReachedTransition({ isReached: false }, { isReached: false })).toBe(false);
  });

  it('maps operation kinds without mixing transfers and corrections into income/expense', () => {
    expect(operationChangeKind('Income')).toBe('income');
    expect(operationChangeKind('Expense')).toBe('expense');
    expect(operationChangeKind('Transfer')).toBe('transfer');
    expect(operationChangeKind('DeltaAdjustment')).toBe('adjustment');
    expect(operationChangeKind('StatedBalanceCorrection')).toBe('adjustment');
  });
});
