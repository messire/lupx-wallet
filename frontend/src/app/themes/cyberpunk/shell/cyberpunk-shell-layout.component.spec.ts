import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { CyberpunkShellLayoutComponent } from './cyberpunk-shell-layout.component';

describe('CyberpunkShellLayoutComponent — date of the path bar', () => {
  afterEach(() => vi.useRealTimers());

  it('re-reads today when the tab becomes visible again (no stale date after midnight, review MINOR-5)', () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date(2026, 11, 6, 23, 59));
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const layout = TestBed.createComponent(CyberpunkShellLayoutComponent).componentInstance;
    expect(layout.today()).toBe('6 декабря 2026');

    vi.setSystemTime(new Date(2026, 11, 7, 8, 0));
    document.dispatchEvent(new Event('visibilitychange'));
    expect(layout.today()).toBe('7 декабря 2026');
  });
});
