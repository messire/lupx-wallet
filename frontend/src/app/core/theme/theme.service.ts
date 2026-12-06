import { DOCUMENT } from '@angular/common';
import { Injectable, Type, computed, effect, inject, signal } from '@angular/core';
import { RendererLoader, ThemeDefinition } from './theme-definition';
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
 *
 * Renderers: lazy theme components (shell layout, slot renderers) are imported once and cached here, so a slot that
 * meets an already loaded renderer creates it at once (no default-renderer flash, no second layout swap). Applying a
 * theme starts loading its shell layout and renderers. While a slot waits for a renderer of the applied theme,
 * `<html>` has no `data-theme-ready`; when all are in place it gets `data-theme-ready="<applied id>"` (visual
 * snapshots and e2e wait for it).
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

  private readonly loadedRenderers = new Map<RendererLoader, Type<unknown>>();
  private readonly loadingRenderers = new Map<RendererLoader, Promise<Type<unknown>>>();
  private readonly pendingSlotLoads = signal(0);

  /** The applied theme's CSS and every renderer a slot waits for are in place. */
  readonly ready = computed(() => this.pendingSlotLoads() === 0 && this.appliedTheme() === this.theme());

  constructor() {
    this.activate(this.theme());
    effect(() => {
      const root = this.document.documentElement;
      if (this.ready()) {
        root.setAttribute('data-theme-ready', this.appliedTheme());
      } else {
        root.removeAttribute('data-theme-ready');
      }
    });
  }

  /** The renderer of `loader` if it has already been imported (synchronous — no flash of the default renderer). */
  loadedRenderer(loader: RendererLoader): Type<unknown> | undefined {
    return this.loadedRenderers.get(loader);
  }

  /** Imports a renderer once; concurrent callers share the request, a failed import may be retried. */
  loadRenderer(loader: RendererLoader): Promise<Type<unknown>> {
    const loaded = this.loadedRenderers.get(loader);
    if (loaded) {
      return Promise.resolve(loaded);
    }
    let loading = this.loadingRenderers.get(loader);
    if (!loading) {
      loading = loader().then(
        (type) => {
          this.loadedRenderers.set(loader, type);
          this.loadingRenderers.delete(loader);
          return type;
        },
        (error: unknown) => {
          this.loadingRenderers.delete(loader);
          throw error;
        },
      );
      this.loadingRenderers.set(loader, loading);
    }
    return loading;
  }

  /** A slot waits for a renderer: `data-theme-ready` is off until the returned callback is called (once). */
  trackSlotLoad(): () => void {
    this.pendingSlotLoads.update((count) => count + 1);
    let done = false;
    return () => {
      if (!done) {
        done = true;
        this.pendingSlotLoads.update((count) => count - 1);
      }
    };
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
    this.preloadRenderers(definition);
  }

  /** Starts importing the theme's lazy components; failures surface later in the slot that needs them. */
  private preloadRenderers(definition: ThemeDefinition): void {
    const loaders = [definition.shellLayout, ...Object.values(definition.renderers)];
    for (const loader of loaders) {
      if (loader) {
        this.loadRenderer(loader).catch(() => undefined);
      }
    }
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
