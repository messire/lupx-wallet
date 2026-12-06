import { Provider } from '@angular/core';
import { INDIGO_GLASS } from '../../themes/indigo-glass/theme.definition';
import { ThemeDefinition } from './theme-definition';
import { THEME_REGISTRY, ThemeId, ThemeRegistry } from './theme.registry';
import { THEME_STYLESHEET_LOADER, ThemeStylesheetLoader } from './theme-stylesheet.loader';

/**
 * Test doubles of the theme registry. Only Indigo Glass is released in the app, so specs that switch themes use
 * this registry: a second released theme (light, own palette and status bar) and an unreleased draft.
 */
export const TEST_DUSK_ID = 'test-dusk' as ThemeId;
export const TEST_DRAFT_ID = 'test-draft' as ThemeId;

export const TEST_DUSK: ThemeDefinition = {
  id: TEST_DUSK_ID,
  label: 'Test Dusk',
  description: 'Тестовая светлая тема',
  colorScheme: 'light',
  statusBarColor: '#101822',
  released: true,
  palette: [
    { hex: '#9CE1CD', name: 'Мятный' },
    { hex: '#6EC6B8', name: 'Бирюзовый' },
    { hex: '#7FC8E8', name: 'Голубой' },
    { hex: '#8FA8F0', name: 'Васильковый' },
    { hex: '#B5A3E8', name: 'Фиалковый' },
    { hex: '#FFB3BB', name: 'Розовый' },
    { hex: '#F2A98A', name: 'Коралловый' },
    { hex: '#F4D09A', name: 'Песочный' },
    { hex: '#C7D88A', name: 'Оливковый' },
    { hex: '#93A9BD', name: 'Графитово-синий' },
  ],
  preview: { background: '#101822', navigation: '#121d28', panel: '#182431', accent: '#9ce1cd', free: '#8edbc8', reserve: '#8499b9', line: '#2d3d4c' },
  renderers: {},
  motion: { fullTransitionMs: 300 },
};

export const TEST_DRAFT: ThemeDefinition = { ...TEST_DUSK, id: TEST_DRAFT_ID, label: 'Test Draft', released: false };

export const TEST_THEME_REGISTRY: ThemeRegistry = {
  themes: [INDIGO_GLASS, TEST_DUSK, TEST_DRAFT],
  defaultTheme: INDIGO_GLASS.id,
  migrations: { 'premium-fintech': INDIGO_GLASS.id },
};

/** Registry with Indigo Glass + Test Dusk (+ an unreleased draft); `themes` overrides/extends the definitions. */
export function provideTestThemes(...extra: ThemeDefinition[]): Provider[] {
  const themes = [...TEST_THEME_REGISTRY.themes.filter((theme) => !extra.some((other) => other.id === theme.id)), ...extra];
  return [{ provide: THEME_REGISTRY, useValue: { ...TEST_THEME_REGISTRY, themes } satisfies ThemeRegistry }];
}

/** A stylesheet loader whose loads the spec resolves/rejects by hand. */
export class ManualStylesheetLoader implements ThemeStylesheetLoader {
  readonly requests: { themeId: string; resolve: () => void; reject: (error: unknown) => void }[] = [];

  load(themeId: string): Promise<void> {
    return new Promise<void>((resolve, reject) => this.requests.push({ themeId, resolve, reject }));
  }
}

export function provideStylesheetLoader(loader: ThemeStylesheetLoader): Provider {
  return { provide: THEME_STYLESHEET_LOADER, useValue: loader };
}
