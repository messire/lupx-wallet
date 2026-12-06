import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ManualStylesheetLoader, TEST_DRAFT_ID, TEST_DUSK_ID, provideStylesheetLoader, provideTestThemes } from './theme.testing';
import { DEFAULT_THEME, THEME_STORAGE_KEY, ThemeService } from './theme.service';
import { THEME_PREVIEW_STORAGE_KEY } from './theme.registry';

describe('ThemeService', () => {
  let meta: HTMLMetaElement;

  beforeEach(() => {
    localStorage.clear();
    document.documentElement.removeAttribute('data-theme');
    document.documentElement.style.colorScheme = '';
    meta = document.createElement('meta');
    meta.name = 'theme-color';
    document.head.appendChild(meta);
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [provideTestThemes()] });
  });

  afterEach(() => {
    meta.remove();
    vi.restoreAllMocks();
  });

  it('defaults to Indigo Glass and applies it to <html> with its colour scheme and status bar', () => {
    const service = TestBed.inject(ThemeService);
    expect(service.theme()).toBe(DEFAULT_THEME);
    expect(service.appliedTheme()).toBe('indigo-glass');
    expect(document.documentElement.getAttribute('data-theme')).toBe('indigo-glass');
    expect(document.documentElement.style.colorScheme).toBe('dark');
    expect(meta.content).toBe('#1c2147');
  });

  it('restores a stored released theme (survives reload)', () => {
    localStorage.setItem(THEME_STORAGE_KEY, TEST_DUSK_ID);
    const service = TestBed.inject(ThemeService);
    expect(service.theme()).toBe(TEST_DUSK_ID);
    expect(document.documentElement.getAttribute('data-theme')).toBe(TEST_DUSK_ID);
  });

  it('migrates a stored premium-fintech to indigo-glass and rewrites the stored value', () => {
    localStorage.setItem(THEME_STORAGE_KEY, 'premium-fintech');
    const service = TestBed.inject(ThemeService);
    expect(service.theme()).toBe('indigo-glass');
    expect(document.documentElement.getAttribute('data-theme')).toBe('indigo-glass');
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('indigo-glass');
  });

  it('falls back to the default for an unknown stored value and leaves storage alone', () => {
    localStorage.setItem(THEME_STORAGE_KEY, 'neon');
    expect(TestBed.inject(ThemeService).theme()).toBe(DEFAULT_THEME);
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('neon');
  });

  it('offers only released themes; an unreleased one is neither restored nor selectable', () => {
    localStorage.setItem(THEME_STORAGE_KEY, TEST_DRAFT_ID);
    const service = TestBed.inject(ThemeService);
    expect(service.themes.map((theme) => theme.id)).toEqual(['indigo-glass', TEST_DUSK_ID]);
    expect(service.theme()).toBe(DEFAULT_THEME);
    service.setTheme(TEST_DRAFT_ID);
    expect(service.theme()).toBe(DEFAULT_THEME);
  });

  it('offers unreleased themes in preview mode (lw.theme.preview = 1)', () => {
    localStorage.setItem(THEME_PREVIEW_STORAGE_KEY, '1');
    localStorage.setItem(THEME_STORAGE_KEY, TEST_DRAFT_ID);
    const service = TestBed.inject(ThemeService);
    expect(service.themes.map((theme) => theme.id)).toContain(TEST_DRAFT_ID);
    expect(service.theme()).toBe(TEST_DRAFT_ID);
  });

  it('keeps colour scheme and status bar colour (theme-color) in sync with the theme', () => {
    const service = TestBed.inject(ThemeService);
    service.setTheme(TEST_DUSK_ID);
    expect(meta.content).toBe('#101822');
    expect(document.documentElement.style.colorScheme).toBe('light');
    expect(service.definition().palette[0].hex).toBe('#9CE1CD');
  });

  it('persists a new choice and updates the attribute', () => {
    const service = TestBed.inject(ThemeService);
    service.setTheme(TEST_DUSK_ID);
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe(TEST_DUSK_ID);
    expect(document.documentElement.getAttribute('data-theme')).toBe(TEST_DUSK_ID);
  });

  it('ignores a theme outside the registry', () => {
    const service = TestBed.inject(ThemeService);
    service.setTheme('neon' as never);
    expect(service.theme()).toBe(DEFAULT_THEME);
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBeNull();
  });

  it('still switches for the session when storage throws', () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('blocked');
    });
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('blocked');
    });
    const service = TestBed.inject(ThemeService);
    expect(service.theme()).toBe(DEFAULT_THEME);
    service.setTheme(TEST_DUSK_ID);
    expect(service.theme()).toBe(TEST_DUSK_ID);
    expect(document.documentElement.getAttribute('data-theme')).toBe(TEST_DUSK_ID);
  });

  describe('with a theme stylesheet to load', () => {
    let loader: ManualStylesheetLoader;

    beforeEach(() => {
      loader = new ManualStylesheetLoader();
      TestBed.configureTestingModule({ providers: [provideStylesheetLoader(loader)] });
    });

    it('switches data-theme only after the stylesheet has loaded', async () => {
      const service = TestBed.inject(ThemeService);
      loader.requests[0].resolve();
      await Promise.resolve();
      expect(service.appliedTheme()).toBe('indigo-glass');

      service.setTheme(TEST_DUSK_ID);
      expect(service.theme()).toBe(TEST_DUSK_ID);
      expect(service.appliedTheme()).toBe('indigo-glass');
      expect(document.documentElement.getAttribute('data-theme')).toBe('indigo-glass');

      loader.requests[1].resolve();
      await Promise.resolve();
      expect(service.appliedTheme()).toBe(TEST_DUSK_ID);
      expect(document.documentElement.getAttribute('data-theme')).toBe(TEST_DUSK_ID);
    });

    it('falls back to Indigo Glass for the session when the stylesheet fails, keeping the stored choice', async () => {
      const error = vi.spyOn(console, 'error').mockImplementation(() => undefined);
      const service = TestBed.inject(ThemeService);
      loader.requests[0].resolve();
      service.setTheme(TEST_DUSK_ID);
      loader.requests[1].reject(new Error('offline'));
      await Promise.resolve();
      await Promise.resolve();
      expect(service.theme()).toBe('indigo-glass');
      expect(service.appliedTheme()).toBe('indigo-glass');
      expect(document.documentElement.getAttribute('data-theme')).toBe('indigo-glass');
      expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe(TEST_DUSK_ID);
      expect(error).toHaveBeenCalled();
    });

    it('applies only the latest of quick successive choices', async () => {
      const service = TestBed.inject(ThemeService);
      loader.requests[0].resolve();
      service.setTheme(TEST_DUSK_ID);
      service.setTheme('indigo-glass');
      loader.requests[2].resolve();
      loader.requests[1].resolve();
      await Promise.resolve();
      await Promise.resolve();
      expect(service.appliedTheme()).toBe('indigo-glass');
      expect(document.documentElement.getAttribute('data-theme')).toBe('indigo-glass');
    });
  });
});
