import { ThemeDefinition } from '../../core/theme/theme-definition';
import { themeMeta } from '../theme-catalog';

/**
 * Ronin (ADR-0015, docs/design/v3/themes/ronin.md, mockup docs/design/v3/mockups/ronin/): sumi ink on washi paper,
 * vermilion as the only accent. Own shell (ink band with noren), ensō rings, brush strokes, tanzaku wallet cards,
 * a hanko seal for a reached goal, ink forecast lines; ambient petals and ink clouds at motion `full`.
 */
export const RONIN: ThemeDefinition<'ronin'> = {
  ...themeMeta('ronin'),
  // Traditional pigments, all ≥ 3:1 on the paper sheet (#faf7f0); the first one is --lw-accent (shu).
  palette: [
    { hex: '#A82C1C', name: 'Киноварь' },
    { hex: '#1C1A17', name: 'Тушь' },
    { hex: '#2B5A3A', name: 'Сосна' },
    { hex: '#3B5B8C', name: 'Индиго' },
    { hex: '#6B4C8A', name: 'Глициния' },
    { hex: '#8C3B5A', name: 'Слива' },
    { hex: '#B5651D', name: 'Хурма' },
    { hex: '#7A5C14', name: 'Охра' },
    { hex: '#4E7A78', name: 'Морская волна' },
    { hex: '#5E6B2F', name: 'Мох' },
  ],
  preview: {
    background: '#f3eee3',
    navigation: '#1c1a17',
    panel: '#faf7f0',
    accent: '#a82c1c',
    free: '#1c1a17',
    reserve: '#8f8676',
    line: '#d8cfbd',
  },
  shellLayout: () => import('./shell/ronin-shell.component').then((m) => m.RoninShellLayoutComponent),
  renderers: {
    'dashboard.position': () => import('./renderers/dashboard-position.component').then((m) => m.RoninDashboardPositionComponent),
    'dashboard.wallets': () => import('./renderers/dashboard-wallets.component').then((m) => m.RoninDashboardWalletsComponent),
    'dashboard.funds': () => import('./renderers/dashboard-funds.component').then((m) => m.RoninDashboardFundsComponent),
    'dashboard.forecast': () => import('./renderers/dashboard-forecast.component').then((m) => m.RoninDashboardForecastComponent),
    'wallets.list': () => import('./renderers/wallets-list.component').then((m) => m.RoninWalletsListComponent),
    'funds.list': () => import('./renderers/funds-list.component').then((m) => m.RoninFundsListComponent),
    'operations.journal': () => import('./renderers/operations-journal.component').then((m) => m.RoninOperationsJournalComponent),
    'transfers.list': () => import('./renderers/transfers-list.component').then((m) => m.RoninTransfersListComponent),
    'planning.overview': () => import('./renderers/planning-overview.component').then((m) => m.RoninPlanningOverviewComponent),
    'planning.matrix': () => import('./renderers/planning-matrix.component').then((m) => m.RoninPlanningMatrixComponent),
    'planning.calendar': () => import('./renderers/planning-calendar.component').then((m) => m.RoninPlanningCalendarComponent),
    'analytics.forecast': () => import('./renderers/analytics-forecast.component').then((m) => m.RoninAnalyticsForecastComponent),
  },
  motion: {
    fullTransitionMs: 420,
    ambient: () => import('./ambient/ronin-ambient.component').then((m) => m.RoninAmbientComponent),
  },
  // Toast layer (#135).
  toasts: { position: 'bottom-center', offset: 24, gap: 8, stack: 'up' },
};
