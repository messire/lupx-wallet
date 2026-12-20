import { ThemeDefinition } from '../../core/theme/theme-definition';
import { themeMeta } from '../theme-catalog';

/**
 * Solarpunk (ADR-0015, docs/design/v3/themes/solarpunk.md, approved mockup docs/design/v3/mockups/solarpunk/): the only
 * light theme — a greenhouse of organic futurism where saving is growth. Tokens, fonts and the global restyling of
 * shared UI are in `theme.scss`; the shell is a «vine» (desktop) / leaf pod (mobile); slots whose representation
 * differs from the default have their own presentation renderers in `renderers/`; the ambient layer is in `ambient/`.
 */
export const SOLARPUNK: ThemeDefinition<'solarpunk'> = {
  ...themeMeta('solarpunk'),
  // Garden tones, mid-saturated so that every swatch (always with the double ring) stays distinct on the warm paper;
  // the first one is --lw-accent.
  palette: [
    { hex: '#2E7A4B', name: 'Листовой' },
    { hex: '#6FBF73', name: 'Салатовый' },
    { hex: '#2B7489', name: 'Бирюзовый' },
    { hex: '#7FB8C6', name: 'Небесный' },
    { hex: '#F2B431', name: 'Солнечный' },
    { hex: '#C96F4C', name: 'Терракотовый' },
    { hex: '#C4527A', name: 'Пионовый' },
    { hex: '#8E6BB8', name: 'Лавандовый' },
    { hex: '#A8743F', name: 'Ореховый' },
    { hex: '#5A6C5E', name: 'Мшистый' },
  ],
  preview: {
    background: 'linear-gradient(135deg, #fdf3d0, #f3f1e4 45%, #e3f0d8)',
    navigation: '#f3f6e8',
    panel: '#fffdf5',
    accent: '#2e7a4b',
    free: '#4fa560',
    reserve: '#e2a52a',
    line: '#b9c9a6',
  },
  shellLayout: () => import('./shell/solarpunk-shell.component').then((m) => m.SolarpunkShellComponent),
  renderers: {
    'dashboard.position': () => import('./renderers/position.component').then((m) => m.SpPositionComponent),
    'dashboard.wallets': () => import('./renderers/dashboard-wallets.component').then((m) => m.SpDashboardWalletsComponent),
    'dashboard.funds': () => import('./renderers/dashboard-funds.component').then((m) => m.SpDashboardFundsComponent),
    'dashboard.forecast': () => import('./renderers/dashboard-forecast.component').then((m) => m.SpDashboardForecastComponent),
    'wallets.list': () => import('./renderers/wallets-list.component').then((m) => m.SpWalletsListComponent),
    'funds.list': () => import('./renderers/funds-list.component').then((m) => m.SpFundsListComponent),
    'operations.journal': () => import('./renderers/operations-journal.component').then((m) => m.SpOperationsJournalComponent),
    'transfers.list': () => import('./renderers/transfers-list.component').then((m) => m.SpTransfersListComponent),
    'planning.overview': () => import('./renderers/planning-overview.component').then((m) => m.SpPlanningOverviewComponent),
    'planning.matrix': () => import('./renderers/planning-matrix.component').then((m) => m.SpPlanningMatrixComponent),
    'planning.calendar': () => import('./renderers/planning-calendar.component').then((m) => m.SpPlanningCalendarComponent),
    'analytics.forecast': () => import('./renderers/analytics-forecast.component').then((m) => m.SpAnalyticsForecastComponent),
  },
  motion: {
    fullTransitionMs: 420,
    ambient: () => import('./ambient/solarpunk-ambient.component').then((m) => m.SolarpunkAmbientComponent),
  },
  // Toast layer (#135).
  toasts: { position: 'bottom-right', offset: 24, gap: 12, stack: 'up' },
};
