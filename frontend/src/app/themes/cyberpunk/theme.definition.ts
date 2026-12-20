import { ThemeDefinition } from '../../core/theme/theme-definition';
import { themeMeta } from '../theme-catalog';

/**
 * Cyberpunk — a personal HUD «deck» (ADR-0015, docs/design/v3/themes/cyberpunk.md, mockup docs/design/v3/mockups/cyberpunk/):
 * chamfered modules with corner brackets, mono codes, segmented cells; a numbered rail + `LPX://` path bar (desktop),
 * top HUD + dock with «Ещё» (phones); vault rack, event stream, channels, reserve cells, the month matrix, projections.
 * Renderers are presentation-only (view models in, intents out); shared UI is themed by theme.scss.
 */
export const CYBERPUNK: ThemeDefinition<'cyberpunk'> = {
  ...themeMeta('cyberpunk'),
  // Neon signal colours, each ≥ 7:1 on the module surface #0d1017; the first one is --lw-accent.
  palette: [
    { hex: '#F3E600', name: 'Сигнальный жёлтый' },
    { hex: '#2DE2F0', name: 'Неоновый циан' },
    { hex: '#B48CFF', name: 'Фиолетовый' },
    { hex: '#35F0A2', name: 'Кислотный зелёный' },
    { hex: '#FF6BD5', name: 'Маджента' },
    { hex: '#FF7A59', name: 'Оранжевый' },
    { hex: '#FFB03B', name: 'Янтарный' },
    { hex: '#63A9FF', name: 'Электрик' },
    { hex: '#C6F432', name: 'Лайм' },
    { hex: '#E8EDF6', name: 'Белый неон' },
  ],
  preview: {
    background:
      'linear-gradient(rgba(45, 226, 240, .12) 1px, transparent 1px) 0 0 / 8px 8px, linear-gradient(90deg, rgba(45, 226, 240, .12) 1px, transparent 1px) 0 0 / 8px 8px, #06070b',
    navigation: '#0d1017',
    panel: '#141925',
    accent: '#f3e600',
    free: '#2de2f0',
    reserve: '#b48cff',
    line: '#5a6780',
  },
  shellLayout: () => import('./shell/cyberpunk-shell-layout.component').then((m) => m.CyberpunkShellLayoutComponent),
  renderers: {
    'dashboard.position': () => import('./renderers/dashboard-position/dashboard-position.component').then((m) => m.CyberpunkDashboardPositionComponent),
    'dashboard.wallets': () => import('./renderers/dashboard-wallets/dashboard-wallets.component').then((m) => m.CyberpunkDashboardWalletsComponent),
    'dashboard.funds': () => import('./renderers/dashboard-funds/dashboard-funds.component').then((m) => m.CyberpunkDashboardFundsComponent),
    'dashboard.forecast': () => import('./renderers/dashboard-forecast/dashboard-forecast.component').then((m) => m.CyberpunkDashboardForecastComponent),
    'wallets.list': () => import('./renderers/wallets-list/wallets-list.component').then((m) => m.CyberpunkWalletsListComponent),
    'funds.list': () => import('./renderers/funds-list/funds-list.component').then((m) => m.CyberpunkFundsListComponent),
    'operations.journal': () => import('./renderers/operations-journal/operations-journal.component').then((m) => m.CyberpunkOperationsJournalComponent),
    'transfers.list': () => import('./renderers/transfers-list/transfers-list.component').then((m) => m.CyberpunkTransfersListComponent),
    'planning.overview': () => import('./renderers/planning-overview/planning-overview.component').then((m) => m.CyberpunkPlanningOverviewComponent),
    'planning.matrix': () => import('./renderers/planning-matrix/planning-matrix.component').then((m) => m.CyberpunkPlanningMatrixComponent),
    'planning.calendar': () => import('./renderers/planning-calendar/planning-calendar.component').then((m) => m.CyberpunkPlanningCalendarComponent),
    'analytics.forecast': () => import('./renderers/analytics-forecast/analytics-forecast.component').then((m) => m.CyberpunkAnalyticsForecastComponent),
  },
  motion: {
    // HUD assembly: 260 ms + cascade up to 140 ms.
    fullTransitionMs: 400,
    ambient: () => import('./motion/cyberpunk-ambient.component').then((m) => m.CyberpunkAmbientComponent),
  },
  // Toast layer (#135).
  toasts: { position: 'bottom-right', offset: 20, gap: 8, stack: 'up' },
};
