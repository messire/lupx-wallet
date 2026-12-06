import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { MOTION_STORAGE_KEY, MotionService } from './motion.service';

describe('MotionService', () => {
  let reduced: boolean;
  let listeners: ((event: { matches: boolean }) => void)[];
  let original: PropertyDescriptor | undefined;

  beforeEach(() => {
    localStorage.clear();
    document.documentElement.removeAttribute('data-motion');
    reduced = false;
    listeners = [];
    original = Object.getOwnPropertyDescriptor(window, 'matchMedia');
    Object.defineProperty(window, 'matchMedia', {
      configurable: true,
      writable: true,
      value: (query: string) =>
        ({
          matches: query === '(prefers-reduced-motion: reduce)' && reduced,
          media: query,
          addEventListener: (_: string, listener: (event: { matches: boolean }) => void) => listeners.push(listener),
          removeEventListener: () => undefined,
        }) as unknown as MediaQueryList,
    });
    TestBed.resetTestingModule();
  });

  afterEach(() => {
    vi.restoreAllMocks();
    if (original) {
      Object.defineProperty(window, 'matchMedia', original);
    } else {
      delete (window as { matchMedia?: unknown }).matchMedia;
    }
  });

  it('defaults to «min» and mirrors the effective level to data-motion', () => {
    const motion = TestBed.inject(MotionService);
    expect(motion.level()).toBe('min');
    expect(motion.effective()).toBe('min');
    expect(document.documentElement.getAttribute('data-motion')).toBe('min');
  });

  it('restores and stores the chosen level (lw.motion.v1)', () => {
    localStorage.setItem(MOTION_STORAGE_KEY, 'full');
    const motion = TestBed.inject(MotionService);
    expect(motion.level()).toBe('full');
    motion.setLevel('off');
    expect(localStorage.getItem(MOTION_STORAGE_KEY)).toBe('off');
    expect(document.documentElement.getAttribute('data-motion')).toBe('off');
  });

  it('ignores an invalid stored or requested level', () => {
    localStorage.setItem(MOTION_STORAGE_KEY, 'wild');
    const motion = TestBed.inject(MotionService);
    expect(motion.level()).toBe('min');
    motion.setLevel('wild' as never);
    expect(motion.level()).toBe('min');
  });

  it('prefers-reduced-motion forces «off» whatever the choice, and follows the system setting live', () => {
    reduced = true;
    localStorage.setItem(MOTION_STORAGE_KEY, 'full');
    const motion = TestBed.inject(MotionService);
    expect(motion.level()).toBe('full');
    expect(motion.systemReduced()).toBe(true);
    expect(motion.effective()).toBe('off');
    expect(document.documentElement.getAttribute('data-motion')).toBe('off');

    listeners.forEach((listener) => listener({ matches: false }));
    expect(motion.effective()).toBe('full');
    expect(document.documentElement.getAttribute('data-motion')).toBe('full');
  });

  it('tracks document visibility for pausing ambient layers', () => {
    let hidden = false;
    vi.spyOn(document, 'hidden', 'get').mockImplementation(() => hidden);
    const motion = TestBed.inject(MotionService);
    expect(motion.hidden()).toBe(false);
    hidden = true;
    document.dispatchEvent(new Event('visibilitychange'));
    expect(motion.hidden()).toBe(true);
  });

  it('keeps working for the session when storage throws', () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('blocked');
    });
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('blocked');
    });
    const motion = TestBed.inject(MotionService);
    expect(motion.level()).toBe('min');
    motion.setLevel('full');
    expect(motion.effective()).toBe('full');
  });
});
