import { DOCUMENT } from '@angular/common';
import { Injectable, computed, inject, signal } from '@angular/core';

/** Motion level chosen on «Оформление» (ADR-0015 §5): off — instant, min — short functional, full — thematic. */
export type MotionLevel = 'off' | 'min' | 'full';

export const MOTION_LEVELS: readonly MotionLevel[] = ['off', 'min', 'full'];

/** localStorage key of the motion level; read by the pre-paint script of src/index.html too (generated). */
export const MOTION_STORAGE_KEY = 'lw.motion.v1';

export const DEFAULT_MOTION: MotionLevel = 'min';

export const REDUCED_MOTION_QUERY = '(prefers-reduced-motion: reduce)';

export function isMotionLevel(value: unknown): value is MotionLevel {
  return MOTION_LEVELS.includes(value as MotionLevel);
}

/**
 * Motion level of the app, independent of the theme (ADR-0015 §5, 03-theme-system.md «Motion»).
 *
 * - `level` — the user's choice (default `min`), stored locally only;
 * - `systemReduced` — `prefers-reduced-motion: reduce`, followed live;
 * - `effective` — what is actually allowed: `off` whenever the system asks to reduce motion;
 * - `hidden` — `document.hidden`: ambient layers pause while the tab is not visible.
 *
 * The effective level is mirrored to `data-motion` on <html> at once, so CSS can scope theme motion with
 * `[data-motion='full']` (styles.scss makes `off` instant for every component).
 */
@Injectable({ providedIn: 'root' })
export class MotionService {
  private readonly document = inject(DOCUMENT);
  private readonly mediaQuery = this.document.defaultView?.matchMedia?.(REDUCED_MOTION_QUERY) ?? null;

  readonly level = signal<MotionLevel>(readStoredLevel());
  readonly systemReduced = signal(this.mediaQuery?.matches ?? false);
  readonly effective = computed<MotionLevel>(() => (this.systemReduced() ? 'off' : this.level()));
  readonly hidden = signal(this.document.hidden ?? false);

  constructor() {
    this.mediaQuery?.addEventListener?.('change', (event: MediaQueryListEvent) => {
      this.systemReduced.set(event.matches);
      this.apply();
    });
    this.document.addEventListener('visibilitychange', () => this.hidden.set(this.document.hidden));
    this.apply();
  }

  setLevel(level: MotionLevel): void {
    if (!isMotionLevel(level)) {
      return;
    }
    this.level.set(level);
    try {
      localStorage.setItem(MOTION_STORAGE_KEY, level);
    } catch {
      // Storage unavailable — the choice lasts for this session.
    }
    this.apply();
  }

  private apply(): void {
    this.document.documentElement.setAttribute('data-motion', this.effective());
  }
}

function readStoredLevel(): MotionLevel {
  try {
    const stored = localStorage.getItem(MOTION_STORAGE_KEY);
    return isMotionLevel(stored) ? stored : DEFAULT_MOTION;
  } catch {
    return DEFAULT_MOTION;
  }
}
