import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { NoirShellLayoutComponent } from './noir-shell.component';

describe('NoirShellLayoutComponent — date stamp', () => {
  afterEach(() => vi.useRealTimers());

  it('re-reads today when the tab becomes visible again (no stale stamp after midnight, review MINOR-5)', () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date(2026, 11, 31, 23, 59));
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const layout = TestBed.createComponent(NoirShellLayoutComponent).componentInstance as unknown as { stamp(): string };
    expect(layout.stamp()).toBe('31 ДЕК 2026');

    vi.setSystemTime(new Date(2027, 0, 1, 8, 0));
    document.dispatchEvent(new Event('visibilitychange'));
    expect(layout.stamp()).toBe('1 ЯНВ 2027');
  });
});
