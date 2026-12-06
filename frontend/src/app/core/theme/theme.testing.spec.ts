import { walletColourAsTextViolations } from './theme.testing';

describe('walletColourAsTextViolations', () => {
  function host(html: string): HTMLElement {
    const el = document.createElement('div');
    el.innerHTML = html;
    document.body.appendChild(el);
    return el;
  }

  afterEach(() => (document.body.innerHTML = ''));

  it('finds the colour set as rgb(...), the form Angular serialises [style.color] in', () => {
    const el = host('<span style="color: rgb(45, 226, 240)">Основная карта</span>');
    expect(walletColourAsTextViolations(el, '#2DE2F0')).toEqual(['span']);
  });

  it('finds the colour set as HEX', () => {
    const el = host('<b class="name" style="color:#2de2f0">Основная карта</b>');
    expect(walletColourAsTextViolations(el, '#2DE2F0')).toEqual(['b.name']);
  });

  it('accepts the colour used as a swatch background or a custom property', () => {
    const el = host('<i style="--c: #2DE2F0; background-color: rgb(45, 226, 240); border-color: #2DE2F0"></i><span>Карта</span>');
    expect(walletColourAsTextViolations(el, '#2DE2F0')).toEqual([]);
  });
});
