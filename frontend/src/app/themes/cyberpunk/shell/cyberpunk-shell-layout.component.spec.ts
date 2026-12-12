import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { shellLayoutVm } from '../../renderer-fixtures.testing';
import { CyberpunkShellLayoutComponent } from './cyberpunk-shell-layout.component';

describe('CyberpunkShellLayoutComponent — date of the path bar', () => {
  it('shows the business date of the view model and follows it (rollover at the zone midnight, ADR-0020 §1)', () => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const fixture = TestBed.createComponent(CyberpunkShellLayoutComponent);
    fixture.componentRef.setInput('vm', { ...shellLayoutVm, today: '2026-12-06' });
    expect(fixture.componentInstance.today()).toBe('6 декабря 2026');

    fixture.componentRef.setInput('vm', { ...shellLayoutVm, today: '2026-12-07' });
    expect(fixture.componentInstance.today()).toBe('7 декабря 2026');
  });
});
