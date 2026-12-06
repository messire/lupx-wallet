import { DOCUMENT, InjectionToken, inject } from '@angular/core';
import { THEME_STYLESHEET_ID, themeStylesheetHref } from './theme.registry';

/** Loads the stylesheet bundle of a theme before ThemeService switches `data-theme` (ADR-0015 §2–3). */
export interface ThemeStylesheetLoader {
  /**
   * `null` — the theme stylesheet is already in place (nothing to wait for); otherwise a promise that resolves once
   * the stylesheet is applied and rejects if it cannot be loaded.
   */
  load(themeId: string): Promise<void> | null;
}

/** How long a theme stylesheet may take before ThemeService gives up and falls back to Indigo Glass. */
export const THEME_STYLESHEET_TIMEOUT_MS = 10_000;

/**
 * Keeps exactly one `<link id="lw-theme-css" data-theme-id="…">` in <head>. The pre-paint script creates the first
 * one (with `data-state` = loaded/error); a switch inserts the new link in the same place of the cascade (before
 * styles.css, so the accessibility overrides of styles.scss keep winning), waits for it and only then removes the
 * old one — the page never shows a theme without its stylesheet.
 */
export class LinkThemeStylesheetLoader implements ThemeStylesheetLoader {
  private pending: HTMLLinkElement | null = null;

  constructor(
    private readonly document: Document,
    private readonly timeoutMs = THEME_STYLESHEET_TIMEOUT_MS,
  ) {}

  load(themeId: string): Promise<void> | null {
    const current = this.document.getElementById(THEME_STYLESHEET_ID) as HTMLLinkElement | null;
    if (current && current.dataset['themeId'] === themeId) {
      this.pending?.remove();
      this.pending = null;
      const state = current.dataset['state'];
      if (state === 'loaded' || (state !== 'error' && current.sheet)) {
        return null;
      }
      if (state === 'error') {
        return Promise.reject(new Error(`Theme stylesheet ${current.href} failed to load`));
      }
      return this.waitFor(current);
    }

    this.pending?.remove();
    const link = this.document.createElement('link');
    link.rel = 'stylesheet';
    link.href = themeStylesheetHref(themeId);
    link.dataset['themeId'] = themeId;
    if (current) {
      current.before(link);
    } else {
      const firstStylesheet = this.document.head.querySelector('link[rel="stylesheet"], style');
      if (firstStylesheet) {
        firstStylesheet.before(link);
      } else {
        this.document.head.appendChild(link);
      }
    }
    this.pending = link;

    return this.waitFor(link).then(
      () => {
        if (this.pending === link) {
          this.pending = null;
        }
        this.document.querySelectorAll(`#${THEME_STYLESHEET_ID}`).forEach((old) => old.remove());
        link.id = THEME_STYLESHEET_ID;
      },
      (error: unknown) => {
        link.remove();
        if (this.pending === link) {
          this.pending = null;
        }
        throw error;
      },
    );
  }

  private waitFor(link: HTMLLinkElement): Promise<void> {
    return new Promise<void>((resolve, reject) => {
      const timer = setTimeout(() => finish(new Error(`Theme stylesheet ${link.href} timed out`)), this.timeoutMs);
      const finish = (error?: Error) => {
        clearTimeout(timer);
        link.removeEventListener('load', onLoad);
        link.removeEventListener('error', onError);
        link.dataset['state'] = error ? 'error' : 'loaded';
        if (error) {
          reject(error);
        } else {
          resolve();
        }
      };
      const onLoad = () => finish();
      const onError = () => finish(new Error(`Theme stylesheet ${link.href} failed to load`));
      link.addEventListener('load', onLoad);
      link.addEventListener('error', onError);
    });
  }
}

export const THEME_STYLESHEET_LOADER = new InjectionToken<ThemeStylesheetLoader>('THEME_STYLESHEET_LOADER', {
  providedIn: 'root',
  factory: () => new LinkThemeStylesheetLoader(inject(DOCUMENT)),
});
