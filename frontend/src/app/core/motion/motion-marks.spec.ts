import { Injector, createEnvironmentInjector, EnvironmentInjector } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { MotionEventsService } from './motion-events.service';
import { changedIds, motionMarkMap, motionMarks, onDataChange, onGoalReached } from './motion-marks';
import { MotionService } from './motion.service';

describe('motionMarks (shared helper of theme renderers)', () => {
  let scope: EnvironmentInjector;
  let events: MotionEventsService;
  let motion: MotionService;

  beforeEach(() => {
    vi.useFakeTimers();
    localStorage.clear();
    TestBed.resetTestingModule();
    events = TestBed.inject(MotionEventsService);
    motion = TestBed.inject(MotionService);
    motion.setLevel('min');
    scope = createEnvironmentInjector([], TestBed.inject(EnvironmentInjector));
  });

  afterEach(() => {
    if (!scope.destroyed) scope.destroy();
    vi.useRealTimers();
    localStorage.clear();
  });

  const inScope = <T>(fn: () => T): T => scope.runInContext(fn);

  it('marks nothing without an event (loading or data on screen never animates)', () => {
    const marks = inScope(() => motionMarks(onDataChange(changedIds), { holdMs: 500 }));
    expect(marks().size).toBe(0);
  });

  it('marks the entity and its wallets on a confirmed change and clears after holdMs', () => {
    const marks = inScope(() => motionMarks(onDataChange(changedIds), { holdMs: 500 }));
    events.publishDataChange({ kind: 'transfer', entityId: 't1', walletIds: ['w1', 'w2'] });
    expect([...marks()]).toEqual(['t1', 'w1', 'w2']);
    vi.advanceTimersByTime(499);
    expect(marks().size).toBe(3);
    vi.advanceTimersByTime(1);
    expect(marks().size).toBe(0);
  });

  it('ignores events at motion off', () => {
    motion.setLevel('off');
    const marks = inScope(() => motionMarks(onDataChange(changedIds), { holdMs: 500 }));
    events.publishDataChange({ kind: 'income', entityId: 'o1' });
    expect(marks().size).toBe(0);
  });

  it('respects `levels` (a celebration only at full) and the per-level hold', () => {
    const marks = inScope(() => motionMarkMap((event) => ({ ids: onGoalReached(event) ?? [], value: 'x' }), { holdMs: { min: 100, full: 300 }, levels: ['full'] }));
    events.publishMilestone({ kind: 'fund-goal-reached', fundId: 'f1' });
    expect(marks().size).toBe(0);
    motion.setLevel('full');
    events.publishMilestone({ kind: 'fund-goal-reached', fundId: 'f1' });
    expect(marks().get('f1')?.level).toBe('full');
    vi.advanceTimersByTime(299);
    expect(marks().has('f1')).toBe(true);
    vi.advanceTimersByTime(1);
    expect(marks().has('f1')).toBe(false);
  });

  it('a repeated event restarts the mark (new seq, full hold again)', () => {
    const marks = inScope(() => motionMarkMap((event) => (event.type === 'data-change' ? { ids: [event.entityId], value: event.kind } : null), { holdMs: 400 }));
    events.publishDataChange({ kind: 'reserve', entityId: 'f1' });
    const first = marks().get('f1')!.seq;
    vi.advanceTimersByTime(300);
    events.publishDataChange({ kind: 'release', entityId: 'f1' });
    expect(marks().get('f1')).toMatchObject({ value: 'release', level: 'min' });
    expect(marks().get('f1')!.seq).toBeGreaterThan(first);
    vi.advanceTimersByTime(300);
    expect(marks().has('f1')).toBe(true);
    vi.advanceTimersByTime(100);
    expect(marks().has('f1')).toBe(false);
  });

  it('only fund-goal-reached milestones are selected by onGoalReached', () => {
    const marks = inScope(() => motionMarks(onGoalReached, { holdMs: 100 }));
    events.publishDataChange({ kind: 'fund-spending', entityId: 'f1' });
    expect(marks().size).toBe(0);
    events.publishMilestone({ kind: 'fund-goal-reached', fundId: 'f1' });
    expect(marks().has('f1')).toBe(true);
  });

  it('unsubscribes and clears timers on destroy', () => {
    const marks = inScope(() => motionMarks(onDataChange(changedIds), { holdMs: 500 }));
    const before = vi.getTimerCount();
    events.publishDataChange({ kind: 'income', entityId: 'o1' });
    expect(vi.getTimerCount()).toBe(before + 1);
    scope.destroy();
    expect(vi.getTimerCount()).toBe(before);
    events.publishDataChange({ kind: 'income', entityId: 'o2' });
    expect(marks().has('o2')).toBe(false);
  });

  it('works outside an injection context with an explicit injector', () => {
    const injector: Injector = scope;
    const marks = motionMarks(onDataChange(changedIds, ['expense']), { holdMs: 100, injector });
    events.publishDataChange({ kind: 'income', entityId: 'o1' });
    events.publishDataChange({ kind: 'expense', entityId: 'o2' });
    expect([...marks()]).toEqual(['o2']);
  });
});
