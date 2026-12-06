import { ThemeMeta } from '../core/theme/theme-definition';
import catalog from './themes.json';

/**
 * Typed access to `themes.json` — the single source of theme metadata shared by the app and the Node boot generator
 * (scripts/generate-theme-boot.mjs). Theme definitions take their metadata from here instead of repeating it.
 */
export interface ThemeCatalog {
  readonly storageKey: string;
  readonly defaultTheme: string;
  /** Removed theme id → replacement; the stored value is rewritten on read (ADR-0015 §3). */
  readonly migrations: Readonly<Record<string, string>>;
  readonly themes: readonly ThemeMeta[];
}

export const THEME_CATALOG = catalog as ThemeCatalog;

/** Metadata of the theme `id` from themes.json, with the id narrowed to its literal type. Throws for an unknown id. */
export function themeMeta<const Id extends string>(id: Id): ThemeMeta<Id> {
  const meta = THEME_CATALOG.themes.find((theme) => theme.id === id);
  if (!meta) {
    throw new Error(`Theme "${id}" is missing in src/app/themes/themes.json`);
  }
  return { ...meta, id };
}
