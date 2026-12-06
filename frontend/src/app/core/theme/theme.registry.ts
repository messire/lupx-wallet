import { InjectionToken } from '@angular/core';
import { THEME_DEFINITIONS } from '../../themes';
import { THEME_CATALOG } from '../../themes/theme-catalog';
import { ThemeDefinition } from './theme-definition';

/** Id of a known theme — derived from the registry (`themes/index.ts`), not a hand-written union. */
export type ThemeId = (typeof THEME_DEFINITIONS)[number]['id'];

/** localStorage key of the chosen theme; the pre-paint script in src/index.html uses the same key (generated). */
export const THEME_STORAGE_KEY: string = THEME_CATALOG.storageKey;

export const DEFAULT_THEME = THEME_CATALOG.defaultTheme as ThemeId;

/**
 * Developer switch: `localStorage['lw.theme.preview'] = '1'` makes unreleased themes selectable (picker, pre-paint
 * script, ThemeService) — for building a theme and for the visual matrix. Users never see unreleased themes.
 */
export const THEME_PREVIEW_STORAGE_KEY = 'lw.theme.preview';

/** id of the single `<link>` carrying the active theme stylesheet (pre-paint script and ThemeService). */
export const THEME_STYLESHEET_ID = 'lw-theme-css';

/** URL of a theme bundle relative to `<base href>`: angular.json builds `themes/<id>/theme.scss` to it, unhashed. */
export function themeStylesheetHref(id: string): string {
  return `theme-${id}.css`;
}

/** The registry as ThemeService sees it; replaceable in tests through {@link THEME_REGISTRY}. */
export interface ThemeRegistry {
  /** All themes, released or not, in picker order. */
  readonly themes: readonly ThemeDefinition[];
  readonly defaultTheme: string;
  /** Removed theme id → its replacement (`premium-fintech` → `indigo-glass`). */
  readonly migrations: Readonly<Record<string, string>>;
}

export const APP_THEME_REGISTRY: ThemeRegistry = {
  themes: THEME_DEFINITIONS,
  defaultTheme: THEME_CATALOG.defaultTheme,
  migrations: THEME_CATALOG.migrations,
};

export const THEME_REGISTRY = new InjectionToken<ThemeRegistry>('THEME_REGISTRY', {
  providedIn: 'root',
  factory: () => APP_THEME_REGISTRY,
});

/** A theme of the registry (released or not). */
export function isThemeId(value: unknown, registry: ThemeRegistry = APP_THEME_REGISTRY): value is ThemeId {
  return registry.themes.some((theme) => theme.id === value);
}

export interface StoredThemeResolution {
  readonly theme: ThemeId;
  /** The stored value was a migrated id: write `theme` back to storage. */
  readonly rewrite: boolean;
}

/**
 * Reads a stored value (ADR-0015 §3): a migrated id → its replacement (rewrite storage); a selectable id → itself;
 * anything else (unknown, unreleased without preview, null) → the default, storage left as it is.
 */
export function resolveStoredTheme(stored: string | null, registry: ThemeRegistry, allowUnreleased: boolean): StoredThemeResolution {
  const migrated = stored !== null ? registry.migrations[stored] : undefined;
  const candidate = migrated ?? stored;
  const selectable = registry.themes.find((theme) => theme.id === candidate && (theme.released || allowUnreleased));
  if (selectable) {
    return { theme: selectable.id as ThemeId, rewrite: migrated !== undefined };
  }
  return { theme: registry.defaultTheme as ThemeId, rewrite: migrated !== undefined };
}
