import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { DataChangeKind, MotionEventsService } from './motion-events.service';
import { MotionChangeDirective, MotionGoalDirective } from './motion-mark.directive';
import { MotionService } from './motion.service';

@Component({
  standalone: true,
  imports: [MotionChangeDirective, MotionGoalDirective],
  template: `<ul>
    <li id="card" [lwMotionChange]="id()" [lwMotionChangeKinds]="kinds()" [lwMotionGoal]="id()">fund</li>
  </ul>`,
})
class HostComponent {
  readonly id = signal('f1');
  readonly kinds = signal<readonly DataChangeKind[] | null>(null);
}

describe('MotionChangeDirective / MotionGoalDirective (default renderers, Indigo Glass)', () => {
  let events: MotionEventsService;
  let motion: MotionService;

  beforeEach(() => {
    vi.useFakeTimers();
    localStorage.clear();
    TestBed.resetTestingModule();
    events = TestBed.inject(MotionEventsService);
    motion = TestBed.inject(MotionService);
  });

  afterEach(() => {
    vi.useRealTimers();
    localStorage.clear();
  });

  function render() {
    const fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
    const card = fixture.nativeElement.querySelector('#card') as HTMLElement;
    return { fixture, card };
  }

  it('does nothing on load (data on screen is never animated)', () => {
    motion.setLevel('full');
    const { card } = render();
    expect(card.classList).not.toContain('lw-confirmed');
    expect(card.classList).not.toContain('lw-goal-pulse');
    expect(card.classList).toContain('lw-motion-mark');
  });

  it('min: a short frame for a confirmed change of the entity, removed after the hold', () => {
    motion.setLevel('min');
    const { fixture, card } = render();
    events.publishDataChange({ kind: 'reserve', entityId: 'f1' });
    fixture.detectChanges();
    expect(card.classList).toContain('lw-confirmed');
    expect(card.classList).not.toContain('lw-confirmed--full');
    vi.advanceTimersByTime(1200);
    fixture.detectChanges();
    expect(card.classList).not.toContain('lw-confirmed');
  });

  it('full: frame plus light sweep; a wallet of a transfer matches by walletIds', () => {
    motion.setLevel('full');
    const { fixture, card } = render();
    fixture.componentInstance.id.set('w1');
    fixture.detectChanges();
    events.publishDataChange({ kind: 'transfer', entityId: 't1', walletIds: ['w1', 'w2'] });
    fixture.detectChanges();
    expect(card.classList).toContain('lw-confirmed--full');
  });

  it('ignores other entities, filtered kinds and motion off', () => {
    motion.setLevel('min');
    const { fixture, card } = render();
    events.publishDataChange({ kind: 'reserve', entityId: 'other' });
    fixture.componentInstance.kinds.set(['reserve']);
    fixture.detectChanges();
    events.publishDataChange({ kind: 'expense', entityId: 'f1' });
    fixture.detectChanges();
    expect(card.classList).not.toContain('lw-confirmed');
    motion.setLevel('off');
    events.publishDataChange({ kind: 'reserve', entityId: 'f1' });
    fixture.detectChanges();
    expect(card.classList).not.toContain('lw-confirmed');
  });

  it('milestone: two soft pulses only at full and only for fund-goal-reached of this fund', () => {
    motion.setLevel('min');
    const { fixture, card } = render();
    events.publishMilestone({ kind: 'fund-goal-reached', fundId: 'f1' });
    fixture.detectChanges();
    expect(card.classList).not.toContain('lw-goal-pulse');
    motion.setLevel('full');
    events.publishMilestone({ kind: 'fund-goal-reached', fundId: 'f2' });
    fixture.detectChanges();
    expect(card.classList).not.toContain('lw-goal-pulse');
    events.publishMilestone({ kind: 'fund-goal-reached', fundId: 'f1' });
    fixture.detectChanges();
    expect(card.classList).toContain('lw-goal-pulse');
    vi.advanceTimersByTime(2000);
    fixture.detectChanges();
    expect(card.classList).not.toContain('lw-goal-pulse');
  });
});
