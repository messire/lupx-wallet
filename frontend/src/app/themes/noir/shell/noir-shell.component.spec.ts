import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { shellLayoutVm } from '../../renderer-fixtures.testing';
import { NoirShellLayoutComponent } from './noir-shell.component';

describe('NoirShellLayoutComponent — date stamp', () => {
  it('shows the business date of the view model and follows it (rollover at the zone midnight, ADR-0020 §1)', () => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const fixture = TestBed.createComponent(NoirShellLayoutComponent);
    fixture.componentRef.setInput('vm', { ...shellLayoutVm, today: '2026-12-31' });
    const layout = fixture.componentInstance as unknown as { stamp(): string };
    expect(layout.stamp()).toBe('31 ДЕК 2026');

    fixture.componentRef.setInput('vm', { ...shellLayoutVm, today: '2027-01-01' });
    expect(layout.stamp()).toBe('1 ЯНВ 2027');
  });
});
