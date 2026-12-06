import { CsIconName } from './cs-icon.component';

/** Points of a pointy-top hexagon (SVG `points`), the base shape of the theme. */
export function hexPoints(cx: number, cy: number, r: number): string {
  return Array.from({ length: 6 }, (_, k) => {
    const a = (Math.PI / 180) * (60 * k - 90);
    return `${(cx + r * Math.cos(a)).toFixed(2)},${(cy + r * Math.sin(a)).toFixed(2)}`;
  }).join(' ');
}

/**
 * Decorative sector codes of the navigation (themes/cyber-strategy.md: «Сектор 01…08» next to the plain section
 * name — never instead of it). Keyed by the first path segment of a section.
 */
const SECTORS: Readonly<Record<string, { readonly code: string; readonly icon: CsIconName }>> = {
  dashboard: { code: 'Штаб', icon: 'hq' },
  wallets: { code: 'Узлы', icon: 'nodes' },
  operations: { code: 'Журнал', icon: 'log' },
  planning: { code: 'Карта времени', icon: 'calendar' },
  obligations: { code: 'Обязательства', icon: 'bank' },
  funds: { code: 'Проекты', icon: 'project' },
  analytics: { code: 'Прогноз', icon: 'chart' },
  settings: { code: 'Конфигурация', icon: 'gear' },
};

export function sectorOf(path: string): { readonly code: string; readonly icon: CsIconName } {
  return SECTORS[path.replace(/^\//, '').split('/')[0]] ?? { code: 'Сектор', icon: 'hq' };
}

/** «01», «02»… */
export function sectorNumber(index: number): string {
  return String(index + 1).padStart(2, '0');
}

/** Russian plural: `plural(3, ['движение', 'движения', 'движений'])` → «движения». */
export function plural(count: number, forms: readonly [string, string, string]): string {
  const n = Math.abs(count) % 100;
  const n1 = n % 10;
  if (n > 10 && n < 20) {
    return forms[2];
  }
  if (n1 > 1 && n1 < 5) {
    return forms[1];
  }
  return n1 === 1 ? forms[0] : forms[2];
}
