import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { DEFAULT_THEME, THEME_STORAGE_KEY, ThemeService } from './theme.service';

describe('ThemeService', () => {
  beforeEach(() => {
    localStorage.clear();
    document.documentElement.removeAttribute('data-theme');
    TestBed.resetTestingModule();
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('defaults to Indigo Glass and applies it to <html>', () => {
    const service = TestBed.inject(ThemeService);
    expect(service.theme()).toBe(DEFAULT_THEME);
    expect(document.documentElement.getAttribute('data-theme')).toBe('indigo-glass');
  });

  it('restores a stored theme (survives reload)', () => {
    localStorage.setItem(THEME_STORAGE_KEY, 'premium-fintech');
    const service = TestBed.inject(ThemeService);
    expect(service.theme()).toBe('premium-fintech');
    expect(document.documentElement.getAttribute('data-theme')).toBe('premium-fintech');
  });

  it('falls back to the default for an invalid stored value', () => {
    localStorage.setItem(THEME_STORAGE_KEY, 'neon');
    expect(TestBed.inject(ThemeService).theme()).toBe(DEFAULT_THEME);
  });

  it('keeps the phone status bar colour (theme-color) in sync with the theme', () => {
    const meta = document.createElement('meta');
    meta.name = 'theme-color';
    document.head.appendChild(meta);
    try {
      const service = TestBed.inject(ThemeService);
      expect(meta.content).toBe('#1c2147');
      service.setTheme('premium-fintech');
      expect(meta.content).toBe('#101822');
    } finally {
      meta.remove();
    }
  });

  it('persists a new choice and updates the attribute', () => {
    const service = TestBed.inject(ThemeService);
    service.setTheme('premium-fintech');
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('premium-fintech');
    expect(document.documentElement.getAttribute('data-theme')).toBe('premium-fintech');
  });

  it('ignores a theme outside the allowlist', () => {
    const service = TestBed.inject(ThemeService);
    service.setTheme('neon' as never);
    expect(service.theme()).toBe(DEFAULT_THEME);
  });

  it('still switches when storage throws', () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('blocked');
    });
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('blocked');
    });
    const service = TestBed.inject(ThemeService);
    expect(service.theme()).toBe(DEFAULT_THEME);
    service.setTheme('premium-fintech');
    expect(service.theme()).toBe('premium-fintech');
    expect(document.documentElement.getAttribute('data-theme')).toBe('premium-fintech');
  });
});
