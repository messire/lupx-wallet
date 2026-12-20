import { DEFAULT_TOAST_PLACEMENT, ThemeDefinition } from '../../core/theme/theme-definition';
import { themeMeta } from '../theme-catalog';

/**
 * Indigo Glass — the default theme and the base renderer (ADR-0015 §2, docs/design/v3/themes/indigo-glass.md).
 * Its tokens are the `:root` fallback in src/styles.scss (bundled with the app, so a failed theme CSS still has
 * them); its layout and every slot are the default renderers, so it declares no renderers of its own. Motion: data
 * animation and milestones live in the default renderers (core/motion/motion-mark.directive.ts + styles.scss), the
 * ambient is three slowly drifting light spots (motion `full`).
 */
export const INDIGO_GLASS: ThemeDefinition<'indigo-glass'> = {
  ...themeMeta('indigo-glass'),
  // Lavender, lilac and pastel tones around the indigo background; the first one is --lw-accent.
  palette: [
    { hex: '#D3C6FF', name: 'Лавандовый' },
    { hex: '#9FB4FF', name: 'Барвинковый' },
    { hex: '#8FD3F4', name: 'Небесный' },
    { hex: '#A5EAD2', name: 'Мятный' },
    { hex: '#B8E6A0', name: 'Салатовый' },
    { hex: '#F6D398', name: 'Янтарный' },
    { hex: '#F5A97F', name: 'Персиковый' },
    { hex: '#FFC0CE', name: 'Розовый' },
    { hex: '#EDC6EC', name: 'Сиреневый' },
    { hex: '#C9A7EB', name: 'Орхидея' },
  ],
  preview: {
    background: 'linear-gradient(135deg, #2c3570, #191d40 80%)',
    navigation: '#1b2147',
    panel: '#2f3560',
    accent: '#d3c6ff',
    free: '#8fddc3',
    reserve: '#9a8ad5',
    line: '#4a4f7d',
  },
  renderers: {},
  motion: {
    fullTransitionMs: 200,
    ambient: () => import('./ambient/indigo-ambient.component').then((m) => m.IndigoAmbientComponent),
  },
  // Toast layer (#135): the base placement, top right.
  toasts: DEFAULT_TOAST_PLACEMENT,
};
