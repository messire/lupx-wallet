// Themes for the visual captures, read from the theme registry (src/app/themes/themes.json, ADR-0015).
//
//   --themes omitted  → every released theme;
//   --themes all      → every theme of the registry, unreleased ones included (opened in preview mode);
//   --themes a,b      → these ids (an unknown id stops the capture).
//
// An unreleased theme is opened with localStorage `lw.theme.preview = '1'`, the same switch the app and the
// pre-paint script use; otherwise the app would fall back to the default theme.

import { readFileSync } from 'node:fs';

const catalog = JSON.parse(readFileSync(new URL('../../src/app/themes/themes.json', import.meta.url), 'utf8'));

export const THEME_STORAGE_KEY = catalog.storageKey;
export const THEME_PREVIEW_STORAGE_KEY = 'lw.theme.preview';

/** Theme ids to capture for the `--themes` argument. */
export function captureThemes(arg) {
  if (!arg) return catalog.themes.filter((theme) => theme.released).map((theme) => theme.id);
  if (arg === 'all') return catalog.themes.map((theme) => theme.id);
  const ids = arg.split(',');
  const unknown = ids.filter((id) => !catalog.themes.some((theme) => theme.id === id));
  if (unknown.length) throw new Error(`Unknown theme(s) ${unknown.join(', ')}; the registry has ${catalog.themes.map((theme) => theme.id).join(', ')}.`);
  return ids;
}

/** Whether the theme needs the preview switch to be selectable. */
export function needsPreview(id) {
  return !catalog.themes.find((theme) => theme.id === id)?.released;
}
