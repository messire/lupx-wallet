import { ThemeId } from './theme.service';

export interface PaletteColor {
  /** `#RRGGBB`, upper case — the form in which a picked colour is stored. */
  hex: string;
  /** Russian name for the accessible label and tooltip. */
  name: string;
}

/**
 * Ten ready-made user colours per theme (wallet colour field, 03 §3.1 «палитра доступных swatches + HEX»).
 *
 * Both themes are dark, so the colours are light and soft: they read on `--lw-surface` and sit next to the theme
 * accent. Indigo Glass — lavender, lilac and pastel tones around its indigo background; Premium Fintech — mint,
 * steel blue and muted warm tones around its graphite background. The first colour of each set is the theme
 * accent (`--lw-accent`). These are user data once picked: a stored colour does not change when the theme does.
 */
export const THEME_PALETTES: Readonly<Record<ThemeId, readonly PaletteColor[]>> = {
  'indigo-glass': [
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
  'premium-fintech': [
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
};
