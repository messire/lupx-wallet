import { describe, expect, it } from 'vitest';
import catalog from '../../themes/themes.json';
import { THEME_DEFINITIONS } from '../../themes';
import { DEFAULT_TOAST_PLACEMENT } from './theme-definition';
import { CONTENT_SLOT_IDS } from './theme-slots';
import { APP_THEME_REGISTRY, DEFAULT_THEME, THEME_STORAGE_KEY, isThemeId, resolveStoredTheme, themeStylesheetHref } from './theme.registry';
import { TEST_DRAFT_ID, TEST_DUSK_ID, TEST_THEME_REGISTRY } from './theme.testing';

describe('theme registry', () => {
  it('lists the same themes as themes.json, in the same order, with the metadata from it', () => {
    expect(THEME_DEFINITIONS.map((theme) => theme.id)).toEqual(catalog.themes.map((theme) => theme.id));
    for (const definition of THEME_DEFINITIONS) {
      const meta = catalog.themes.find((theme) => theme.id === definition.id)!;
      expect({
        id: definition.id,
        label: definition.label,
        description: definition.description,
        colorScheme: definition.colorScheme,
        statusBarColor: definition.statusBarColor,
        released: definition.released,
      }).toEqual(meta);
    }
  });

  it('every definition is complete: ten #RRGGBB palette colours, a preview, renderers only for known slots', () => {
    for (const definition of THEME_DEFINITIONS) {
      expect(definition.palette).toHaveLength(10);
      definition.palette.forEach((color) => expect(color.hex).toMatch(/^#[0-9A-F]{6}$/));
      expect(Object.values(definition.preview).every((value) => typeof value === 'string' && value.length > 0)).toBe(true);
      Object.keys(definition.renderers).forEach((slot) => expect(CONTENT_SLOT_IDS).toContain(slot));
      expect(definition.motion.fullTransitionMs).toBeLessThanOrEqual(450);
    }
  });

  it('every theme states its toast placement explicitly (#135); Indigo Glass keeps the base top right', () => {
    const positions = ['top-left', 'top-center', 'top-right', 'bottom-left', 'bottom-center', 'bottom-right'];
    for (const definition of THEME_DEFINITIONS) {
      expect(positions).toContain(definition.toasts.position);
      expect(['down', 'up']).toContain(definition.toasts.stack);
      expect(definition.toasts.offset).toBeGreaterThanOrEqual(8);
      expect(definition.toasts.gap).toBeGreaterThanOrEqual(4);
    }
    expect(THEME_DEFINITIONS.find((theme) => theme.id === DEFAULT_THEME)?.toasts).toEqual(DEFAULT_TOAST_PLACEMENT);
    expect(DEFAULT_TOAST_PLACEMENT.position).toBe('top-right');
  });

  it('ships the eight UI v3 themes released, Indigo Glass by default, and keeps the storage key', () => {
    expect(DEFAULT_THEME).toBe('indigo-glass');
    expect(THEME_STORAGE_KEY).toBe('lw.theme.v2');
    expect(THEME_DEFINITIONS.filter((theme) => theme.released).map((theme) => theme.id)).toEqual([
      'indigo-glass', 'cyberpunk', 'rpg', 'cyber-strategy', 'ronin', 'corsair', 'solarpunk', 'noir',
    ]);
    expect(isThemeId('indigo-glass')).toBe(true);
    expect(isThemeId('premium-fintech')).toBe(false);
    expect(APP_THEME_REGISTRY.migrations).toEqual({ 'premium-fintech': 'indigo-glass' });
    expect(themeStylesheetHref('indigo-glass')).toBe('theme-indigo-glass.css');
  });

  it('resolveStoredTheme: migration with rewrite, released, unreleased, unknown, empty', () => {
    expect(resolveStoredTheme('premium-fintech', TEST_THEME_REGISTRY, false)).toEqual({ theme: 'indigo-glass', rewrite: true });
    expect(resolveStoredTheme(TEST_DUSK_ID, TEST_THEME_REGISTRY, false)).toEqual({ theme: TEST_DUSK_ID, rewrite: false });
    expect(resolveStoredTheme(TEST_DRAFT_ID, TEST_THEME_REGISTRY, false)).toEqual({ theme: 'indigo-glass', rewrite: false });
    expect(resolveStoredTheme(TEST_DRAFT_ID, TEST_THEME_REGISTRY, true)).toEqual({ theme: TEST_DRAFT_ID, rewrite: false });
    expect(resolveStoredTheme('neon', TEST_THEME_REGISTRY, false)).toEqual({ theme: 'indigo-glass', rewrite: false });
    expect(resolveStoredTheme(null, TEST_THEME_REGISTRY, false)).toEqual({ theme: 'indigo-glass', rewrite: false });
  });
});
