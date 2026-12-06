import { DOCUMENT } from '@angular/common';
import { Injectable, computed, inject, signal } from '@angular/core';
import { ThemeDefinition } from './theme-definition';
import { THEME_STYLESHEET_LOADER } from './theme-stylesheet.loader';
import { THEME_PREVIEW_STORAGE_KEY, THEME_REGISTRY, THEME_STORAGE_KEY, ThemeId, resolveStoredTheme } from './theme.registry';

export { DEFAULT_THEME, THEME_STORAGE_KEY, isThemeId } from './theme.registry';
export type { ThemeId } from './theme.registry';

/**
 * Current theme (ADR-0015 §2–3). The choice lives in localStorage only (`lw.theme.v2`, no backend sync, no
 * financial data); the pre-paint script of src/index.html (generated from the registry) has already applied it
 * before Angular boots.
 *
 * - `theme` — the chosen theme (picker state), changes at once;
 * - `appliedTheme` — the theme whose stylesheet is in place and which is set as `data-theme` on <html>; slots and the
 *   ambient layer follow it, so a renderer never shows up before its CSS.
 *
 * Safety: a migrated id (`premium-fintech`) becomes its replacement and storage is rewritten; an unknown or
 * unreleased id gives the default; a storage failure keeps the choice for the session only; a stylesheet that fails
 * to load gives Indigo Glass for the session (storage keeps the user's choice) and a console error.
 */
@Injectable({ providedIn: 'root' })
export class ThemeService {
  private readonly document = inject(DOCUMENT);
  private readonly registry = inject(THEME_REGISTRY);
  private readonly loader = inject(THEME_STYLESHEET_LOADER);
  private readonly previewUnreleased = readStorage(THEME_PREVIEW_STORAGE_KEY) === '1';
  private request = 0;

  /** Themes offered in the picker, in registry order: released ones (plus unreleased in preview mode). */
  readonly themes: readonly ThemeDefinition[] = this.registry.themes.filter((theme) => theme.released || this.previewUnreleased);

  readonly theme = signal<ThemeId>(this.readStoredTheme());
  readonly appliedTheme = signal<ThemeId>(this.theme());

  readonly definition = computed(() => this.byId(this.theme()));
  readonly appliedDefinition = computed(() => this.byId(this.appliedTheme()));

  constructor() {
    this.activate(this.theme());
  }

  /** Released (or previewed) theme of the registry — the only values `setTheme` accepts. */
  isSelectable(value: unknown): value is ThemeId {
    return this.themes.some((theme) => theme.id === value);
  }

  setTheme(theme: ThemeId): void {
    if (!this.isSelectable(theme)) {
      return;
    }
    this.theme.set(theme);
    writeStorage(THEME_STORAGE_KEY, theme);
    this.activate(theme);
  }

  /** Loads the theme stylesheet, then switches `data-theme`; only the latest request wins. */
  private activate(theme: ThemeId): void {
    const request = ++this.request;
    let pending: Promise<void> | null;
    try {
      pending = this.loader.load(theme);
    } catch (error) {
      pending = Promise.reject(error);
    }
    if (pending === null) {
      this.apply(theme);
      return;
    }
    pending.then(
      () => {
        if (request === this.request) {
          this.apply(theme);
        }
      },
      (error: unknown) => {
        if (request === this.request) {
          this.fallBack(theme, error);
        }
      },
    );
  }

  private fallBack(failed: ThemeId, error: unknown): void {
    const fallback = this.registry.defaultTheme as ThemeId;
    console.error(`Theme "${failed}" could not be loaded; using "${fallback}" for this session.`, error);
    this.request++;
    this.theme.set(fallback);
    // The default theme's tokens are bundled with the app (styles.scss), so it applies even without its own bundle.
    this.apply(fallback);
    if (failed !== fallback) {
      this.loader.load(fallback)?.catch(() => undefined);
    }
  }

  private apply(theme: ThemeId): void {
    const definition = this.byId(theme);
    const root = this.document.documentElement;
    root.setAttribute('data-theme', theme);
    root.style.colorScheme = definition.colorScheme;
    this.document.querySelector('meta[name="theme-color"]')?.setAttribute('content', definition.statusBarColor);
    this.appliedTheme.set(theme);
  }

  private byId(theme: string): ThemeDefinition {
    return (
      this.registry.themes.find((definition) => definition.id === theme) ??
      this.registry.themes.find((definition) => definition.id === this.registry.defaultTheme) ??
      this.registry.themes[0]
    );
  }

  private readStoredTheme(): ThemeId {
    const resolution = resolveStoredTheme(readStorage(THEME_STORAGE_KEY), this.registry, this.previewUnreleased);
    if (resolution.rewrite) {
      writeStorage(THEME_STORAGE_KEY, resolution.theme);
    }
    return resolution.theme;
  }
}

function readStorage(key: string): string | null {
  try {
    return localStorage.getItem(key);
  } catch {
    return null;
  }
}

function writeStorage(key: string, value: string): void {
  try {
    localStorage.setItem(key, value);
  } catch {
    // Storage unavailable — the in-memory choice lasts for this session.
  }
}
