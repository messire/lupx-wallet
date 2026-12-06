import { ThemeDefinition } from '../../core/theme/theme-definition';
import { themeMeta } from '../theme-catalog';

/**
 * Cyberpunk × Strategy (ADR-0015, docs/design/v3/themes/cyber-strategy.md). Stub registered unreleased; built out in stage C.
 */
export const CYBER_STRATEGY: ThemeDefinition<'cyber-strategy'> = {
  ...themeMeta('cyber-strategy'),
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
  motion: { fullTransitionMs: 200 },
};
