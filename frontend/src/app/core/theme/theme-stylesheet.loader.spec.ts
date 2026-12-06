import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { LinkThemeStylesheetLoader } from './theme-stylesheet.loader';

describe('LinkThemeStylesheetLoader', () => {
  let styles: HTMLLinkElement;

  beforeEach(() => {
    document.head.querySelectorAll('link').forEach((link) => link.remove());
    styles = document.createElement('link');
    styles.rel = 'stylesheet';
    styles.href = 'styles.css';
    document.head.appendChild(styles);
  });

  afterEach(() => {
    document.head.querySelectorAll('link').forEach((link) => link.remove());
  });

  function bootLink(themeId: string, state?: 'loaded' | 'error'): HTMLLinkElement {
    const link = document.createElement('link');
    link.rel = 'stylesheet';
    link.id = 'lw-theme-css';
    link.href = `theme-${themeId}.css`;
    link.dataset['themeId'] = themeId;
    if (state) {
      link.dataset['state'] = state;
    }
    styles.before(link);
    return link;
  }

  it('reports an already loaded boot stylesheet of the same theme as in place', () => {
    bootLink('indigo-glass', 'loaded');
    expect(new LinkThemeStylesheetLoader(document).load('indigo-glass')).toBeNull();
  });

  it('rejects when the boot stylesheet of the theme failed', async () => {
    bootLink('cyberpunk', 'error');
    await expect(new LinkThemeStylesheetLoader(document).load('cyberpunk')).rejects.toThrow(/failed/);
  });

  it('inserts the new stylesheet before styles.css, waits for it and then replaces the old one', async () => {
    const old = bootLink('indigo-glass', 'loaded');
    const pending = new LinkThemeStylesheetLoader(document).load('solarpunk')!;
    const next = document.head.querySelector<HTMLLinkElement>('link[data-theme-id="solarpunk"]')!;
    expect(next.getAttribute('href')).toBe('theme-solarpunk.css');
    expect(next.nextElementSibling).toBe(old);
    expect(old.isConnected).toBe(true);

    next.dispatchEvent(new Event('load'));
    await pending;
    expect(old.isConnected).toBe(false);
    expect(next.id).toBe('lw-theme-css');
    expect(next.nextElementSibling).toBe(styles);
    expect(document.querySelectorAll('#lw-theme-css').length).toBe(1);
  });

  it('removes a stylesheet that fails and keeps the old one', async () => {
    const old = bootLink('indigo-glass', 'loaded');
    const pending = new LinkThemeStylesheetLoader(document).load('noir')!;
    const next = document.head.querySelector<HTMLLinkElement>('link[data-theme-id="noir"]')!;
    next.dispatchEvent(new Event('error'));
    await expect(pending).rejects.toThrow(/failed/);
    expect(next.isConnected).toBe(false);
    expect(old.isConnected).toBe(true);
  });

  it('gives up after the timeout', async () => {
    const pending = new LinkThemeStylesheetLoader(document, 5).load('rpg')!;
    await expect(pending).rejects.toThrow(/timed out/);
  });
});
