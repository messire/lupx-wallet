import { DOCUMENT } from '@angular/common';
import { Injectable, inject, signal } from '@angular/core';

/** Allowed application themes (docs/design/v2/04-design-system.md, "Theme service"). */
export type ThemeId = 'indigo-glass' | 'premium-fintech';

export interface ThemeOption {
  id: ThemeId;
  label: string;
  description: string;
  /** Page background (`--lw-bg`), used as the phone status bar colour of the installed app (PWA). */
  statusBarColor: string;
}

/** Theme allowlist in display order; the first one is the default. */
export const THEMES: readonly ThemeOption[] = [
  { id: 'indigo-glass', label: 'Indigo Glass 2.0', description: 'Индиго, лавандовый свет, лёгкое стекло', statusBarColor: '#1c2147' },
  { id: 'premium-fintech', label: 'Premium Fintech', description: 'Сине-графитовый фон, матовые панели, мятный акцент', statusBarColor: '#101822' },
];

export const DEFAULT_THEME: ThemeId = 'indigo-glass';

/**
 * localStorage key of the chosen theme. Must match the pre-paint script in src/index.html,
 * which applies the stored theme before Angular boots so there is no flash of the default theme.
 */
export const THEME_STORAGE_KEY = 'lw.theme.v2';

export function isThemeId(value: unknown): value is ThemeId {
  return THEMES.some((theme) => theme.id === value);
}

/**
 * Current theme as a signal. The theme is applied as `data-theme` on <html> (tokens live in
 * styles.scss) and persisted locally only — no backend sync, no financial data in storage.
 * A storage failure (private mode, blocked site data) never breaks the app: the theme still
 * switches for the session and falls back to the default on the next load.
 */
@Injectable({ providedIn: 'root' })
export class ThemeService {
  private readonly document = inject(DOCUMENT);

  readonly theme = signal<ThemeId>(this.readStoredTheme());

  constructor() {
    this.apply(this.theme());
  }

  setTheme(theme: ThemeId): void {
    if (!isThemeId(theme)) {
      return;
    }
    this.theme.set(theme);
    this.apply(theme);
    try {
      localStorage.setItem(THEME_STORAGE_KEY, theme);
    } catch {
      // Storage unavailable — keep the in-memory choice for this session.
    }
  }

  private apply(theme: ThemeId): void {
    this.document.documentElement.setAttribute('data-theme', theme);
    const statusBarColor = THEMES.find((option) => option.id === theme)?.statusBarColor;
    if (statusBarColor) {
      this.document.querySelector('meta[name="theme-color"]')?.setAttribute('content', statusBarColor);
    }
  }

  private readStoredTheme(): ThemeId {
    try {
      const stored = localStorage.getItem(THEME_STORAGE_KEY);
      return isThemeId(stored) ? stored : DEFAULT_THEME;
    } catch {
      return DEFAULT_THEME;
    }
  }
}
