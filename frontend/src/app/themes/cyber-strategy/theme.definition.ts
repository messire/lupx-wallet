import { ThemeDefinition } from '../../core/theme/theme-definition';
import { themeMeta } from '../theme-catalog';

/**
 * Cyberpunk × Strategy — economy command room (ADR-0015, docs/design/v3/themes/cyber-strategy.md, approved mockup
 * docs/design/v3/mockups/cyber-strategy/): command bar + sector strip, resource network of wallets, time map of the
 * forecast, project queue of funds, tactical calendar, flow registry of transfers. Presentation only — every
 * renderer takes the slot's view model and emits the slot's intents.
 */
export const CYBER_STRATEGY: ThemeDefinition<'cyber-strategy'> = {
  ...themeMeta('cyber-strategy'),
  // Bright signal colours readable on the petrol surfaces (#061014 / #0d1d23); the first one is --lw-accent.
  palette: [
    { hex: '#F6A935', name: 'Янтарный' },
    { hex: '#35E0C8', name: 'Бирюзовый' },
    { hex: '#B7A3FF', name: 'Фиалковый' },
    { hex: '#7CBCFF', name: 'Лазурный' },
    { hex: '#86E37A', name: 'Салатовый' },
    { hex: '#FF8A6B', name: 'Коралловый' },
    { hex: '#FFD36B', name: 'Золотой' },
    { hex: '#FF9EC4', name: 'Розовый' },
    { hex: '#5ED1F2', name: 'Небесный' },
    { hex: '#C9D6D3', name: 'Платиновый' },
  ],
  preview: {
    background: 'linear-gradient(180deg, #0a1a20, #061014 75%)',
    navigation: '#0d1d23',
    panel: '#163039',
    accent: '#f6a935',
    free: '#35e0c8',
    reserve: '#b7a3ff',
    line: '#2b5561',
  },
  shellLayout: () => import('./shell/cs-shell-layout.component').then((m) => m.CsShellLayoutComponent),
  renderers: {
    'dashboard.position': () => import('./renderers/cs-dashboard-position.component').then((m) => m.CsDashboardPositionComponent),
    'dashboard.wallets': () => import('./renderers/cs-dashboard-wallets.component').then((m) => m.CsDashboardWalletsComponent),
    'dashboard.funds': () => import('./renderers/cs-dashboard-funds.component').then((m) => m.CsDashboardFundsComponent),
    'dashboard.forecast': () => import('./renderers/cs-dashboard-forecast.component').then((m) => m.CsDashboardForecastComponent),
    'wallets.list': () => import('./renderers/cs-wallets-list.component').then((m) => m.CsWalletsListComponent),
    'funds.list': () => import('./renderers/cs-funds-list.component').then((m) => m.CsFundsListComponent),
    'operations.journal': () => import('./renderers/cs-operations-journal.component').then((m) => m.CsOperationsJournalComponent),
    'transfers.list': () => import('./renderers/cs-transfers-list.component').then((m) => m.CsTransfersListComponent),
    'planning.overview': () => import('./renderers/cs-planning-overview.component').then((m) => m.CsPlanningOverviewComponent),
    'planning.matrix': () => import('./renderers/cs-planning-matrix.component').then((m) => m.CsPlanningMatrixComponent),
    'planning.calendar': () => import('./renderers/cs-planning-calendar.component').then((m) => m.CsPlanningCalendarComponent),
    'analytics.forecast': () => import('./renderers/cs-analytics-forecast.component').then((m) => m.CsAnalyticsForecastComponent),
  },
  motion: {
    fullTransitionMs: 420,
    ambient: () => import('./ambient/cs-ambient.component').then((m) => m.CsAmbientComponent),
  },
  // Toast layer (#135).
  toasts: { position: 'top-right', offset: 12, gap: 6, stack: 'down' },
};
